import { applyProxyFromSettings } from "./lib/proxy.js";
import {
  cancelJob,
  getJob,
  loadPersistedJob,
  startDownloadJob,
} from "./lib/job-manager.js";
import { loadSettings } from "./lib/settings.js";
import {
  checkForUpdates,
  notifyUpdateAvailable,
  runScheduledUpdateCheck,
} from "./lib/update-checker.js";
import { exportYoutubeCookiesNetscape } from "./lib/cookies/browser-export.js";
import { getPlaylistWatchUrls } from "./lib/youtube/playlist-client.js";
import { getRutubePlaylistVideoUrls } from "./lib/rutube/playlist-client.js";
import { clearArchive } from "./lib/archive.js";

const UPDATE_ALARM = "yurudo-update-check";

async function bootstrap() {
  await applyProxyFromSettings().catch(() => {});
  await scheduleUpdateChecks();
  const settings = await loadSettings();
  if (settings.updateCheckEnabled) {
    runScheduledUpdateCheck(true, settings.updateManifestUrl).catch(() => {});
  }
}

chrome.runtime.onInstalled.addListener(() => {
  bootstrap();
});

chrome.runtime.onStartup.addListener(() => {
  bootstrap();
});

chrome.alarms.onAlarm.addListener((alarm) => {
  if (alarm.name !== UPDATE_ALARM) {
    return;
  }
  loadSettings().then((settings) => {
    if (settings.updateCheckEnabled) {
      runScheduledUpdateCheck(true, settings.updateManifestUrl).catch(() => {});
    }
  });
});

chrome.storage.onChanged.addListener((changes, area) => {
  if (area !== "sync") {
    return;
  }
  if (changes.proxyEnabled || changes.proxyUrl) {
    applyProxyFromSettings().catch(() => {});
  }
  if (changes.updateCheckEnabled) {
    scheduleUpdateChecks();
  }
});

async function scheduleUpdateChecks() {
  await chrome.alarms.clear(UPDATE_ALARM);
  const settings = await loadSettings();
  if (!settings.updateCheckEnabled) {
    return;
  }
  await chrome.alarms.create(UPDATE_ALARM, { periodInMinutes: 12 * 60 });
}

chrome.runtime.onMessage.addListener((message, _sender, sendResponse) => {
  if (message?.type === "yurudo/download") {
    const jobId = startDownloadJob(message.pageUrl, "Page download");
    sendResponse({ ok: true, jobId, files: [], logs: ["Job started"] });
    return false;
  }

  if (message?.type === "yurudo/download-stream") {
    const jobId = startDownloadJob(message.pageUrl, "Popup download", {
      customFileName: message.customFileName,
    });
    sendResponse({ jobId });
    return false;
  }

  if (message?.type === "yurudo/cancel") {
    sendResponse({ ok: cancelJob(message.jobId) });
    return false;
  }

  if (message?.type === "yurudo/get-job") {
    const job = message.jobId ? getJob(message.jobId) : null;
    if (job) {
      sendResponse({ ok: true, job });
      return false;
    }
    loadPersistedJob().then((persisted) => sendResponse({ ok: true, job: persisted }));
    return true;
  }

  if (message?.type === "yurudo/check-updates") {
    loadSettings()
      .then((settings) =>
        checkForUpdates(settings.updateManifestUrl).then((result) => {
          if (result.status === "update-available" && result.remote) {
            return notifyUpdateAvailable(result.remote).then(() => result);
          }
          return result;
        }),
      )
      .then(sendResponse)
      .catch((err) =>
        sendResponse({
          status: "error",
          local: chrome.runtime.getManifest().version,
          error: err instanceof Error ? err.message : String(err),
        }),
      );
    return true;
  }

  if (message?.type === "yurudo/export-browser-cookies") {
    exportYoutubeCookiesNetscape()
      .then((text) => sendResponse({ ok: true, text }))
      .catch((err) =>
        sendResponse({
          ok: false,
          error: err instanceof Error ? err.message : String(err),
        }),
      );
    return true;
  }

  if (message?.type === "yurudo/parse-playlist") {
    getPlaylistWatchUrls(message.pageUrl, undefined, undefined)
      .then((urls) => sendResponse({ ok: true, count: urls.length, urls }))
      .catch((err) =>
        sendResponse({
          ok: false,
          error: err instanceof Error ? err.message : String(err),
        }),
      );
    return true;
  }

  if (message?.type === "yurudo/parse-rutube-playlist") {
    getRutubePlaylistVideoUrls(message.pageUrl)
      .then((urls) => sendResponse({ ok: true, count: urls.length, urls }))
      .catch((err) =>
        sendResponse({
          ok: false,
          error: err instanceof Error ? err.message : String(err),
        }),
      );
    return true;
  }

  if (message?.type === "yurudo/clear-archive") {
    clearArchive()
      .then(() => sendResponse({ ok: true }))
      .catch((err) =>
        sendResponse({
          ok: false,
          error: err instanceof Error ? err.message : String(err),
        }),
      );
    return true;
  }

  return false;
});
