import { loadHistory } from "../lib/archive.js";
import { saveSettingsAndApplyProxy } from "../lib/proxy.js";
import { loadSettings, saveSettings } from "../lib/settings.js";
import { clearUpdateBadge } from "../lib/update-checker.js";

const fields = {
  downloadSubfolder: /** @type {HTMLInputElement} */ (document.getElementById("download-subfolder")),
  skipArchived: /** @type {HTMLInputElement} */ (document.getElementById("skip-archived")),
  playlistDelayMs: /** @type {HTMLInputElement} */ (document.getElementById("playlist-delay")),
  playlistMaxItems: /** @type {HTMLInputElement} */ (document.getElementById("playlist-max")),
  forceRedownload: /** @type {HTMLInputElement} */ (document.getElementById("force-redownload")),
  customFileName: /** @type {HTMLInputElement} */ (document.getElementById("custom-filename")),
  quality: /** @type {HTMLSelectElement} */ (document.getElementById("quality")),
  geoBypassEnabled: /** @type {HTMLInputElement} */ (document.getElementById("geo-bypass")),
  dashMode: /** @type {HTMLSelectElement} */ (document.getElementById("dash-mode")),
  googlevideoParallel: /** @type {HTMLInputElement} */ (document.getElementById("googlevideo-parallel")),
  rutubeStreamToDisk: /** @type {HTMLInputElement} */ (document.getElementById("rutube-stream")),
  rutubeUseOffscreen: /** @type {HTMLInputElement} */ (document.getElementById("rutube-offscreen")),
  proxyEnabled: /** @type {HTMLInputElement} */ (document.getElementById("proxy-enabled")),
  proxyUrl: /** @type {HTMLInputElement} */ (document.getElementById("proxy-url")),
  netscapeCookies: /** @type {HTMLTextAreaElement} */ (document.getElementById("netscape-cookies")),
  updateCheckEnabled: /** @type {HTMLInputElement} */ (document.getElementById("update-check-enabled")),
};

const jobLog = /** @type {HTMLPreElement} */ (document.getElementById("job-log"));
const jobProgress = /** @type {HTMLDivElement} */ (document.getElementById("job-progress"));
const jobStage = /** @type {HTMLSpanElement} */ (document.getElementById("job-stage"));
const jobPercent = /** @type {HTMLSpanElement} */ (document.getElementById("job-percent"));
const jobFill = /** @type {HTMLDivElement} */ (document.getElementById("job-fill"));
const updateStatus = /** @type {HTMLParagraphElement} */ (document.getElementById("update-status"));

async function init() {
  const settings = await loadSettings();
  fields.downloadSubfolder.value = settings.downloadSubfolder;
  fields.skipArchived.checked = settings.skipArchived;
  fields.playlistDelayMs.value = String(settings.playlistDelayMs);
  fields.playlistMaxItems.value = String(settings.playlistMaxItems);
  fields.forceRedownload.checked = settings.forceRedownload;
  fields.customFileName.value = settings.customFileName;
  fields.quality.value = settings.quality;
  fields.geoBypassEnabled.checked = settings.geoBypassEnabled;
  fields.dashMode.value = settings.dashMode;
  fields.googlevideoParallel.checked = settings.googlevideoParallel;
  fields.rutubeStreamToDisk.checked = settings.rutubeStreamToDisk;
  fields.rutubeUseOffscreen.checked = settings.rutubeUseOffscreen;
  fields.proxyEnabled.checked = settings.proxyEnabled;
  fields.proxyUrl.value = settings.proxyUrl;
  fields.netscapeCookies.value = settings.netscapeCookies;
  fields.updateCheckEnabled.checked = settings.updateCheckEnabled;

  updateStatus.textContent = `Локальная версия: ${chrome.runtime.getManifest().version}`;

  const history = await loadHistory();
  if (history.length > 0) {
    jobLog.textContent = history
      .slice(0, 10)
      .map((h) => `${h.at}  ${h.videoId}  ${h.fileName}`)
      .join("\n");
  }

  clearUpdateBadge();
  if (settings.updateCheckEnabled) {
    refreshUpdateStatus();
  }

  pollJob();
}

function refreshUpdateStatus() {
  chrome.runtime.sendMessage({ type: "yurudo/check-updates" }, (result) => {
    if (chrome.runtime.lastError) {
      updateStatus.textContent = `Проверка: ${chrome.runtime.lastError.message}`;
      return;
    }
    if (result?.status === "update-available" && result.remote) {
      updateStatus.textContent = `Доступна ${result.remote.version} (у вас ${result.local}). git pull → Обновить на chrome://extensions/`;
      updateStatus.classList.add("update-available");
    } else if (result?.status === "current") {
      updateStatus.textContent = `Актуальная версия ${result.local}.`;
      updateStatus.classList.remove("update-available");
    } else {
      updateStatus.textContent = `Не удалось проверить: ${result?.error ?? "unknown"}`;
    }
  });
}

