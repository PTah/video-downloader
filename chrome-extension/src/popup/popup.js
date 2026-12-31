import { analyzeNetscapeCookies } from "../lib/cookies/netscape.js";
import { resolveAndDownload } from "../lib/download-coordinator.js";
import { saveSettingsAndApplyProxy } from "../lib/proxy.js";
import { buildFileName } from "../lib/sanitize.js";
import { loadSettings, saveSettings } from "../lib/settings.js";

const pageUrlInput = /** @type {HTMLInputElement} */ (document.getElementById("page-url"));
const qualitySelect = /** @type {HTMLSelectElement} */ (document.getElementById("quality"));
const customFilenameInput = /** @type {HTMLInputElement} */ (document.getElementById("custom-filename"));
const geoBypassInput = /** @type {HTMLInputElement} */ (document.getElementById("geo-bypass"));
const dashModeSelect = /** @type {HTMLSelectElement} */ (document.getElementById("dash-mode"));
const rutubeStreamInput = /** @type {HTMLInputElement} */ (document.getElementById("rutube-stream"));
const downloadSubfolderInput = /** @type {HTMLInputElement} */ (document.getElementById("download-subfolder"));
const skipArchivedInput = /** @type {HTMLInputElement} */ (document.getElementById("skip-archived"));
const forceRedownloadInput = /** @type {HTMLInputElement} */ (document.getElementById("force-redownload"));
const playlistMaxInput = /** @type {HTMLInputElement} */ (document.getElementById("playlist-max"));
const proxyEnabledInput = /** @type {HTMLInputElement} */ (document.getElementById("proxy-enabled"));
const proxyUrlInput = /** @type {HTMLInputElement} */ (document.getElementById("proxy-url"));
const netscapeCookiesInput = /** @type {HTMLTextAreaElement} */ (document.getElementById("netscape-cookies"));
const cookieStatsEl = /** @type {HTMLParagraphElement} */ (document.getElementById("cookie-stats"));
const downloadBtn = /** @type {HTMLButtonElement} */ (document.getElementById("download-btn"));
const cancelBtn = /** @type {HTMLButtonElement} */ (document.getElementById("cancel-btn"));
const parsePlaylistBtn = /** @type {HTMLButtonElement} */ (document.getElementById("parse-playlist-btn"));
const openOptionsBtn = /** @type {HTMLButtonElement} */ (document.getElementById("open-options-btn"));
const logEl = /** @type {HTMLPreElement} */ (document.getElementById("log"));
const progressWrap = /** @type {HTMLDivElement} */ (document.getElementById("progress-wrap"));
const progressStage = /** @type {HTMLSpanElement} */ (document.getElementById("progress-stage"));
const progressPercent = /** @type {HTMLSpanElement} */ (document.getElementById("progress-percent"));
const progressFill = /** @type {HTMLDivElement} */ (document.getElementById("progress-fill"));

/** @type {number | null} */
let activeJobId = null;

for (const tab of document.querySelectorAll(".tab")) {
  tab.addEventListener("click", () => {
    const name = tab.getAttribute("data-tab");
    document.querySelectorAll(".tab").forEach((t) => t.classList.remove("active"));
    document.querySelectorAll(".panel").forEach((p) => p.classList.remove("active"));
    tab.classList.add("active");
    document.getElementById(`panel-${name}`)?.classList.add("active");
  });
}

function renderLog(lines) {
  logEl.textContent = lines.join("\n");
}

function updateProgress(job) {
  if (!job) {
    return;
  }
  progressWrap.classList.remove("hidden");

  if (job.bytesTotal && job.bytesTotal > 0) {
    const pct = job.percent ?? Math.round((job.bytesDone / job.bytesTotal) * 100);
    progressFill.style.width = `${pct}%`;
    progressPercent.textContent = `${pct}%`;
    progressStage.textContent = job.stageLabel ?? "Загрузка";
    return;
  }

  if (job.total > 0) {
    const pct = Math.round((job.progress / job.total) * 100);
    progressFill.style.width = `${pct}%`;
    progressPercent.textContent = `${job.progress}/${job.total}`;
    progressStage.textContent = job.stageLabel ?? "Плейлист";
  }
}

function hideProgress() {
  progressWrap.classList.add("hidden");
  progressFill.style.width = "0%";
  progressPercent.textContent = "0%";
}

