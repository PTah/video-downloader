import { extractRutubeVideoId } from "../youtube/url.js";
import { yurudoFetch } from "../http/fetch.js";

/**
 * @param {string} urlText
 */
export function looksLikeRutubePlaylistUrl(urlText) {
  try {
    const url = new URL(urlText);
    if (!url.hostname.includes("rutube.ru")) {
      return false;
    }
    if (/^\/plst\/\d+/i.test(url.pathname)) {
      return true;
    }
    return Boolean(url.searchParams.get("pl_id") && url.searchParams.get("pl_type"));
  } catch {
    return false;
  }
}

/**
 * @param {string} playlistUrl
 * @param {(count: number) => void} [onProgress]
 * @param {(msg: string) => void} [log]
 * @returns {Promise<string[]>}
 */
export async function getRutubePlaylistVideoUrls(playlistUrl, onProgress, log) {
  const parsed = parseRutubePlaylistRef(playlistUrl);
  if (!parsed) {
    throw new Error("Could not parse RuTube playlist from URL.");
  }

  /** @type {string[]} */
  const urls = [];
  let page = 1;

  while (true) {
    const apiUrl = buildPlaylistPageUrl(parsed, page);
    log?.(`GET ${apiUrl}`);
    const data = await fetchPlaylistJson(apiUrl, playlistUrl);
    const results = Array.isArray(data.results) ? data.results : [];
    if (results.length === 0) {
      break;
    }

    for (const item of results) {
      const videoId =
        typeof item.id === "string"
          ? item.id
          : typeof item.video_id === "string"
            ? item.video_id
            : null;
      if (videoId && videoId.length >= 32) {
        urls.push(`https://rutube.ru/video/${videoId}/`);
      }
    }

    onProgress?.(urls.length);

    const hasNext = Boolean(data.has_next ?? data.next);
    const pageCount = Number(data.page_count ?? 0);
    if (!hasNext && pageCount > 0 && page >= pageCount) {
      break;
    }
    if (results.length < (Number(data.per_page) || 20)) {
      break;
    }
    page++;
    if (page > 200) {
      log?.("RuTube playlist: page limit reached (200).");
      break;
    }
  }

  const unique = [...new Set(urls)];
  if (unique.length === 0) {
    throw new Error("RuTube playlist returned no videos.");
  }
  return unique;
}

/**
 * @param {string} inputUrl
 * @returns {{ kind: string, id: string } | null}
 */
function parseRutubePlaylistRef(inputUrl) {
  let url;
  try {
    url = new URL(inputUrl);
  } catch {
    return null;
  }

  const plstMatch = url.pathname.match(/^\/plst\/(\d+)/i);
  if (plstMatch?.[1]) {
    return { kind: "custom", id: plstMatch[1] };
  }

  const plId = url.searchParams.get("pl_id");
  const plType = url.searchParams.get("pl_type");
  if (plId && plType) {
    return { kind: plType, id: plId };
  }

  const videoId = extractRutubeVideoId(inputUrl);
  if (videoId && plId && plType) {
    return { kind: plType, id: plId };
  }

  return null;
}

/** @param {{ kind: string, id: string }} ref @param {number} page */
function buildPlaylistPageUrl(ref, page) {
  if (ref.kind === "custom") {
    return `https://rutube.ru/api/playlist/custom/${encodeURIComponent(ref.id)}/videos/?page=${page}&format=json`;
  }
  return `https://rutube.ru/api/playlist/${encodeURIComponent(ref.kind)}/${encodeURIComponent(ref.id)}/?page=${page}&format=json`;
}

/** @param {string} apiUrl @param {string} referer */
async function fetchPlaylistJson(apiUrl, referer) {
  const response = await yurudoFetch(apiUrl, {
    referer,
    headers: { Accept: "application/json" },
  });
  if (!response.ok) {
    throw new Error(`RuTube playlist API HTTP ${response.status}`);
  }
  return /** @type {Record<string, unknown>} */ (await response.json());
}
