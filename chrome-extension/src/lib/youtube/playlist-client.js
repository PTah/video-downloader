import { getInnertubeApiKey } from "./api-key.js";
import {
  buildPlaylistClientProfiles,
  clientHeaderId,
} from "./client-profiles.js";
import { buildSapisidAuthorization } from "./sapisid-auth.js";
import { yurudoFetch } from "../http/fetch.js";

/**
 * Innertube browse API for YouTube playlists (port of YouTubePlaylistClient).
 * @param {string} playlistUrl
 * @param {(count: number) => void} [onProgress]
 * @param {(msg: string) => void} [log]
 */
export async function getPlaylistWatchUrls(playlistUrl, onProgress, log) {
  const playlistId = extractPlaylistId(playlistUrl);
  if (!playlistId) {
    throw new Error("Could not extract playlist id from URL.");
  }

  const apiKey = await getInnertubeApiKey(undefined, log);
  const browseUrl = `https://www.youtube.com/youtubei/v1/browse?key=${encodeURIComponent(apiKey)}`;
  const profiles = buildPlaylistClientProfiles();

  /** @type {string | null} */
  let lastIssue = null;

  for (const client of profiles) {
    try {
      const ids = await enumeratePlaylistVideoIds(
        browseUrl,
        playlistId,
        client,
        onProgress,
        log,
      );
      if (ids.length > 0) {
        return [...new Set(ids)].map(toWatchUrl);
      }
      lastIssue = "browse returned no playlistVideoRenderer entries";
    } catch (err) {
      lastIssue = err instanceof Error ? err.message : String(err);
    }
  }

  throw new Error(
    `YouTube playlist: could not enumerate videos.${lastIssue ? ` Last: ${lastIssue}` : ""}`,
  );
}

/**
 * @param {string} inputUrl
 * @returns {string | null}
 */
export function extractPlaylistId(inputUrl) {
  let uri;
  try {
    uri = new URL(inputUrl);
  } catch {
    return null;
  }

  const hostOk =
    uri.hostname.includes("youtube.com") || uri.hostname.includes("youtu.be");
  if (!hostOk) {
    return null;
  }

  const list = uri.searchParams.get("list");
  if (list && list.length >= 10) {
    return list;
  }

  return null;
}

/** @param {string} url */
export function looksLikePlaylistUrl(url) {
  return Boolean(extractPlaylistId(url));
}

/** @param {string} videoId */
function toWatchUrl(videoId) {
  return `https://www.youtube.com/watch?v=${videoId}`;
}

/**
 * @param {string} browseUrl
 * @param {string} playlistId
 * @param {Record<string, unknown>} client
 * @param {(count: number) => void} [onProgress]
 * @param {(msg: string) => void} [log]
 */
async function enumeratePlaylistVideoIds(
  browseUrl,
  playlistId,
  client,
  onProgress,
  log,
) {
  const ids = [];
  const seen = new Set();
  const browseId = playlistId.startsWith("VL")
    ? playlistId
    : `VL${playlistId}`;

  const clientPayload = { ...client };
  delete clientPayload.clientId;
  delete clientPayload.omitCredentials;

  let root = await postBrowse(
    browseUrl,
    { context: { client: clientPayload }, browseId },
    client,
    log,
  );
  throwIfInnertubeError(root);
  collectPlaylistVideoIds(root, seen, ids);
  onProgress?.(ids.length);

  let continuation = extractContinuationToken(root);
  let guard = 0;
  while (continuation && guard++ < 5000) {
    root = await postBrowse(
      browseUrl,
      { context: { client: clientPayload }, continuation },
      client,
      log,
    );
    throwIfInnertubeError(root);
    const before = ids.length;
    collectPlaylistVideoIds(root, seen, ids);
    if (ids.length !== before) {
      onProgress?.(ids.length);
    }
    continuation = extractContinuationToken(root);
  }

  return ids;
}

/** @param {string} browseUrl @param {Record<string, unknown>} payload @param {Record<string, unknown>} clientMeta @param {(msg: string) => void} [log] */
async function postBrowse(browseUrl, payload, clientMeta, log) {
  /** @type {Record<string, string>} */
  const headers = {
    Accept: "application/json",
    "Content-Type": "application/json",
    Origin: "https://www.youtube.com",
  };
  const id = clientHeaderId(clientMeta);
  if (id != null) {
    headers["X-Youtube-Client-Name"] = String(id);
  }
  if (typeof clientMeta.clientVersion === "string") {
    headers["X-Youtube-Client-Version"] = clientMeta.clientVersion;
  }
  const omitCreds = clientMeta.omitCredentials === true;
  if (!omitCreds) {
    const auth = await buildSapisidAuthorization();
    if (auth) {
      headers.Authorization = auth;
    }
  }

  const response = await yurudoFetch(browseUrl, {
    method: "POST",
    referer: "https://www.youtube.com/",
    headers,
    credentials: omitCreds ? "omit" : "include",
    body: JSON.stringify(payload),
  });
  log?.(`POST browse → HTTP ${response.status}`);
  if (!response.ok) {
    throw new Error(`Innertube browse HTTP ${response.status}`);
  }
  return /** @type {Record<string, unknown>} */ (await response.json());
}

