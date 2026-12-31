import { listHlsSegmentUrls } from "./hls-download.js";
import { yurudoFetchBytes } from "./http/fetch.js";

const DB_NAME = "yurudo-hls";
const STORE = "segments";

/**
 * @param {string} jobKey
 * @returns {Promise<IDBDatabase>}
 */
function openDb(jobKey) {
  return new Promise((resolve, reject) => {
    const request = indexedDB.open(`${DB_NAME}-${jobKey}`, 1);
    request.onupgradeneeded = () => {
      const db = request.result;
      if (!db.objectStoreNames.contains(STORE)) {
        db.createObjectStore(STORE);
      }
    };
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
  });
}

/** @param {string} jobKey @param {number} index @param {Uint8Array} data */
async function putSegment(jobKey, index, data) {
  const db = await openDb(jobKey);
  await new Promise((resolve, reject) => {
    const tx = db.transaction(STORE, "readwrite");
    tx.objectStore(STORE).put(data, index);
    tx.oncomplete = () => resolve(undefined);
    tx.onerror = () => reject(tx.error);
  });
  db.close();
}

/** @param {string} jobKey @param {number} count */
async function buildBlobFromSegments(jobKey, count) {
  /** @type {BlobPart[]} */
  const parts = [];
  const db = await openDb(jobKey);
  for (let i = 0; i < count; i++) {
    const bytes = await new Promise((resolve, reject) => {
      const tx = db.transaction(STORE, "readonly");
      const req = tx.objectStore(STORE).get(i);
      req.onsuccess = () => resolve(req.result);
      req.onerror = () => reject(req.error);
    });
    if (bytes) {
      parts.push(bytes);
    }
  }
  db.close();
  await deleteDb(jobKey);
  return new Blob(parts, { type: "video/mp4" });
}

/** @param {string} jobKey */
async function deleteDb(jobKey) {
  return new Promise((resolve, reject) => {
    const req = indexedDB.deleteDatabase(`${DB_NAME}-${jobKey}`);
    req.onsuccess = () => resolve(undefined);
    req.onerror = () => reject(req.error);
  });
}

/**
 * Download HLS storing one segment at a time in IndexedDB (lower peak RAM in SW).
 * @param {string} jobKey
 * @param {string} masterUrl
 * @param {string} referer
 * @param {(msg: string) => void} [log]
 * @param {AbortSignal} [signal]
 */
export async function downloadHlsViaIdb(jobKey, masterUrl, referer, log, signal, onProgress) {
  const segmentUrls = await listHlsSegmentUrls(masterUrl, referer, log);

  for (let i = 0; i < segmentUrls.length; i++) {
    signal?.throwIfAborted?.();
    log?.(`HLS segment ${i + 1}/${segmentUrls.length} → IDB`);
    onProgress?.(i, segmentUrls.length);
    const bytes = await yurudoFetchBytes(segmentUrls[i], { referer, signal });
    await putSegment(jobKey, i, bytes);
    onProgress?.(i + 1, segmentUrls.length);
  }

  log?.("HLS: сборка Blob из IDB…");
  return buildBlobFromSegments(jobKey, segmentUrls.length);
}

/**
 * Ask offscreen document to download HLS (separate JS heap).
 * @param {string} jobKey
 * @param {string} masterUrl
 * @param {string} referer
 * @param {string} fileName
 */
export async function downloadHlsViaOffscreen(jobKey, masterUrl, referer, fileName) {
  await ensureOffscreenDocument();

  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => reject(new Error("Offscreen HLS timeout")), 3_600_000);

    const listener = (message) => {
      if (message?.type !== "yurudo/offscreen-hls-done") {
        return;
      }
      if (message.jobKey !== jobKey) {
        return;
      }
      clearTimeout(timeout);
      chrome.runtime.onMessage.removeListener(listener);
      if (message.ok) {
        resolve(message.downloadId);
      } else {
        reject(new Error(message.error ?? "Offscreen HLS failed"));
      }
    };

    chrome.runtime.onMessage.addListener(listener);
    chrome.runtime.sendMessage({
      type: "yurudo/offscreen-hls-start",
      jobKey,
      masterUrl,
      referer,
      fileName,
    });
  });
}

async function ensureOffscreenDocument() {
  if (!chrome.offscreen) {
    return;
  }
  const contexts = await chrome.runtime.getContexts({
    contextTypes: ["OFFSCREEN_DOCUMENT"],
  });
  if (contexts.length > 0) {
    return;
  }
  await chrome.offscreen.createDocument({
    url: "src/offscreen/offscreen.html",
    reasons: ["WORKERS"],
    justification: "RuTube HLS assembly in separate heap",
  });
}
