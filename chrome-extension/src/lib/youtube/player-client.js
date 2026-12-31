/**
 * @typedef {import('./metadata-narrower.js').StreamVariant} StreamVariant
 * @typedef {import('./metadata-narrower.js').VideoMetadata} VideoMetadata
 */

import { loadWatchPageContext } from "./api-key.js";
import {
  buildBaseClientProfiles,
  clientHeaderId,
  describeClient,
} from "./client-profiles.js";
import { buildEffectiveClientProfiles } from "./geo-bypass.js";
import { buildSapisidAuthorization } from "./sapisid-auth.js";
import { yurudoFetch } from "../http/fetch.js";

const MAX_PROBE_FAILURES = 5;
const ORIGIN = "https://www.youtube.com";

/**
 * @param {string} videoId
 * @param {string} pageUrl
 * @param {boolean} geoBypassEnabled
 * @param {string} geoBypassCountries
 * @param {(msg: string) => void} [log]
 * @returns {Promise<VideoMetadata>}
 */
export async function getYouTubeMetadata(
  videoId,
  pageUrl,
  geoBypassEnabled,
  geoBypassCountries,
  log,
) {
  const watch = await loadWatchPageContext(videoId, log);

  // Fast path: HTML already embeds a playable player response for this session.
  if (watch.initialPlayer) {
    const fromHtml = await tryMetadataFromPlayerRoot(
      watch.initialPlayer,
      videoId,
      pageUrl,
      log,
      "ytInitialPlayerResponse",
    );
    if (fromHtml) {
      return fromHtml;
    }
  }

  const playerUrl = `https://www.youtube.com/youtubei/v1/player?key=${encodeURIComponent(watch.apiKey)}`;
  const authHeader = await buildSapisidAuthorization();
  if (authHeader) {
    log?.("SAPISIDHASH auth ready for Innertube.");
  } else {
    log?.("No SAPISID cookie — WEB clients may 403; will try ANDROID/IOS without cookies.");
  }

  const baseProfiles = buildBaseClientProfiles();
  // Try base clients first, then geo-expanded list (avoid 98× 403 spam up front).
  /** @type {Record<string, unknown>[]} */
  let profiles = baseProfiles.map((p) => ({ ...p }));
  if (geoBypassEnabled) {
    const expanded = buildEffectiveClientProfiles(
      baseProfiles,
      true,
      geoBypassCountries,
    );
    const seen = new Set(profiles.map((p) => describeClient(p)));
    for (const p of expanded) {
      const label = describeClient(p);
      if (!seen.has(label)) {
        profiles.push(p);
        seen.add(label);
      }
    }
    if (profiles.length > baseProfiles.length) {
      log?.(`Geo-bypass: ${profiles.length} Innertube profile variants (base first).`);
    }
  }

  /** @type {string | null} */
  let lastIssue = null;
  let probeFailures = 0;
  let consecutivePlayer403 = 0;

  for (const client of profiles) {
    const label = describeClient(client);
    try {
      log?.(`Player client: ${label}`);
      const clientPayload = { ...client };
      delete clientPayload.clientId;
      delete clientPayload.omitCredentials;
      if (watch.visitorData && !clientPayload.visitorData) {
        clientPayload.visitorData = watch.visitorData;
      }

      const root = await postPlayer(
        playerUrl,
        videoId,
        clientPayload,
        client,
        label,
        authHeader,
        log,
      );
      consecutivePlayer403 = 0;

      const playable = isPlayable(root);
      if (!playable.ok) {
        lastIssue = playable.reason ?? "playabilityStatus not OK";
        log?.(`→ playability: ${lastIssue}`);
        continue;
      }

      const title = readTitle(root);
      const streaming = root.streamingData;
      if (!streaming || typeof streaming !== "object") {
        lastIssue = "no streamingData";
        log?.("→ no streamingData");
        continue;
      }

      const variants = buildVariants(streaming);
      if (variants.length === 0) {
        lastIssue = "no direct stream URLs for this client";
        log?.("→ no direct stream URLs");
        continue;
      }

      const probeOk = await probeVariants(variants, pageUrl, log);
      if (!probeOk) {
        probeFailures++;
        lastIssue = "stream probe returned non-success (likely 403)";
        log?.("→ stream probe failed");
        if (probeFailures >= MAX_PROBE_FAILURES) {
          throw new Error(
            "YouTube: googlevideo CDN probe failed repeatedly. Check network or sign in on youtube.com.",
          );
        }
        continue;
      }

      log?.(`Streams resolved with client ${label}`);
      return { videoId, title, variants, pageUrl };
    } catch (err) {
      lastIssue = err instanceof Error ? err.message : String(err);
      log?.(`error (${label}): ${lastIssue}`);
      if (/HTTP 403/i.test(lastIssue)) {
        consecutivePlayer403++;
        if (consecutivePlayer403 >= 3) {
          log?.("Player 403 streak — preferring remaining cookie-less clients next.");
        }
      }
    }
  }

  throw new Error(
    `YouTube: could not resolve streams via Innertube.${lastIssue ? ` Last: ${lastIssue}` : ""}`,
  );
}

