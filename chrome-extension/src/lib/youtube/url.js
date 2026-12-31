/**
 * @param {string} urlText
 * @returns {string | null}
 */
export function extractYouTubeVideoId(urlText) {
  let url;
  try {
    url = new URL(urlText);
  } catch {
    return null;
  }

  const host = url.hostname.toLowerCase();
  if (host === "youtu.be" || host.endsWith(".youtu.be")) {
    const id = url.pathname.replace(/^\//, "").split("/")[0];
    return id || null;
  }

  if (host.includes("youtube.com")) {
    const v = url.searchParams.get("v");
    if (v) {
      return v;
    }
  }

  return null;
}

/** @param {string} urlText */
export function looksLikeYouTubeUrl(urlText) {
  return (
    urlText.includes("youtube.com") || urlText.includes("youtu.be")
  );
}

/** @param {string} urlText */
export function looksLikeRutubeUrl(urlText) {
  return urlText.includes("rutube.ru");
}

/**
 * @param {string} urlText
 * @returns {string | null}
 */
export function extractRutubeVideoId(urlText) {
  let url;
  try {
    url = new URL(urlText);
  } catch {
    return null;
  }

  const match = url.pathname.match(/\/video\/([0-9a-f-]{36})/i);
  return match?.[1] ?? null;
}
