import { fetchMediaBytes } from "./googlevideo-fetch.js";

/**
 * DASH remux without ffmpeg — fetch A+V, merge moov tracks, append media fragments.
 * Fixes that matter for Windows players (mute otherwise):
 * - audio trak + trex track_id → 2
 * - audio moof/tfhd track_id → 2
 * - audio stco/co64 rebased to final file offsets
 *
 * @param {string} videoUrl
 * @param {string} audioUrl
 * @param {string} referer
 * @param {(msg: string) => void} [log]
 * @param {AbortSignal} [signal]
 * @param {(done: number, total: number) => void} [onProgress]
 * @param {boolean} [parallel]
 */
export async function muxDashToMp4Blob(
  videoUrl,
  audioUrl,
  referer,
  log,
  signal,
  onProgress,
  parallel = true,
) {
  log?.("DASH mux: fetching video…");
  checkAborted(signal);
  let videoDone = 0;
  let videoTotal = 0;
  let audioDone = 0;
  let audioTotal = 0;

  const report = () => {
    const total = videoTotal + audioTotal;
    if (total > 0) {
      onProgress?.(videoDone + audioDone, total);
    }
  };

  const video = await fetchMediaBytes(videoUrl, referer, {
    signal,
    log,
    parallel,
    onProgress: (done, total) => {
      videoDone = done;
      videoTotal = total || done;
      report();
    },
  });
  log?.(`DASH mux: video ${formatBytes(video.byteLength)}`);

  log?.("DASH mux: fetching audio…");
  checkAborted(signal);
  const audio = await fetchMediaBytes(audioUrl, referer, {
    signal,
    log,
    parallel,
    onProgress: (done, total) => {
      audioDone = done;
      audioTotal = total || done;
      report();
    },
  });
  log?.(`DASH mux: audio ${formatBytes(audio.byteLength)}`);

  const merged = mergeDashTracks(video, audio);
  log?.(`DASH mux: output ${formatBytes(merged.byteLength)}`);
  onProgress?.(merged.byteLength, merged.byteLength);
  return new Blob([merged], { type: "video/mp4" });
}

/** @param {Uint8Array} video @param {Uint8Array} audio */
export function mergeDashTracks(video, audio) {
  const vBoxes = splitTopLevelBoxes(video);
  const aBoxes = splitTopLevelBoxes(audio);

  const vMoov = vBoxes.find((b) => b.type === "moov");
  const aMoov = aBoxes.find((b) => b.type === "moov");
  if (!vMoov || !aMoov) {
    throw new Error("missing moov box");
  }

  const oldMoovEnd = vMoov.offset + vMoov.bytes.byteLength;
  const aTrak = findChildBox(aMoov.bytes, "trak");
  if (!aTrak) {
    throw new Error("missing audio trak");
  }

  const audioTrak = renumberTrak(aTrak, 2);
  let mergedMoov = insertChildBox(vMoov.bytes, audioTrak);

  const aTrex = findTrexBox(aMoov.bytes);
  if (aTrex) {
    const trex2 = renumberTrex(aTrex, 2);
    mergedMoov = ensureTrexInMoov(mergedMoov, trex2);
  }

  const deltaMoov = mergedMoov.byteLength - vMoov.bytes.byteLength;
  if (deltaMoov !== 0) {
    // Video chunk offsets that pointed past the old moov must move with moov growth.
    mergedMoov = fixChunkOffsetsAfterMoovGrow(mergedMoov, oldMoovEnd, deltaMoov);
  }

  /** Prefix length: everything written before the first appended audio media box. */
  let videoPrefixLen = 0;
  for (const box of vBoxes) {
    videoPrefixLen +=
      box.type === "moov" ? mergedMoov.byteLength : box.bytes.byteLength;
  }

  const audioMediaStartOrig = firstMediaBoxOffset(aBoxes);
  const audioDelta = videoPrefixLen - audioMediaStartOrig;

  // Only the inserted audio trak (track_id 2) needs absolute rebase into the output file.
  mergedMoov = rebaseTrackChunkOffsets(mergedMoov, 2, audioDelta);

  /** @type {Uint8Array[]} */
  const out = [];

  for (const box of vBoxes) {
    if (box.type === "moov") {
      out.push(mergedMoov);
    } else {
      out.push(box.bytes);
    }
  }

  for (const box of aBoxes) {
    if (box.type === "ftyp" || box.type === "moov") {
      continue;
    }
    // Fragmented DASH: tfhd.track_ID must match renumbered audio trak (2).
    out.push(renumberMoofTrackIds(box.bytes, 2));
  }

  return concatUint8Arrays(out);
}