/**
 * @param {Record<string, unknown>} root
 * @param {string} videoId
 * @param {string} pageUrl
 * @param {(msg: string) => void} [log]
 * @param {string} sourceLabel
 * @returns {Promise<VideoMetadata | null>}
 */
async function tryMetadataFromPlayerRoot(root, videoId, pageUrl, log, sourceLabel) {
  const playable = isPlayable(root);
  if (!playable.ok) {
    log?.(`→ playability (${sourceLabel}): ${playable.reason ?? "not OK"}`);
    return null;
  }

  const title = readTitle(root);
  const streaming = root.streamingData;
  if (!streaming || typeof streaming !== "object") {
    log?.(`→ no streamingData (${sourceLabel})`);
    return null;
  }

  const variants = buildVariants(streaming);
  if (variants.length === 0) {
    log?.(`→ no direct stream URLs (${sourceLabel})`);
    return null;
  }

  const probeOk = await probeVariants(variants, pageUrl, log);
  if (!probeOk) {
    log?.(`→ stream probe failed (${sourceLabel})`);
    return null;
  }

  log?.(`Streams resolved via ${sourceLabel}`);
  return { videoId, title, variants, pageUrl };
}

/**
 * @param {string} playerUrl
 * @param {string} videoId
 * @param {Record<string, unknown>} clientPayload context.client body
 * @param {Record<string, unknown>} clientMeta profile flags (omitCredentials, clientId)
 * @param {string} clientLabel
 * @param {string | null} authHeader
 * @param {(msg: string) => void} [log]
 */
async function postPlayer(
  playerUrl,
  videoId,
  clientPayload,
  clientMeta,
  clientLabel,
  authHeader,
  log,
) {
  const payload = {
    context: { client: clientPayload },
    videoId,
    contentCheckOk: true,
    racyCheckOk: true,
  };

  /** @type {Record<string, string>} */
  const headers = {
    Accept: "application/json",
    "Content-Type": "application/json",
    Origin: ORIGIN,
    "X-Youtube-Client-Name": String(clientHeaderId(clientMeta) ?? ""),
    "X-Youtube-Client-Version":
      typeof clientPayload.clientVersion === "string"
        ? clientPayload.clientVersion
        : "",
  };
  if (!headers["X-Youtube-Client-Name"]) {
    delete headers["X-Youtube-Client-Name"];
  }
  if (!headers["X-Youtube-Client-Version"]) {
    delete headers["X-Youtube-Client-Version"];
  }

  const omitCreds = clientMeta.omitCredentials === true;
  if (!omitCreds && authHeader) {
    headers.Authorization = authHeader;
  }

  // User-Agent is a forbidden fetch header in extensions — put it only in context.client.

  const response = await yurudoFetch(playerUrl, {
    method: "POST",
    referer: `${ORIGIN}/`,
    headers,
    credentials: omitCreds ? "omit" : "include",
    body: JSON.stringify(payload),
  });

  log?.(`POST player → HTTP ${response.status} (${clientLabel})`);
  if (!response.ok) {
    throw new Error(`Innertube player HTTP ${response.status}`);
  }

  return /** @type {Record<string, unknown>} */ (await response.json());
}

/** @param {Record<string, unknown>} root */
function isPlayable(root) {
  const ps = root.playabilityStatus;
  if (!ps || typeof ps !== "object") {
    return { ok: true, reason: null };
  }
  const status = typeof ps.status === "string" ? ps.status : "";
  if (status.toUpperCase() === "OK") {
    return { ok: true, reason: null };
  }
  const reason =
    typeof ps.reason === "string" ? `${status}: ${ps.reason}` : status;
  return { ok: false, reason };
}

/** @param {Record<string, unknown>} root */
function readTitle(root) {
  const vd = root.videoDetails;
  if (vd && typeof vd === "object" && typeof vd.title === "string") {
    return vd.title;
  }
  return "youtube_video";
}

/** @param {unknown} streaming */
function buildVariants(streaming) {
  /** @type {StreamVariant[]} */
  const variants = [];

  let bestProgressive = /** @type {{ url: string, height: number | null } | null} */ (
    null
  );

  const formats = streaming.formats;
  if (Array.isArray(formats)) {
    for (const f of formats) {
      const parsed = parseProgressiveMp4(f);
      if (!parsed) {
        continue;
      }
      if (
        !bestProgressive ||
        (parsed.height ?? 0) > (bestProgressive.height ?? 0)
      ) {
        bestProgressive = parsed;
      }
    }
  }

  if (bestProgressive) {
    variants.push({
      role: "progressive",
      height: bestProgressive.height,
      url: bestProgressive.url,
      label: "progressive",
      bitrateKbps: null,
    });
  }

  const adaptive = streaming.adaptiveFormats;
  if (Array.isArray(adaptive)) {
    const bestVideo = pickBestDashVideoMp4(adaptive);
    const bestAudio = pickBestDashAudioM4a(adaptive);
    if (bestVideo) {
      variants.push({
        role: "dash_video",
        height: bestVideo.height,
        url: bestVideo.url,
        label: `dash_video_${bestVideo.height ?? "unk"}`,
        bitrateKbps: bestVideo.bitrateKbps,
      });
    }
    if (bestAudio) {
      variants.push({
        role: "dash_audio",
        height: null,
        url: bestAudio.url,
        label: "dash_audio_m4a",
        bitrateKbps: bestAudio.bitrateKbps,
      });
    }
  }

  return variants;
}

