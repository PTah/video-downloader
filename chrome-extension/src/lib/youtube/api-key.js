import { yurudoFetchText } from "../http/fetch.js";

const TEST_VIDEO_ID = "jNQXAC9IVRw";

/**
 * @typedef {{
 *   html: string,
 *   apiKey: string,
 *   visitorData: string | null,
 *   initialPlayer: Record<string, unknown> | null,
 * }} WatchPageContext
 */

/**
 * Fetch watch HTML once and extract Innertube key / visitorData / ytInitialPlayerResponse.
 * @param {string} [videoId]
 * @param {(msg: string) => void} [log]
 * @returns {Promise<WatchPageContext>}
 */
export async function loadWatchPageContext(videoId, log) {
  const vid = videoId?.trim() || TEST_VIDEO_ID;
  const watchUrl = `https://www.youtube.com/watch?v=${encodeURIComponent(vid)}`;
  log?.(`GET watch page (v=${vid})`);

  const html = await yurudoFetchText(watchUrl, {
    headers: { Accept: "text/html,application/xhtml+xml" },
  });

  const apiKey = extractApiKey(html);
  if (!apiKey) {
    throw new Error("Could not find INNERTUBE_API_KEY in YouTube HTML.");
  }

  const visitorData = extractVisitorData(html);
  const initialPlayer = extractYtInitialPlayerResponse(html);
  if (initialPlayer) {
    log?.("Found ytInitialPlayerResponse in watch HTML.");
  }

  return { html, apiKey, visitorData, initialPlayer };
}

/**
 * @param {string} [videoId]
 * @param {(msg: string) => void} [log]
 * @deprecated Prefer loadWatchPageContext
 */
export async function getInnertubeApiKey(videoId, log) {
  const ctx = await loadWatchPageContext(videoId, log);
  return ctx.apiKey;
}

/** @param {string} html */
export function extractApiKey(html) {
  const match = html.match(/"INNERTUBE_API_KEY"\s*:\s*"([^"]+)"/);
  return match?.[1] ?? null;
}

/** @param {string} html */
export function extractVisitorData(html) {
  const match =
    html.match(/"VISITOR_DATA"\s*:\s*"([^"]+)"/) ||
    html.match(/"visitorData"\s*:\s*"([^"]+)"/);
  return match?.[1] ?? null;
}

/** @param {string} html */
export function extractYtInitialPlayerResponse(html) {
  const patterns = [
    /ytInitialPlayerResponse\s*=\s*(\{.+?\})\s*;/s,
    /var\s+ytInitialPlayerResponse\s*=\s*(\{.+?\})\s*;/s,
  ];
  for (const re of patterns) {
    const m = html.match(re);
    if (!m?.[1]) {
      continue;
    }
    try {
      return /** @type {Record<string, unknown>} */ (JSON.parse(m[1]));
    } catch {
      // try next
    }
  }

  // Embedded in ytcfg / larger scripts — balanced brace scan after marker
  const marker = "ytInitialPlayerResponse";
  const idx = html.indexOf(marker);
  if (idx < 0) {
    return null;
  }
  const brace = html.indexOf("{", idx);
  if (brace < 0) {
    return null;
  }
  const json = sliceBalancedObject(html, brace);
  if (!json) {
    return null;
  }
  try {
    return /** @type {Record<string, unknown>} */ (JSON.parse(json));
  } catch {
    return null;
  }
}

/** @param {string} s @param {number} startIdx index of '{' */
function sliceBalancedObject(s, startIdx) {
  let depth = 0;
  let inStr = false;
  let esc = false;
  for (let i = startIdx; i < s.length; i++) {
    const ch = s[i];
    if (inStr) {
      if (esc) {
        esc = false;
      } else if (ch === "\\") {
        esc = true;
      } else if (ch === '"') {
        inStr = false;
      }
      continue;
    }
    if (ch === '"') {
      inStr = true;
      continue;
    }
    if (ch === "{") {
      depth++;
    } else if (ch === "}") {
      depth--;
      if (depth === 0) {
        return s.slice(startIdx, i + 1);
      }
    }
  }
  return null;
}