/** @param {unknown} root @param {Set<string>} seen @param {string[]} ids */
function collectPlaylistVideoIds(root, seen, ids) {
  walkPlaylist(root, seen, ids);
}

/** @param {unknown} el @param {Set<string>} seen @param {string[]} ids */
function walkPlaylist(el, seen, ids) {
  if (!el || typeof el !== "object") {
    return;
  }

  if (Array.isArray(el)) {
    for (const item of el) {
      walkPlaylist(item, seen, ids);
    }
    return;
  }

  const pvr = /** @type {Record<string, unknown>} */ (el).playlistVideoRenderer;
  if (pvr && typeof pvr === "object") {
    const vid = /** @type {Record<string, unknown>} */ (pvr).videoId;
    if (typeof vid === "string" && vid && !seen.has(vid)) {
      seen.add(vid);
      ids.push(vid);
    }
  }

  for (const value of Object.values(el)) {
    walkPlaylist(value, seen, ids);
  }
}

/** @param {unknown} root */
function extractContinuationToken(root) {
  /** @type {string | null} */
  let best = null;
  walkContinuation(root, (token) => {
    best = token;
  });
  return best;
}

/** @param {unknown} el @param {(token: string) => void} pick */
function walkContinuation(el, pick) {
  if (!el || typeof el !== "object") {
    return;
  }

  if (Array.isArray(el)) {
    for (const item of el) {
      walkContinuation(item, pick);
    }
    return;
  }

  const obj = /** @type {Record<string, unknown>} */ (el);
  tryPickContinuationEndpoint(obj.continuationItemRenderer, pick);
  tryPickContinuationEndpoint(obj.continuationEndpoint, pick);

  for (const value of Object.values(obj)) {
    walkContinuation(value, pick);
  }
}

/** @param {unknown} node @param {(token: string) => void} pick */
function tryPickContinuationEndpoint(node, pick) {
  if (!node || typeof node !== "object") {
    return;
  }
  const endpoint =
    /** @type {Record<string, unknown>} */ (node).continuationEndpoint ??
    node;
  if (!endpoint || typeof endpoint !== "object") {
    return;
  }
  const ep = /** @type {Record<string, unknown>} */ (endpoint);
  const cc = ep.continuationCommand;
  if (cc && typeof cc === "object") {
    const token = /** @type {Record<string, unknown>} */ (cc).token;
    if (typeof token === "string" && token) {
      pick(token);
      return;
    }
  }
  const ncd = ep.nextContinuationData;
  if (ncd && typeof ncd === "object") {
    const cont = /** @type {Record<string, unknown>} */ (ncd).continuation;
    if (typeof cont === "string" && cont) {
      pick(cont);
    }
  }
}

/** @param {Record<string, unknown>} root */
function throwIfInnertubeError(root) {
  /** @type {string[]} */
  const messages = [];
  collectAlerts(root, messages);
  const err = root.error;
  if (err && typeof err === "object") {
    const msg = /** @type {Record<string, unknown>} */ (err).message;
    if (typeof msg === "string" && msg) {
      messages.push(msg);
    }
  }
  if (messages.length > 0) {
    throw new Error(`YouTube playlist browse failed: ${messages.join(" | ")}`);
  }
}

/** @param {unknown} el @param {string[]} messages */
function collectAlerts(el, messages) {
  if (!el || typeof el !== "object") {
    return;
  }
  if (Array.isArray(el)) {
    for (const item of el) {
      collectAlerts(item, messages);
    }
    return;
  }
  const obj = /** @type {Record<string, unknown>} */ (el);
  const ar = obj.alertRenderer;
  if (ar && typeof ar === "object") {
    const text = extractRunsText(/** @type {Record<string, unknown>} */ (ar).text);
    if (text) {
      messages.push(text);
    }
  }
  for (const value of Object.values(obj)) {
    collectAlerts(value, messages);
  }
}

/** @param {unknown} textEl */
function extractRunsText(textEl) {
  if (typeof textEl === "string") {
    return textEl;
  }
  if (!textEl || typeof textEl !== "object") {
    return null;
  }
  const obj = /** @type {Record<string, unknown>} */ (textEl);
  if (typeof obj.simpleText === "string") {
    return obj.simpleText;
  }
  if (Array.isArray(obj.runs)) {
    return obj.runs
      .map((r) =>
        r && typeof r === "object" && typeof r.text === "string" ? r.text : "",
      )
      .join("");
  }
  return null;
}
