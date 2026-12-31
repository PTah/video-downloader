/**
 * Export youtube.com cookies from browser to Netscape format.
 * Requires "cookies" permission.
 */

const YOUTUBE_DOMAINS = [
  "youtube.com",
  ".youtube.com",
  "www.youtube.com",
  "google.com",
  ".google.com",
  "googlevideo.com",
  ".googlevideo.com",
];

/** @returns {Promise<string>} */
export async function exportYoutubeCookiesNetscape() {
  /** @type {chrome.cookies.Cookie[]} */
  const all = [];

  for (const domain of YOUTUBE_DOMAINS) {
    const batch = await chrome.cookies.getAll({ domain });
    all.push(...batch);
  }

  const unique = new Map();
  for (const c of all) {
    const key = `${c.domain}|${c.path}|${c.name}`;
    unique.set(key, c);
  }

  const lines = [
    "# Netscape HTTP Cookie File",
    "# Exported by Yurudo extension",
  ];

  for (const c of unique.values()) {
    const prefix = c.httpOnly ? "#HttpOnly_" : "";
    const domainField = c.domain.startsWith(".") ? c.domain : `.${c.domain}`;
    const flag = c.hostOnly ? "FALSE" : "TRUE";
    const secure = c.secure ? "TRUE" : "FALSE";
    const expiry = c.expirationDate ? Math.floor(c.expirationDate) : 0;
    lines.push(
      `${prefix}${domainField}\t${flag}\t${c.path}\t${secure}\t${expiry}\t${c.name}\t${c.value}`,
    );
  }

  return `${lines.join("\n")}\n`;
}

/** @returns {Promise<number>} */
export async function countYoutubeCookies() {
  let n = 0;
  for (const domain of YOUTUBE_DOMAINS) {
    const batch = await chrome.cookies.getAll({ domain });
    n += batch.length;
  }
  return n;
}
