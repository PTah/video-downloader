import { yurudoFetchText, yurudoFetchBytes } from "./http/fetch.js";

/**
 * List HLS segment URLs from master/media playlist.
 * @param {string} masterUrl
 * @param {string} referer
 * @param {(msg: string) => void} [log]
 */
export async function listHlsSegmentUrls(masterUrl, referer, log) {
  let playlistUrl = masterUrl;
  let text = await yurudoFetchText(playlistUrl, { referer });

  if (isMasterPlaylist(text)) {
    playlistUrl = await pickVariantUrl(playlistUrl, text, referer, log);
    text = await yurudoFetchText(playlistUrl, { referer });
  }

  const segmentUrls = parseMediaPlaylist(playlistUrl, text);
  if (segmentUrls.length === 0) {
    throw new Error("No HLS media segments found in playlist.");
  }

  log?.(`HLS: ${segmentUrls.length} segment(s)`);
  return segmentUrls;
}

/**
 * Low-memory path: write one segment at a time to FileSystemWritableFileStream.
 * Peak RAM ≈ largest segment (not whole file).
 *
 * @param {FileSystemWritableFileStream} writable
 * @param {string} masterUrl
 * @param {string} referer
 * @param {(msg: string) => void} [log]
 */
export async function downloadHlsToWritable(writable, masterUrl, referer, log, signal, onProgress) {
  const segmentUrls = await listHlsSegmentUrls(masterUrl, referer, log);
  for (let i = 0; i < segmentUrls.length; i++) {
    signal?.throwIfAborted?.();
    log?.(`HLS segment ${i + 1}/${segmentUrls.length}`);
    onProgress?.(i, segmentUrls.length);
    const bytes = await yurudoFetchBytes(segmentUrls[i], { referer, signal });
    await writable.write(bytes);
    onProgress?.(i + 1, segmentUrls.length);
  }
  await writable.close();
}

export async function downloadHlsAsBlob(masterUrl, referer, log, signal, onProgress) {
  const segmentUrls = await listHlsSegmentUrls(masterUrl, referer, log);
  /** @type {BlobPart[]} */
  const parts = [];
  for (let i = 0; i < segmentUrls.length; i++) {
    signal?.throwIfAborted?.();
    log?.(`HLS segment ${i + 1}/${segmentUrls.length}`);
    onProgress?.(i, segmentUrls.length);
    const bytes = await yurudoFetchBytes(segmentUrls[i], { referer, signal });
    parts.push(bytes);
    onProgress?.(i + 1, segmentUrls.length);
  }
  return new Blob(parts, { type: "video/mp4" });
}

/** @param {string} text */
function isMasterPlaylist(text) {
  return (
    text.includes("#EXT-X-STREAM-INF") ||
    text.includes("#EXT-X-I-FRAME-STREAM-INF")
  );
}

async function pickVariantUrl(baseUrl, text, referer, log) {
  const lines = text.split(/\r?\n/).map((l) => l.trim());
  /** @type {{ bandwidth: number, uri: string }[]} */
  const variants = [];

  for (let i = 0; i < lines.length; i++) {
    if (!lines[i].startsWith("#EXT-X-STREAM-INF")) {
      continue;
    }
    const uriLine = lines[i + 1];
    if (!uriLine || uriLine.startsWith("#")) {
      continue;
    }
    const bwMatch = lines[i].match(/BANDWIDTH=(\d+)/i);
    variants.push({
      bandwidth: bwMatch ? Number(bwMatch[1]) : 0,
      uri: resolveUrl(baseUrl, uriLine),
    });
  }

  if (variants.length === 0) {
    throw new Error("Master HLS playlist has no variants.");
  }

  variants.sort((a, b) => b.bandwidth - a.bandwidth);
  log?.("HLS master: picked highest bandwidth variant");
  return variants[0].uri;
}

function parseMediaPlaylist(baseUrl, text) {
  const lines = text.split(/\r?\n/).map((l) => l.trim());
  /** @type {string[]} */
  const urls = [];
  let initUri = null;

  for (const line of lines) {
    if (line.startsWith("#EXT-X-MAP:")) {
      const uriMatch = line.match(/URI="([^"]+)"/i);
      if (uriMatch?.[1]) {
        initUri = uriMatch[1];
      }
    } else if (line && !line.startsWith("#")) {
      urls.push(resolveUrl(baseUrl, line));
    }
  }

  if (initUri) {
    urls.unshift(resolveUrl(baseUrl, initUri));
  }

  return urls;
}

function resolveUrl(base, relative) {
  try {
    return new URL(relative, base).href;
  } catch {
    return relative;
  }
}
