/**
 * Remote version check via version.json on GitHub (branch main).
 * Chrome does NOT allow sideloaded extensions to self-update — we only notify the user.
 */

export const DEFAULT_VERSION_MANIFEST_URL =
  "https://raw.githubusercontent.com/PTah/video-downloader/main/chrome-extension/version.json";

const STORAGE_LAST_CHECK = "yurudoUpdateLastCheck";
const STORAGE_LAST_NOTIFIED = "yurudoUpdateLastNotifiedVersion";

/**
 * @typedef {{
 *   version: string,
 *   branch?: string,
 *   releasePage?: string,
 *   downloadUrl?: string,
 *   installGuide?: string,
 *   releaseNotes?: string,
 *   versionManifest?: string,
 * }} RemoteVersionInfo
 */

/**
 * @param {string} [manifestUrl]
 * @returns {Promise<{ status: 'current' | 'update-available' | 'error', local: string, remote?: RemoteVersionInfo, error?: string }>}
 */
export async function checkForUpdates(manifestUrl = DEFAULT_VERSION_MANIFEST_URL) {
  const local = chrome.runtime.getManifest().version;

  try {
    const response = await fetch(manifestUrl, { cache: "no-store" });
    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }
    const remote = /** @type {RemoteVersionInfo} */ (await response.json());
    if (!remote.version) {
      throw new Error("version.json has no version field");
    }

    await chrome.storage.local.set({ [STORAGE_LAST_CHECK]: Date.now() });

    if (compareSemver(remote.version, local) > 0) {
      return { status: "update-available", local, remote };
    }
    return { status: "current", local, remote };
  } catch (err) {
    return {
      status: "error",
      local,
      error: err instanceof Error ? err.message : String(err),
    };
  }
}

/**
 * Notify once per remote version (badge + optional notification).
 * @param {RemoteVersionInfo} remote
 */
export async function notifyUpdateAvailable(remote) {
  const data = await chrome.storage.local.get(STORAGE_LAST_NOTIFIED);
  if (data[STORAGE_LAST_NOTIFIED] === remote.version) {
    return;
  }

  await chrome.storage.local.set({ [STORAGE_LAST_NOTIFIED]: remote.version });
  chrome.action.setBadgeText({ text: "↑" });
  chrome.action.setBadgeBackgroundColor({ color: "#c0392b" });
  chrome.action.setTitle({
    title: `Yurudo ${chrome.runtime.getManifest().version} → доступна ${remote.version}. Откройте настройки.`,
  });

  if (chrome.notifications) {
    const url = remote.releasePage ?? remote.installGuide ?? remote.downloadUrl ?? "";
    chrome.notifications.create(`yurudo-update-${remote.version}`, {
      type: "basic",
      iconUrl: chrome.runtime.getURL("icons/icon128.png"),
      title: `Yurudo ${remote.version} доступен`,
      message:
        (remote.releaseNotes ?? "Обновите расширение вручную (git pull + Reload).") +
        (url ? " См. GitHub Releases." : ""),
    });
  }
}

/** Clear update badge after user opens options or dismisses. */
export async function clearUpdateBadge() {
  chrome.action.setBadgeText({ text: "" });
  chrome.action.setTitle({ title: "Yurudo — скачать видео" });
}

/**
 * @param {boolean} enabled
 * @param {string} [manifestUrl]
 */
export async function runScheduledUpdateCheck(enabled, manifestUrl) {
  if (!enabled) {
    return;
  }
  const result = await checkForUpdates(manifestUrl);
  if (result.status === "update-available" && result.remote) {
    await notifyUpdateAvailable(result.remote);
  }
  return result;
}

/** @returns {Promise<number | null>} */
export async function getLastCheckTimestamp() {
  const data = await chrome.storage.local.get(STORAGE_LAST_CHECK);
  return typeof data[STORAGE_LAST_CHECK] === "number" ? data[STORAGE_LAST_CHECK] : null;
}

/** @param {string} a @param {string} b @returns {number} */
export function compareSemver(a, b) {
  const pa = a.split(".").map((x) => Number.parseInt(x, 10) || 0);
  const pb = b.split(".").map((x) => Number.parseInt(x, 10) || 0);
  for (let i = 0; i < Math.max(pa.length, pb.length); i++) {
    const da = pa[i] ?? 0;
    const db = pb[i] ?? 0;
    if (da !== db) {
      return da > db ? 1 : -1;
    }
  }
  return 0;
}
