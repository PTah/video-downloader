/**
 * @typedef {import('../youtube/metadata-narrower.js').VideoMetadata} VideoMetadata
 */

import { yurudoFetch } from "../http/fetch.js";

/**
 * @param {string} videoId
 * @param {string} pageUrl
 * @param {(msg: string) => void} [log]
 * @returns {Promise<VideoMetadata>}
 */
export async function getRutubeMetadata(videoId, pageUrl, log) {
  const videoApi = `https://rutube.ru/api/video/${encodeURIComponent(videoId)}/?format=json`;
  log?.(`GET ${videoApi}`);

  let root = await fetchJson(videoApi, pageUrl);
  let title =
    typeof root.title === "string" ? root.title : `rutube_${videoId}`;

  let m3u8 = findM3u8Url(root);
  if (!m3u8) {
    const optionsApi = `https://rutube.ru/api/play/options/${encodeURIComponent(videoId)}/`;
    log?.(`GET ${optionsApi}`);
    root = await fetchJson(optionsApi, pageUrl);
    m3u8 = findM3u8Url(root);
  }

  if (!m3u8) {
    throw new Error("Could not find an m3u8 URL in RuTube API responses.");
  }

  return {
    videoId,
    title,
    pageUrl,
    variants: [
      {
        role: "hls",
        height: null,
        url: m3u8,
        label: "hls",
        bitrateKbps: null,
      },
    ],
  };
}

/** @param {string} url @param {string} referer */
async function fetchJson(url, referer) {
  const response = await yurudoFetch(url, {
    headers: { Accept: "application/json", Referer: referer },
  });
  if (!response.ok) {
    throw new Error(`RuTube API HTTP ${response.status}`);
  }
  return /** @type {Record<string, unknown>} */ (await response.json());
}

/** @param {unknown} element */
function findM3u8Url(element) {
  if (element === null || element === undefined) {
    return null;
  }

  if (typeof element === "string") {
    if (
      element.startsWith("http") &&
      element.toLowerCase().includes(".m3u8")
    ) {
      return element;
    }
    return null;
  }

  if (Array.isArray(element)) {
    for (const item of element) {
      const found = findM3u8Url(item);
      if (found) {
        return found;
      }
    }
    return null;
  }

  if (typeof element === "object") {
    for (const [key, value] of Object.entries(element)) {
      if (
        key.toLowerCase() === "m3u8" &&
        typeof value === "string" &&
        value.includes(".m3u8")
      ) {
        return value;
      }
      const found = findM3u8Url(value);
      if (found) {
        return found;
      }
    }
  }

  return null;
}