function updateCookieStats() {
  const stats = analyzeNetscapeCookies(netscapeCookiesInput.value);
  cookieStatsEl.textContent = stats.accepted
    ? `Netscape: ${stats.accepted} cookie(s) (${stats.names.join(", ")})`
    : "Netscape: пусто — cookies текущего браузера.";
}

async function init() {
  const settings = await loadSettings();
  qualitySelect.value = settings.quality;
  customFilenameInput.value = settings.customFileName;
  geoBypassInput.checked = settings.geoBypassEnabled;
  dashModeSelect.value = settings.dashMode;
  rutubeStreamInput.checked = settings.rutubeStreamToDisk;
  downloadSubfolderInput.value = settings.downloadSubfolder;
  skipArchivedInput.checked = settings.skipArchived;
  forceRedownloadInput.checked = settings.forceRedownload;
  playlistMaxInput.value = String(settings.playlistMaxItems);
  proxyEnabledInput.checked = settings.proxyEnabled;
  proxyUrlInput.value = settings.proxyUrl;
  netscapeCookiesInput.value = settings.netscapeCookies;
  updateCookieStats();

  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  if (tab?.url && isSupportedPage(tab.url)) {
    pageUrlInput.value = tab.url;
  }

  chrome.runtime.sendMessage({ type: "yurudo/get-job" }, (response) => {
    if (response?.job && ["pending", "running"].includes(response.job.status)) {
      activeJobId = response.job.id;
      downloadBtn.disabled = true;
      cancelBtn.disabled = false;
      renderLog(response.job.logs ?? []);
      updateProgress(response.job);
    }
  });
}

function isSupportedPage(url) {
  return url.includes("youtube.com") || url.includes("rutube.ru");
}

qualitySelect.addEventListener("change", () => saveSettings({ quality: qualitySelect.value }));
customFilenameInput.addEventListener("change", () =>
  saveSettings({ customFileName: customFilenameInput.value.trim() }),
);
geoBypassInput.addEventListener("change", () => saveSettings({ geoBypassEnabled: geoBypassInput.checked }));
dashModeSelect.addEventListener("change", () => saveSettings({ dashMode: dashModeSelect.value }));
rutubeStreamInput.addEventListener("change", () => saveSettings({ rutubeStreamToDisk: rutubeStreamInput.checked }));
downloadSubfolderInput.addEventListener("change", () =>
  saveSettings({ downloadSubfolder: downloadSubfolderInput.value.trim() }),
);
skipArchivedInput.addEventListener("change", () =>
  saveSettings({ skipArchived: skipArchivedInput.checked }),
);
forceRedownloadInput.addEventListener("change", () =>
  saveSettings({ forceRedownload: forceRedownloadInput.checked }),
);
playlistMaxInput.addEventListener("change", () =>
  saveSettings({ playlistMaxItems: Number(playlistMaxInput.value) || 0 }),
);
proxyEnabledInput.addEventListener("change", () =>
  saveSettingsAndApplyProxy({ proxyEnabled: proxyEnabledInput.checked }),
);
proxyUrlInput.addEventListener("change", () =>
  saveSettingsAndApplyProxy({ proxyUrl: proxyUrlInput.value.trim() }),
);
netscapeCookiesInput.addEventListener("change", async () => {
  await saveSettings({ netscapeCookies: netscapeCookiesInput.value });
  updateCookieStats();
});

openOptionsBtn.addEventListener("click", () => {
  chrome.runtime.openOptionsPage();
});

cancelBtn.addEventListener("click", () => {
  if (activeJobId === null) {
    return;
  }
  chrome.runtime.sendMessage({ type: "yurudo/cancel", jobId: activeJobId });
  cancelBtn.disabled = true;
});

parsePlaylistBtn.addEventListener("click", () => {
  const pageUrl = pageUrlInput.value.trim();
  if (!pageUrl) {
    renderLog(["Укажите URL плейлиста."]);
    return;
  }
  parsePlaylistBtn.disabled = true;
  renderLog(["Разбор плейлиста…"]);
  const messageType = pageUrl.includes("rutube.ru")
    ? "yurudo/parse-rutube-playlist"
    : "yurudo/parse-playlist";
  chrome.runtime.sendMessage({ type: messageType, pageUrl }, (response) => {
    parsePlaylistBtn.disabled = false;
    if (chrome.runtime.lastError) {
      renderLog([chrome.runtime.lastError.message]);
      return;
    }
    if (!response?.ok) {
      renderLog([`Ошибка: ${response?.error ?? "unknown"}`]);
      return;
    }
    renderLog([`Найдено ${response.count} видео. «Скачать» — пакетная загрузка.`]);
  });
});

