import { yurudoFetch, yurudoFetchBytes } from "./http/fetch.js";

const CHUNK_SIZE = 512 * 1024;
const MAX_PARALLEL = 6;
const MAX_RETRIES = 4;

/**
 * Fetch large media bytes; parallel Range chunks for googlevideo URLs with clen=.
 * @param {string} url
 * @param {string} referer
 * @param {{
 *   signal?: AbortSignal,
 *   log?: (msg: string) => void,
 *   onProgress?: (done: number, total: number) => void,
 *   parallel?: boolean,
 * }} [options]
 */
export async function fetchMediaBytes(url, referer, options = {}) {
  const totalLen = parseGooglevideoClen(url);
  if (options.parallel !== false && totalLen > CHUNK_SIZE * 2 && isGooglevideoHost(url)) {
    options.log?.(
      `googlevideo parallel: ${Math.ceil(totalLen / CHUNK_SIZE)} chunks (~${formatBytes(totalLen)})`,
    );
    return fetchGooglevideoParallel(url, referer, totalLen, options);
  }

  options.onProgress?.(0, 0);
  const bytes = await yurudoFetchBytes(url, { referer, signal: options.signal });
  options.onProgress?.(bytes.byteLength, bytes.byteLength);
  return bytes;
}

function isGooglevideoHost(url) {
  try {
    return new URL(url).hostname.includes("googlevideo.com");
  } catch {
    return false;
  }
}

/** @param {string} url */
function parseGooglevideoClen(url) {
  try {
    const clen = new URL(url).searchParams.get("clen");
    if (!clen) {
      return 0;
    }
    const n = Number(clen);
    return Number.isFinite(n) && n > 0 ? n : 0;
  } catch {
    return 0;
  }
}

/**
 * @param {string} url
 * @param {string} referer
 * @param {number} totalLen
 */
async function fetchGooglevideoParallel(url, referer, totalLen, options) {
  /** @type {{ first: number, last: number }[]} */
  const ranges = [];
  for (let offset = 0; offset < totalLen; offset += CHUNK_SIZE) {
    ranges.push({
      first: offset,
      last: Math.min(offset + CHUNK_SIZE - 1, totalLen - 1),
    });
  }

  if (ranges.length === 1) {
    const chunk = await fetchRangeWithRetry(
      url,
      referer,
      ranges[0].first,
      ranges[0].last,
      options,
    );
    options.onProgress?.(chunk.byteLength, totalLen);
    return chunk;
  }

  /** @type {(Uint8Array | null)[]} */
  const buffers = new Array(ranges.length).fill(null);
  let doneBytes = 0;
  let nextIndex = 0;

  async function worker() {
    while (true) {
      const idx = nextIndex++;
      if (idx >= ranges.length) {
        return;
      }
      options.signal?.throwIfAborted?.();
      const range = ranges[idx];
      buffers[idx] = await fetchRangeWithRetry(
        url,
        referer,
        range.first,
        range.last,
        options,
      );
      doneBytes += buffers[idx].byteLength;
      options.onProgress?.(doneBytes, totalLen);
    }
  }

  const workers = Array.from(
    { length: Math.min(MAX_PARALLEL, ranges.length) },
    () => worker(),
  );
  await Promise.all(workers);

  const out = new Uint8Array(totalLen);
  let offset = 0;
  for (const chunk of buffers) {
    if (!chunk) {
      throw new Error("googlevideo: missing chunk after parallel fetch");
    }
    out.set(chunk, offset);
    offset += chunk.byteLength;
  }
  return out;
}

async function fetchRangeWithRetry(url, referer, first, last, options) {
  let span = last - first + 1;
  for (let attempt = 0; attempt < MAX_RETRIES; attempt++) {
    options.signal?.throwIfAborted?.();
    try {
      return await fetchRange(url, referer, first, last, options.signal);
    } catch (err) {
      const status = err instanceof HttpStatusError ? err.status : 0;
      const retryable = status === 403 || status === 429 || status >= 500;
      if (retryable && attempt < MAX_RETRIES - 1) {
        const delay = Math.min(3000, 100 * 2 ** attempt);
        options.log?.(
          `googlevideo Range ${first}-${last} → ${status}; retry in ${delay} ms`,
        );
        await sleep(delay);
        continue;
      }
      if (status === 403 && span > 64 * 1024) {
        const mid = first + Math.floor(span / 2) - 1;
        options.log?.(`googlevideo 403: split ${first}-${last} → halves`);
        const left = await fetchRangeWithRetry(url, referer, first, mid, options);
        const right = await fetchRangeWithRetry(url, referer, mid + 1, last, options);
        const merged = new Uint8Array(left.byteLength + right.byteLength);
        merged.set(left, 0);
        merged.set(right, left.byteLength);
        return merged;
      }
      throw err;
    }
  }
  throw new Error(`googlevideo Range ${first}-${last} failed after retries`);
}

async function fetchRange(url, referer, first, last, signal) {
  const response = await yurudoFetch(url, {
    referer,
    signal,
    headers: { Range: `bytes=${first}-${last}` },
  });

  if (response.status === 416) {
    throw new HttpStatusError(416, "Range not satisfiable");
  }
  if (!response.ok) {
    throw new HttpStatusError(response.status, `HTTP ${response.status}`);
  }

  return new Uint8Array(await response.arrayBuffer());
}

class HttpStatusError extends Error {
  /** @param {number} status @param {string} message */
  constructor(status, message) {
    super(message);
    this.status = status;
  }
}

function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

function formatBytes(n) {
  if (n < 1024 * 1024) {
    return `${Math.round(n / 1024)} KiB`;
  }
  return `${(n / (1024 * 1024)).toFixed(1)} MiB`;
}