/** @param {{ type: string, bytes: Uint8Array, offset: number }[]} boxes */
function firstMediaBoxOffset(boxes) {
  for (const box of boxes) {
    if (box.type !== "ftyp" && box.type !== "moov") {
      return box.offset;
    }
  }
  return 0;
}

/** @param {Uint8Array} trak @param {number} trackId */
function renumberTrak(trak, trackId) {
  const out = new Uint8Array(trak);
  const tkhd = findChildBox(out, "tkhd");
  if (tkhd) {
    writeTrackIdInFullBox(tkhd, trackId);
  }
  return out;
}

/** @param {Uint8Array} trex @param {number} trackId */
function renumberTrex(trex, trackId) {
  const out = new Uint8Array(trex);
  // trex: size(4) type(4) version/flags(4) track_ID(4)
  if (out.byteLength >= 16) {
    writeUint32(out, 12, trackId);
  }
  return out;
}

/** @param {Uint8Array} moov */
function findTrexBox(moov) {
  const mvex = findChildBox(moov, "mvex");
  if (!mvex) {
    return null;
  }
  return findChildBox(mvex, "trex");
}

/**
 * Ensure moov contains mvex/trex for the given track (insert or replace).
 * @param {Uint8Array} moov
 * @param {Uint8Array} trexBytes
 */
function ensureTrexInMoov(moov, trexBytes) {
  const mvex = findChildBox(moov, "mvex");
  if (!mvex) {
    const newMvex = wrapBox("mvex", trexBytes);
    return insertChildBox(moov, newMvex);
  }

  const trackId = readUint32(trexBytes, 12);
  /** @type {Uint8Array[]} */
  const kept = [];
  let offset = 8;
  while (offset + 8 <= mvex.byteLength) {
    const size = readBoxSize(mvex, offset);
    const type = readType(mvex, offset + 4);
    if (size < 8) {
      break;
    }
    const end = Math.min(offset + size, mvex.byteLength);
    const child = mvex.subarray(offset, end);
    if (type === "trex" && child.byteLength >= 16 && readUint32(child, 12) === trackId) {
      offset = end;
      continue;
    }
    kept.push(child);
    offset = end;
  }
  kept.push(trexBytes);

  let inner = 0;
  for (const c of kept) {
    inner += c.byteLength;
  }
  const newMvex = new Uint8Array(8 + inner);
  writeUint32(newMvex, 0, newMvex.byteLength);
  newMvex[4] = 0x6d;
  newMvex[5] = 0x76;
  newMvex[6] = 0x65;
  newMvex[7] = 0x78;
  let o = 8;
  for (const c of kept) {
    newMvex.set(c, o);
    o += c.byteLength;
  }
  return replaceChildBox(moov, "mvex", newMvex);
}

/**
 * @param {Uint8Array} parent
 * @param {string} type
 * @param {Uint8Array} replacement
 */
function replaceChildBox(parent, type, replacement) {
  let offset = 8;
  while (offset + 8 <= parent.byteLength) {
    const size = readBoxSize(parent, offset);
    const boxType = readType(parent, offset + 4);
    if (size < 8) {
      break;
    }
    const end = Math.min(offset + size, parent.byteLength);
    if (boxType === type) {
      const out = new Uint8Array(parent.byteLength - (end - offset) + replacement.byteLength);
      out.set(parent.subarray(0, offset), 0);
      out.set(replacement, offset);
      out.set(parent.subarray(end), offset + replacement.byteLength);
      writeUint32(out, 0, out.byteLength);
      return out;
    }
    offset = end;
  }
  return insertChildBox(parent, replacement);
}

/** @param {string} type @param {Uint8Array} payload */
function wrapBox(type, payload) {
  const out = new Uint8Array(8 + payload.byteLength);
  writeUint32(out, 0, out.byteLength);
  out[4] = type.charCodeAt(0);
  out[5] = type.charCodeAt(1);
  out[6] = type.charCodeAt(2);
  out[7] = type.charCodeAt(3);
  out.set(payload, 8);
  return out;
}

/**
 * Add delta to all stco/co64 entries inside trak with the given track_id.
 * @param {Uint8Array} moov
 * @param {number} trackId
 * @param {number} delta
 */