downloadBtn.addEventListener("click", async () => {
  const pageUrl = pageUrlInput.value.trim();
  if (!pageUrl) {
    renderLog(["Укажите URL."]);
    return;
  }

  downloadBtn.disabled = true;
  cancelBtn.disabled = false;
  hideProgress();
  const lines = ["Запуск…"];
  renderLog(lines);

  const customFileName = customFilenameInput.value.trim();
  if (customFileName) {
    await saveSettings({ customFileName });
  }

  /** @type {import('../lib/download-coordinator.js').DownloadOptions} */
  const options = { customFileName: customFileName || undefined };

  const settings = await loadSettings();
  if (
    settings.rutubeStreamToDisk &&
    pageUrl.includes("rutube.ru/video/") &&
    typeof window.showSaveFilePicker === "function"
  ) {
    try {
      const id = pageUrl.match(/\/video\/([0-9a-f-]{36})/i)?.[1];
      if (!id) {
        throw new Error("RuTube video id not found.");
      }
      const meta = await import("../lib/rutube/video-info.js").then((m) =>
        m.getRutubeMetadata(id, pageUrl),
      );
      const suggested = customFileName
        ? buildFileName(customFileName, "mp4")
        : buildFileName(meta.title, "mp4");
      const handle = await window.showSaveFilePicker({
        suggestedName: suggested,
        types: [{ description: "MP4", accept: { "video/mp4": [".mp4"] } }],
      });
      options.writable = await handle.createWritable();
      lines.push("RuTube: запись в выбранный файл.");
      renderLog(lines);
      progressWrap.classList.remove("hidden");

      const result = await resolveAndDownload(
        pageUrl,
        (msg) => {
          lines.push(msg);
          renderLog(lines);
        },
        {
          ...options,
          onByteProgress: (done, total, label) => {
            updateProgress({
              bytesDone: done,
              bytesTotal: total,
              percent: total > 0 ? Math.round((done / total) * 100) : 0,
              stageLabel: label,
            });
          },
        },
      );
      finish(result, lines);
      return;
    } catch (err) {
      if (err instanceof Error && err.name === "AbortError") {
        finish({ ok: false, error: "Cancelled", logs: lines }, lines);
        return;
      }
      lines.push(`File picker: ${err instanceof Error ? err.message : err}`);
      renderLog(lines);
    }
  }

  let jobId = 0;
  const logListener = (message) => {
    if (message?.type === "yurudo/log" && message.jobId === jobId) {
      lines.push(message.message);
      renderLog(lines);
    }
    if (message?.type === "yurudo/progress" && message.jobId === jobId) {
      updateProgress(message);
    }
    if (message?.type === "yurudo/done" && message.jobId === jobId) {
      chrome.runtime.onMessage.removeListener(logListener);
      finish(message.result, lines);
    }
  };

  chrome.runtime.onMessage.addListener(logListener);
  chrome.runtime.sendMessage(
    { type: "yurudo/download-stream", pageUrl, customFileName: customFileName || undefined },
    (response) => {
      if (chrome.runtime.lastError) {
        chrome.runtime.onMessage.removeListener(logListener);
        renderLog([chrome.runtime.lastError.message]);
        downloadBtn.disabled = false;
        cancelBtn.disabled = true;
        return;
      }
      jobId = response?.jobId ?? 0;
      activeJobId = jobId;
      progressWrap.classList.remove("hidden");
    },
  );
});

function finish(result, lines) {
  activeJobId = null;
  hideProgress();
  if (result.ok) {
    lines.push(`Готово: ${result.files.join(", ")}`);
  } else if (result.error !== "Cancelled") {
    lines.push(`Ошибка: ${result.error}`);
  } else {
    lines.push("Отменено.");
  }
  renderLog(lines);
  downloadBtn.disabled = false;
  cancelBtn.disabled = true;
}

init().catch((err) => renderLog([err instanceof Error ? err.message : String(err)]));
