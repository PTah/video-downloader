/**
 * YouTube WEB auth: Authorization: SAPISIDHASH timestamp_sha1
 * Required when browser cookies are sent — otherwise Innertube often returns HTTP 403.
 */

const ORIGIN = "https://www.youtube.com";

/**
 * @returns {Promise<string | null>}
 */
export async function buildSapisidAuthorization() {
  const sapisid = await readSapisidCookie();
  if (!sapisid) {
    return null;
  }

  const timestamp = Math.floor(Date.now() / 1000);
  const input = `${timestamp} ${sapisid} ${ORIGIN}`;
  const digest = await sha1Hex(input);
  return `SAPISIDHASH ${timestamp}_${digest}`;
}

/** @returns {Promise<string | null>} */
async function readSapisidCookie() {
  if (typeof chrome === "undefined" || !chrome.cookies?.get) {
    return null;
  }

  const names = ["SAPISID", "__Secure-3PAPISID", "__Secure-1PAPISID"];
  for (const name of names) {
    try {
      const c = await chrome.cookies.get({ url: ORIGIN, name });
      if (c?.value) {
        return c.value;
      }
    } catch {
      // ignore
    }
  }
  return null;
}

/** @param {string} text */
async function sha1Hex(text) {
  const data = new TextEncoder().encode(text);
  const buf = await crypto.subtle.digest("SHA-1", data);
  return [...new Uint8Array(buf)]
    .map((b) => b.toString(16).padStart(2, "0"))
    .join("");
}
