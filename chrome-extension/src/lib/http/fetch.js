import { buildCookieHeader } from "../cookies/netscape.js";
import { loadSettingsCached } from "../settings.js";

/**
 * Central fetch wrapper: browser cookies, optional Netscape jar, proxy via chrome.proxy.
 * @param {string} url
 * @param {RequestInit & { referer?: string }} [init]
 */
export async function yurudoFetch(url, init = {}) {
  const settings = await loadSettingsCached();
  const headers = new Headers(init.headers ?? {});

  if (init.referer && !headers.has("Referer")) {
    headers.set("Referer", init.referer);
  }

  const netscapeHeader = buildCookieHeader(settings.netscapeCookies, url);
  if (netscapeHeader) {
    const existing = headers.get("Cookie");
    headers.set(
      "Cookie",
      existing ? `${existing}; ${netscapeHeader}` : netscapeHeader,
    );
  }

  return fetch(url, {
    ...init,
    headers,
    credentials: init.credentials ?? "include",
  });
}

/** @param {string} url @param {RequestInit & { referer?: string }} [init] */
export async function yurudoFetchText(url, init) {
  const response = await yurudoFetch(url, init);
  if (!response.ok) {
    throw new Error(`HTTP ${response.status} for ${new URL(url).hostname}`);
  }
  return response.text();
}

/** @param {string} url @param {RequestInit & { referer?: string }} [init] */
export async function yurudoFetchBytes(url, init) {
  const response = await yurudoFetch(url, init);
  if (!response.ok) {
    throw new Error(`HTTP ${response.status} for ${new URL(url).hostname}`);
  }
  return new Uint8Array(await response.arrayBuffer());
}

/** Stream body bytes without loading whole file into RAM when possible. */
export async function yurudoFetchStream(url, init) {
  const response = await yurudoFetch(url, init);
  if (!response.ok) {
    throw new Error(`HTTP ${response.status} for ${new URL(url).hostname}`);
  }
  if (!response.body) {
    throw new Error("Response has no body stream.");
  }
  return response.body;
}