function bindSettings() {
  fields.downloadSubfolder.addEventListener("change", () =>
    saveSettings({ downloadSubfolder: fields.downloadSubfolder.value.trim() }),
  );
  fields.skipArchived.addEventListener("change", () =>
    saveSettings({ skipArchived: fields.skipArchived.checked }),
  );
  fields.playlistDelayMs.addEventListener("change", () =>
    saveSettings({ playlistDelayMs: Number(fields.playlistDelayMs.value) || 800 }),
  );
  fields.playlistMaxItems.addEventListener("change", () =>
    saveSettings({ playlistMaxItems: Number(fields.playlistMaxItems.value) || 0 }),
  );
  fields.forceRedownload.addEventListener("change", () =>
    saveSettings({ forceRedownload: fields.forceRedownload.checked }),
  );
  fields.customFileName.addEventListener("change", () =>
    saveSettings({ customFileName: fields.customFileName.value.trim() }),
  );
  fields.quality.addEventListener("change", () =>
    saveSettings({ quality: fields.quality.value }),
  );
  fields.geoBypassEnabled.addEventListener("change", () =>
    saveSettings({ geoBypassEnabled: fields.geoBypassEnabled.checked }),
  );
  fields.dashMode.addEventListener("change", () =>
    saveSettings({ dashMode: fields.dashMode.value }),
  );
  fields.googlevideoParallel.addEventListener("change", () =>
    saveSettings({ googlevideoParallel: fields.googlevideoParallel.checked }),
  );
  fields.rutubeStreamToDisk.addEventListener("change", () =>
    saveSettings({ rutubeStreamToDisk: fields.rutubeStreamToDisk.checked }),
  );
  fields.rutubeUseOffscreen.addEventListener("change", () =>
    saveSettings({ rutubeUseOffscreen: fields.rutubeUseOffscreen.checked }),
  );
  fields.proxyEnabled.addEventListener("change", () =>
    saveSettingsAndApplyProxy({ proxyEnabled: fields.proxyEnabled.checked }),
  );
  fields.proxyUrl.addEventListener("change", () =>
    saveSettingsAndApplyProxy({ proxyUrl: fields.proxyUrl.value.trim() }),
  );
  fields.netscapeCookies.addEventListener("change", () =>
    saveSettings({ netscapeCookies: fields.netscapeCookies.value }),
  );
  fields.updateCheckEnabled.addEventListener("change", () =>
    saveSettings({ updateCheckEnabled: fields.updateCheckEnabled.checked }),
  );
}

document.getElementById("check-updates-btn")?.addEventListener("click", () => {
  updateStatus.textContent = "Проверка…";
  refreshUpdateStatus();
});

document.getElementById("open-releases-btn")?.addEventListener("click", () => {
  chrome.tabs.create({
    url: "https://github.com/PTah/video-downloader/releases",
  });
});

document.getElementById("export-cookies-btn")?.addEventListener("click", () => {
  chrome.runtime.sendMessage({ type: "yurudo/export-browser-cookies" }, (response) => {
    if (!response?.ok) {
      alert(response?.error ?? "Export failed");
      return;
    }
    fields.netscapeCookies.value = response.text;
    saveSettings({ netscapeCookies: response.text });
  });
});

document.getElementById("export-settings-btn")?.addEventListener("click", async () => {
  const settings = await loadSettings();
  const blob = new Blob([JSON.stringify(settings, null, 2)], { type: "application/json" });
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = "yurudo-settings.json";
  a.click();
  URL.revokeObjectURL(url);
});

document.getElementById("import-settings-file")?.addEventListener("change", async (ev) => {
  const input = /** @type {HTMLInputElement} */ (ev.target);
  const file = input.files?.[0];
  if (!file) {
    return;
  }
  try {
    const text = await file.text();
    const parsed = JSON.parse(text);
    await saveSettings(parsed);
    await saveSettingsAndApplyProxy({
      proxyEnabled: parsed.proxyEnabled,
      proxyUrl: parsed.proxyUrl,
    });
    location.reload();
  } catch (err) {
    alert(err instanceof Error ? err.message : String(err));
  }
});

document.getElementById("clear-archive")?.addEventListener("click", () => {
  chrome.runtime.sendMessage({ type: "yurudo/clear-archive" }, (response) => {
    if (response?.ok) {
      jobLog.textContent = "Архив очищен.";
    }
  });
});

function renderJobProgress(job) {
  if (!job || !["pending", "running"].includes(job.status)) {
    jobProgress.classList.add("hidden");
    return;
  }
  jobProgress.classList.remove("hidden");
  if (job.bytesTotal && job.bytesTotal > 0) {
    const pct = job.percent ?? Math.round((job.bytesDone / job.bytesTotal) * 100);
    jobFill.style.width = `${pct}%`;
    jobPercent.textContent = `${pct}%`;
    jobStage.textContent = job.stageLabel ?? "Загрузка";
    return;
  }
  if (job.total > 0) {
    const pct = Math.round((job.progress / job.total) * 100);
    jobFill.style.width = `${pct}%`;
    jobPercent.textContent = `${job.progress}/${job.total}`;
    jobStage.textContent = job.stageLabel ?? "Плейлист";
  }
}

function pollJob() {
  chrome.runtime.sendMessage({ type: "yurudo/get-job" }, (response) => {
    if (response?.job) {
      if (response.job.logs?.length) {
        jobLog.textContent = response.job.logs.join("\n");
      }
      renderJobProgress(response.job);
    }
  });
  setTimeout(pollJob, 1500);
}

chrome.runtime.onMessage.addListener((message) => {
  if (message?.type === "yurudo/log") {
    jobLog.textContent += `\n${message.message}`;
  }
  if (message?.type === "yurudo/progress") {
    renderJobProgress(message);
  }
});

bindSettings();
init();