/** @param {unknown} format */
function parseProgressiveMp4(format) {
  if (!format || typeof format !== "object") {
    return null;
  }
  const mime =
    typeof format.mimeType === "string" ? format.mimeType : "";
  if (!mime.includes("video/mp4")) {
    return null;
  }
  const url = typeof format.url === "string" ? format.url : "";
  if (!url.startsWith("http")) {
    return null;
  }
  const height =
    typeof format.height === "number" ? format.height : null;
  return { url, height };
}

/**
 * Prefer AVC/H.264 over AV1/VP9 in MP4 — Windows players often mute or choke on AV1 muxes.
 * Rank: higher height, then codec rank, then bitrate.
 * @param {unknown[]} adaptiveFormats
 */
function pickBestDashVideoMp4(adaptiveFormats) {
  /** @type {{ url: string, height: number | null, bitrateKbps: number | null, codecRank: number } | null} */
  let best = null;
  for (const f of adaptiveFormats) {
    if (!f || typeof f !== "object") {
      continue;
    }
    const mime = typeof f.mimeType === "string" ? f.mimeType : "";
    if (!mime.includes("video/mp4")) {
      continue;
    }
    const url = typeof f.url === "string" ? f.url : "";
    if (!url.startsWith("http")) {
      continue;
    }
    const height = typeof f.height === "number" ? f.height : null;
    const bitrateKbps = readBitrateKbps(f);
    const codecRank = videoCodecRank(mime);
    if (
      !best ||
      (height ?? 0) > (best.height ?? 0) ||
      ((height ?? 0) === (best.height ?? 0) && codecRank > best.codecRank) ||
      ((height ?? 0) === (best.height ?? 0) &&
        codecRank === best.codecRank &&
        (bitrateKbps ?? 0) > (best.bitrateKbps ?? 0))
    ) {
      best = { url, height, bitrateKbps, codecRank };
    }
  }
  return best;
}

/** @param {string} mime */
function videoCodecRank(mime) {
  const m = mime.toLowerCase();
  if (m.includes("avc1") || m.includes("avc3")) {
    return 3;
  }
  if (m.includes("hev1") || m.includes("hvc1")) {
    return 2;
  }
  if (m.includes("av01")) {
    return 1;
  }
  return 0;
}

/**
 * Only AAC in MP4 (mp4a) — never Opus/WebM. Windows often plays Opus-in-MP4 as mute.
 * @param {unknown[]} adaptiveFormats
 */
function pickBestDashAudioM4a(adaptiveFormats) {
  /** @type {{ url: string, bitrateKbps: number | null, isAac: boolean } | null} */
  let best = null;
  for (const f of adaptiveFormats) {
    if (!f || typeof f !== "object") {
      continue;
    }
    const mime = typeof f.mimeType === "string" ? f.mimeType : "";
    if (!mime.includes("audio/mp4")) {
      continue;
    }
    const isAac = mime.toLowerCase().includes("mp4a");
    const url = typeof f.url === "string" ? f.url : "";
    if (!url.startsWith("http")) {
      continue;
    }
    const bitrateKbps = readBitrateKbps(f) ?? 0;
    if (
      !best ||
      (isAac && !best.isAac) ||
      (isAac === best.isAac && bitrateKbps > (best.bitrateKbps ?? 0))
    ) {
      best = { url, bitrateKbps, isAac };
    }
  }
  return best ? { url: best.url, bitrateKbps: best.bitrateKbps } : null;
}

/** @param {Record<string, unknown>} f */
function readBitrateKbps(f) {
  if (typeof f.averageBitrate === "number") {
    return Math.round(f.averageBitrate / 1000);
  }
  if (typeof f.bitrate === "number") {
    return f.bitrate > 10_000
      ? Math.round(f.bitrate / 1000)
      : f.bitrate;
  }
  return null;
}

/**
 * @param {StreamVariant[]} variants
 * @param {string} referer
 * @param {(msg: string) => void} [log]
 */
async function probeVariants(variants, referer, log) {
  const candidate =
    variants.find((v) => v.role === "progressive") ??
    variants.find((v) => v.role === "dash_video") ??
    variants[0];

  try {
    const response = await yurudoFetch(candidate.url, {
      method: "GET",
      referer,
      headers: { Range: "bytes=0-1" },
    });
    log?.(`Probe ${candidate.role} → HTTP ${response.status}`);
    return response.ok || response.status === 206;
  } catch (err) {
    log?.(`Probe failed: ${err instanceof Error ? err.message : err}`);
    return false;
  }
}