function rebaseTrackChunkOffsets(moov, trackId, delta) {
  if (delta === 0) {
    return moov;
  }
  const out = new Uint8Array(moov);
  walkBoxes(out, 0, out.byteLength, (type, start, size, path) => {
    if (type !== "trak") {
      return;
    }
    const trak = out.subarray(start, start + size);
    const tkhd = findChildBox(trak, "tkhd");
    if (!tkhd || readTrackIdFromFullBox(tkhd) !== trackId) {
      return;
    }
    walkBoxes(out, start, start + size, (t, s, sz) => {
      if (t === "stco") {
        patchStcoAbsolute(out, s, sz, delta);
      } else if (t === "co64") {
        patchCo64Absolute(out, s, sz, delta);
      }
    });
  });
  return out;
}

/** @param {Uint8Array} buf @param {number} start @param {number} size @param {number} delta */
function patchStcoAbsolute(buf, start, size, delta) {
  if (size < 16) {
    return;
  }
  const count = readUint32(buf, start + 12);
  let offset = start + 16;
  for (let i = 0; i < count; i++) {
    if (offset + 4 > start + size) {
      break;
    }
    writeUint32(buf, offset, readUint32(buf, offset) + delta);
    offset += 4;
  }
}

/** @param {Uint8Array} buf @param {number} start @param {number} size @param {number} delta */
function patchCo64Absolute(buf, start, size, delta) {
  if (size < 16) {
    return;
  }
  const count = readUint32(buf, start + 12);
  let offset = start + 16;
  for (let i = 0; i < count; i++) {
    if (offset + 8 > start + size) {
      break;
    }
    writeUint64(buf, offset, readUint64(buf, offset) + delta);
    offset += 8;
  }
}

/**
 * Renumber tfhd.track_ID inside a top-level moof (or pass-through other boxes).
 * @param {Uint8Array} boxBytes
 * @param {number} trackId
 */
function renumberMoofTrackIds(boxBytes, trackId) {
  if (boxBytes.byteLength < 8 || readType(boxBytes, 4) !== "moof") {
    return boxBytes;
  }
  const out = new Uint8Array(boxBytes);
  walkBoxes(out, 0, out.byteLength, (type, start, size) => {
    if (type !== "tfhd" || size < 16) {
      return;
    }
    writeUint32(out, start + 12, trackId);
  });
  return out;
}

/** @param {Uint8Array} fullBox */
function writeTrackIdInFullBox(fullBox, trackId) {
  // tkhd: size(4)+type(4)+version/flags(4), then times, then track_ID
  // v0 → track_ID @ 20; v1 → track_ID @ 28
  if (fullBox.byteLength < 24) {
    return;
  }
  const version = fullBox[8];
  if (version === 0) {
    writeUint32(fullBox, 20, trackId);
  } else if (version === 1 && fullBox.byteLength >= 32) {
    writeUint32(fullBox, 28, trackId);
  }
}

/** @param {Uint8Array} fullBox */
function readTrackIdFromFullBox(fullBox) {
  if (fullBox.byteLength < 24) {
    return -1;
  }
  const version = fullBox[8];
  if (version === 0) {
    return readUint32(fullBox, 20);
  }
  if (version === 1 && fullBox.byteLength >= 32) {
    return readUint32(fullBox, 28);
  }
  return -1;
}

/**
 * @param {Uint8Array} parentBytes
 * @param {Uint8Array} childBytes
 */
function insertChildBox(parentBytes, childBytes) {
  const parentSize = readUint32(parentBytes, 0);
  const header = 8;
  if (parentSize < header) {
    throw new Error("invalid moov");
  }

  const before = parentBytes.subarray(0, parentSize);
  const newSize = before.byteLength + childBytes.byteLength;
  const out = new Uint8Array(newSize);
  out.set(before.subarray(0, 8), 0);
  writeUint32(out, 0, newSize);
  out.set(before.subarray(8), 8);
  out.set(childBytes, before.byteLength);
  return out;
}

/** @param {Uint8Array} moov @param {number} moovEndBefore @param {number} delta */
function fixChunkOffsetsAfterMoovGrow(moov, moovEndBefore, delta) {
  const out = new Uint8Array(moov);
  patchStcoBoxes(out, moovEndBefore, delta);
  return out;
}

/** @param {Uint8Array} moov @param {number} threshold @param {number} delta */
function patchStcoBoxes(moov, threshold, delta) {
  walkBoxes(moov, 0, moov.byteLength, (type, start, size) => {
    if (type !== "stco" && type !== "co64") {
      return;
    }
    if (type === "stco") {
      patchStco(moov, start, size, threshold, delta);
    } else {
      patchCo64(moov, start, size, threshold, delta);
    }
  });
}

