/**
 * @typedef {{ role: string, height: number | null, url: string, label: string, bitrateKbps: number | null }} StreamVariant
 * @typedef {{ videoId: string, title: string, variants: StreamVariant[], pageUrl: string }} VideoMetadata
 */

import { looksLikeYouTubeUrl } from "./url.js";

/**
 * Pick download strategy after Innertube resolution.
 * Extension prefers progressive (single .mp4); DASH returns two variants when needed.
 *
 * @param {import('../settings.js').DownloadQuality} quality
 * @param {VideoMetadata} metadata
 */
export function narrowYouTubeMetadata(quality, metadata) {
  if (!looksLikeYouTubeUrl(metadata.pageUrl)) {
    return metadata;
  }

  const hasYouTubeRoles = metadata.variants.some((v) =>
    ["progressive", "dash_video", "dash_audio"].includes(v.role),
  );
  if (!hasYouTubeRoles) {
    return metadata;
  }

  /** @type {number | null} */
  const targetHeight =
    quality === "1440"
      ? 1440
      : quality === "1080"
        ? 1080
        : quality === "720"
          ? 720
          : null;

  const progressive = metadata.variants.find((v) => v.role === "progressive");
  const dashVideo = metadata.variants
    .filter((v) => v.role === "dash_video")
    .sort((a, b) => (b.height ?? 0) - (a.height ?? 0));
  const dashAudio = metadata.variants.find((v) => v.role === "dash_audio");

  if (dashVideo.length === 0 && progressive) {
    return { ...metadata, variants: [progressive] };
  }

  if (dashVideo.length === 0) {
    throw new Error("YouTube: no DASH video URL available.");
  }

  if (!dashAudio) {
    throw new Error("YouTube: no DASH audio URL available.");
  }

  if (targetHeight === null) {
    const bestDashH = dashVideo[0].height ?? 0;
    const bestProgH = progressive?.height ?? 0;
    if (progressive && bestProgH > 0 && bestDashH > 0 && bestProgH >= bestDashH - 32) {
      return { ...metadata, variants: [progressive] };
    }
    return { ...metadata, variants: [dashVideo[0], dashAudio] };
  }

  const desired = targetHeight;
  const pick = [...dashVideo].sort((a, b) => {
    const da = Math.abs((a.height ?? 0) - desired);
    const db = Math.abs((b.height ?? 0) - desired);
    if (da !== db) {
      return da - db;
    }
    return (b.height ?? 0) - (a.height ?? 0);
  })[0];

  if (progressive?.height) {
    const progH = progressive.height;
    const pickH = pick.height ?? 0;
    if (Math.abs(pickH - desired) >= Math.abs(progH - desired)) {
      return { ...metadata, variants: [progressive] };
    }
  }

  return { ...metadata, variants: [pick, dashAudio] };
}
