/**
 * Netscape cookies.txt parser (subset aligned with desktop Yurudo).
 * @typedef {{ domain: string, path: string, secure: boolean, name: string, value: string }} ParsedCookie
 */

/** @param {string | undefined} fileText */
export function parseNetscapeCookies(fileText) {
  /** @type {ParsedCookie[]} */
  const cookies = [];
  if (!fileText?.trim()) {
    return cookies;
  }

  const now = Math.floor(Date.now() / 1000);
  for (const raw of fileText.split(/\r?\n/)) {
    const line = raw.replace(/^\uFEFF/, "").trimEnd();
    if (!line || (line.startsWith("#") && !line.startsWith("#HttpOnly_"))) {
      continue;
    }

    const parts = line.split("\t");
    if (parts.length < 7) {
      continue;
    }

    let domain = parts[0].trim();
    const path = parts[2].trim() || "/";
    const secure = parts[3].trim().toUpperCase() === "TRUE";
    const expiry = Number.parseInt(parts[4].trim(), 10);
    const name = parts[5].trim();
    const value = parts[6].trim();

    if (domain.startsWith("#HttpOnly_")) {
      domain = domain.slice("#HttpOnly_".length);
    }

    if (!domain || !name) {
      continue;
    }
    if (Number.isFinite(expiry) && expiry > 0 && expiry < now) {
      continue;
    }
    if (!isRelevantYoutubeCookieDomain(domain)) {
      continue;
    }

    cookies.push({ domain, path, secure, name, value });
  }

  return cookies;
}

/** @param {string} domain */
function isRelevantYoutubeCookieDomain(domain) {
  const d = domain.toLowerCase();
  return (
    d.includes("youtube") ||
    d.includes("googlevideo") ||
    d.includes("google.")
  );
}

/**
 * @param {string | undefined} fileText
 * @param {string} requestUrl
 */
export function buildCookieHeader(fileText, requestUrl) {
  const cookies = parseNetscapeCookies(fileText);
  if (cookies.length === 0) {
    return "";
  }

  let host;
  try {
    host = new URL(requestUrl).hostname.toLowerCase();
  } catch {
    return "";
  }

  const pairs = [];
  for (const c of cookies) {
    const domain = c.domain.replace(/^\./, "").toLowerCase();
    if (host === domain || host.endsWith(`.${domain}`)) {
      pairs.push(`${c.name}=${c.value}`);
    }
  }

  return pairs.join("; ");
}

/** @param {string | undefined} fileText */
export function analyzeNetscapeCookies(fileText) {
  const all = parseNetscapeCookies(fileText);
  const names = [...new Set(all.map((c) => c.name))].sort().slice(0, 12);
  return { accepted: all.length, names };
}