function patchStco(buf, start, size, threshold, delta) {
  if (size < 16) {
    return;
  }
  const count = readUint32(buf, start + 12);
  let offset = start + 16;
  for (let i = 0; i < count; i++) {
    if (offset + 4 > start + size) {
      break;
    }
    const chunkOffset = readUint32(buf, offset);
    if (chunkOffset >= threshold) {
      writeUint32(buf, offset, chunkOffset + delta);
    }
    offset += 4;
  }
}

function patchCo64(buf, start, size, threshold, delta) {
  if (size < 16) {
    return;
  }
  const count = readUint32(buf, start + 12);
  let offset = start + 16;
  for (let i = 0; i < count; i++) {
    if (offset + 8 > start + size) {
      break;
    }
    const chunkOffset = readUint64(buf, offset);
    if (chunkOffset >= threshold) {
      writeUint64(buf, offset, chunkOffset + delta);
    }
    offset += 8;
  }
}

/** @param {Uint8Array} parent @param {string} type */
function findChildBox(parent, type) {
  let offset = 8;
  while (offset + 8 <= parent.byteLength) {
    const size = readBoxSize(parent, offset);
    const boxType = readType(parent, offset + 4);
    if (size < 8) {
      break;
    }
    const end = Math.min(offset + size, parent.byteLength);
    if (boxType === type) {
      return parent.subarray(offset, end);
    }
    offset = end;
  }
  return null;
}

/**
 * @param {Uint8Array} buf
 * @param {number} start
 * @param {number} end
 * @param {(type: string, start: number, size: number) => void} visit
 */
function walkBoxes(buf, start, end, visit) {
  let offset = start + 8;
  while (offset + 8 <= end) {
    const size = readBoxSize(buf, offset);
    const type = readType(buf, offset + 4);
    if (size < 8) {
      break;
    }
    const boxEnd = Math.min(offset + size, end);
    visit(type, offset, size);
    if (["moov", "moof", "trak", "traf", "mdia", "minf", "stbl", "mvex"].includes(type)) {
      walkBoxes(buf, offset, boxEnd, visit);
    }
    offset = boxEnd;
  }
}

function splitTopLevelBoxes(buf) {
  /** @type {{ type: string, bytes: Uint8Array, offset: number }[]} */
  const boxes = [];
  let offset = 0;
  while (offset + 8 <= buf.byteLength) {
    const size = readBoxSize(buf, offset);
    const type = readType(buf, offset + 4);
    if (size < 8) {
      break;
    }
    const end = Math.min(offset + size, buf.byteLength);
    boxes.push({ type, bytes: buf.subarray(offset, end), offset });
    offset = end;
  }
  return boxes;
}

function readBoxSize(buf, offset) {
  let size = readUint32(buf, offset);
  if (size === 1 && offset + 16 <= buf.byteLength) {
    size = Number(readUint64(buf, offset + 8));
  }
  return size;
}

function readUint32(buf, offset) {
  return (
    (buf[offset] << 24) |
    (buf[offset + 1] << 16) |
    (buf[offset + 2] << 8) |
    buf[offset + 3]
  ) >>> 0;
}

function writeUint32(buf, offset, value) {
  buf[offset] = (value >>> 24) & 0xff;
  buf[offset + 1] = (value >>> 16) & 0xff;
  buf[offset + 2] = (value >>> 8) & 0xff;
  buf[offset + 3] = value & 0xff;
}

function readUint64(buf, offset) {
  const hi = readUint32(buf, offset);
  const lo = readUint32(buf, offset + 4);
  return hi * 2 ** 32 + lo;
}

function writeUint64(buf, offset, value) {
  const hi = Math.floor(value / 2 ** 32);
  const lo = value % 2 ** 32;
  writeUint32(buf, offset, hi);
  writeUint32(buf, offset + 4, lo);
}

function readType(buf, offset) {
  return String.fromCharCode(
    buf[offset],
    buf[offset + 1],
    buf[offset + 2],
    buf[offset + 3],
  );
}

function concatUint8Arrays(parts) {
  let total = 0;
  for (const p of parts) {
    total += p.byteLength;
  }
  const out = new Uint8Array(total);
  let offset = 0;
  for (const p of parts) {
    out.set(p, offset);
    offset += p.byteLength;
  }
  return out;
}

/** @param {AbortSignal | undefined} signal */
function checkAborted(signal) {
  if (signal?.aborted) {
    throw new DOMException("Aborted", "AbortError");
  }
}

function formatBytes(n) {
  if (n < 1024 * 1024) {
    return `${Math.round(n / 1024)} KiB`;
  }
  return `${(n / (1024 * 1024)).toFixed(1)} MiB`;
}
