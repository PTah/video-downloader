import { isArchived, markArchived } from "./archive.js";
import { muxDashToMp4Blob } from "./dash-mux.js";
import {
  trackDownloadProgress,
  waitForDownloadComplete,
} from "./download-tracker.js";
import { resolveOutputFileName } from "./filename.js";
import {
  downloadHlsAsBlob,
  downloadHlsToWritable,
} from "./hls-download.js";
import {
  downloadHlsViaIdb,
  downloadHlsViaOffscreen,
} from "./hls-idb.js";
import { loadSettings } from "./settings.js";
import { getRutubePlaylistVideoUrls, looksLikeRutubePlaylistUrl } from "./rutube/playlist-client.js";
import { getRutubeMetadata } from "./rutube/video-info.js";
import { narrowYouTubeMetadata } from "./youtube/metadata-narrower.js";
import { getYouTubeMetadata } from "./youtube/player-client.js";
import {
  extractPlaylistId,
  getPlaylistWatchUrls,
  looksLikePlaylistUrl,
} from "./youtube/playlist-client.js";
import {
  extractRutubeVideoId,
  extractYouTubeVideoId,
  looksLikeRutubeUrl,
  looksLikeYouTubeUrl,
} from "./youtube/url.js";

/**
 * @typedef {{ ok: true, files: string[], logs: string[] } | { ok: false, error: string, logs: string[] }} DownloadOutcome
 * @typedef {{
 *   writable?: FileSystemWritableFileStream,
 *   signal?: AbortSignal,
 *   jobId?: number,
 *   onProgress?: (current: number, total: number) => void,
 *   onByteProgress?: (done: number, total: number, label?: string) => void,
 *   customFileName?: string,
 * }} DownloadOptions
 */

/**
 * @param {string} pageUrl
 * @param {(msg: string) => void} [onLog]
 * @param {DownloadOptions} [options]
 */
export async function resolveAndDownload(pageUrl, onLog, options = {}) {
  /** @type {string[]} */
  const logs = [];
  const log = (msg) => {
    logs.push(msg);
    onLog?.(msg);
  };

  try {
    const settings = await loadSettings();
    const url = pageUrl.trim();
    checkAborted(options.signal);

    if (looksLikeYouTubeUrl(url) && looksLikePlaylistUrl(url)) {
      const files = await downloadYouTubePlaylist(url, settings, log, options);
      return { ok: true, files, logs };
    }

    if (looksLikeRutubeUrl(url) && looksLikeRutubePlaylistUrl(url)) {
      const files = await downloadRutubePlaylist(url, settings, log, options);
      return { ok: true, files, logs };
    }

    const files = await downloadSingleUrl(url, settings, log, options);
    return { ok: true, files, logs };
  } catch (err) {
    if (options.signal?.aborted) {
      return { ok: false, error: "Cancelled", logs };
    }
    const message = err instanceof Error ? err.message : String(err);
    log(`Error: ${message}`);
    return { ok: false, error: message, logs };
  }
}

/**
 * @param {string} url
 * @param {import('./settings.js').UserSettings} settings
 * @param {(msg: string) => void} log
 * @param {DownloadOptions} options
 */
async function downloadSingleUrl(url, settings, log, options) {
  if (looksLikeYouTubeUrl(url)) {
    const videoId = extractYouTubeVideoId(url);
    if (!videoId) {
      throw new Error("Could not parse YouTube video id from URL.");
    }

    if (settings.skipArchived && !settings.forceRedownload && (await isArchived(videoId))) {
      log(`Skip archive: ${videoId}`);
      return [];
    }

    log(`YouTube video id: ${videoId}`);
    const metadata = await getYouTubeMetadata(
      videoId,
      url,
      settings.geoBypassEnabled,
      settings.geoBypassCountries,
      log,
    );
    checkAborted(options.signal);
    const narrowed = narrowYouTubeMetadata(settings.quality, metadata);
    const files = await downloadYouTube(narrowed, settings, log, options);
    if (files.length > 0) {
      await markArchived(videoId, files[0]);
    }
    return files;
  }

  if (looksLikeRutubeUrl(url)) {
    const videoId = extractRutubeVideoId(url);
    if (!videoId) {
      throw new Error("Could not parse RuTube video id from URL.");
    }

    if (settings.skipArchived && !settings.forceRedownload && (await isArchived(videoId))) {
      log(`Skip archive: ${videoId}`);
      return [];
    }

    log(`RuTube video id: ${videoId}`);
    const metadata = await getRutubeMetadata(videoId, url, log);
    checkAborted(options.signal);
    const files = await downloadRutube(metadata, settings, log, options);
    if (files.length > 0) {
      await markArchived(videoId, files[0]);
    }
    return files;
  }

  throw new Error(`Unsupported host: ${new URL(url).host}`);
}

async function downloadYouTubePlaylist(playlistUrl, settings, log, options) {
  const playlistId = extractPlaylistId(playlistUrl);
  log(`YouTube playlist: ${playlistId}`);

  const watchUrls = await getPlaylistWatchUrls(
    playlistUrl,
    (count) => {
      log(`Playlist parsed: ${count} video(s)`);
      options.onProgress?.(0, count);
    },
    log,
  );

  return downloadBatchUrls(watchUrls, settings, log, options, "YouTube playlist");
}

async function downloadRutubePlaylist(playlistUrl, settings, log, options) {
  log(`RuTube playlist: ${playlistUrl}`);

  const watchUrls = await getRutubePlaylistVideoUrls(
    playlistUrl,
    (count) => {
      log(`RuTube playlist parsed: ${count} video(s)`);
      options.onProgress?.(0, count);
    },
    log,
  );

  return downloadBatchUrls(watchUrls, settings, log, options, "RuTube playlist");
}

/**
 * @param {string[]} watchUrls
 * @param {import('./settings.js').UserSettings} settings
 * @param {(msg: string) => void} log
 * @param {DownloadOptions} options
 * @param {string} label
 */
async function downloadBatchUrls(watchUrls, settings, log, options, label) {
  let batch = watchUrls;
  if (settings.playlistMaxItems > 0 && batch.length > settings.playlistMaxItems) {
    batch = batch.slice(0, settings.playlistMaxItems);
    log(`${label}: limited to first ${settings.playlistMaxItems} video(s).`);
  }

  log(`Batch download: ${batch.length} video(s)`);
  options.onProgress?.(0, batch.length);

  /** @type {string[]} */
  const allFiles = [];
  let okCount = 0;
  let skipCount = 0;
  let failCount = 0;

  for (let i = 0; i < batch.length; i++) {
    checkAborted(options.signal);
    log(`--- [${i + 1}/${batch.length}] ${batch[i]} ---`);
    options.onProgress?.(i, batch.length);
    options.onByteProgress?.(0, 0, `Плейлист ${i + 1}/${batch.length}`);

    try {
      const files = await downloadSingleUrl(batch[i], settings, log, options);
      if (files.length === 0) {
        skipCount++;
      } else {
        okCount++;
        allFiles.push(...files);
      }
    } catch (err) {
      failCount++;
      log(`Failed: ${err instanceof Error ? err.message : err}`);
    }

    options.onProgress?.(i + 1, batch.length);

    if (i + 1 < batch.length) {
      await sleep(settings.playlistDelayMs);
    }
  }

  log(`${label} done: ok=${okCount}, skip=${skipCount}, fail=${failCount}`);
  return allFiles;
}

async function downloadYouTube(metadata, settings, log, options) {
  const variants = metadata.variants;
  if (variants.length === 0) {
    throw new Error("No stream variants to download.");
  }

  if (variants.length === 1 && variants[0].role === "progressive") {
    const fileName = outputPath(metadata.title, settings, options);
    log(`Progressive download → ${fileName}`);
    await chromeDownloadUrl(
      variants[0].url,
      fileName,
      metadata.pageUrl,
      options.signal,
      options.onByteProgress,
      "YouTube progressive",
    );
    return [fileName];
  }

  if (
    variants.length === 2 &&
    variants.some((v) => v.role === "dash_video") &&
    variants.some((v) => v.role === "dash_audio")
  ) {
    const video = variants.find((v) => v.role === "dash_video");
    const audio = variants.find((v) => v.role === "dash_audio");
    if (!video || !audio) {
      throw new Error("Invalid DASH variant set.");
    }

    const fileName = outputPath(metadata.title, settings, options);

    if (settings.dashMode === "mux") {
      log("DASH: JS remux → один .mp4");
      try {
        const blob = await muxDashToMp4Blob(
          video.url,
          audio.url,
          metadata.pageUrl,
          log,
          options.signal,
          (done, total) => options.onByteProgress?.(done, total, "DASH remux"),
          settings.googlevideoParallel,
        );
        checkAborted(options.signal);
        await chromeDownloadBlob(
          blob,
          fileName,
          options.signal,
          options.onByteProgress,
          "Сохранение MP4",
        );
        return [fileName];
      } catch (err) {
        log(
          `DASH mux fallback: ${err instanceof Error ? err.message : err}`,
        );
      }
    }

    const base = fileName.replace(/\.mp4$/i, "");
    const videoName = `${base}.video.mp4`;
    const audioName = `${base}.audio.m4a`;
    log("DASH: два файла (video + audio)");
    await chromeDownloadUrl(
      video.url,
      videoName,
      metadata.pageUrl,
      options.signal,
      options.onByteProgress,
      "DASH video",
    );
    await chromeDownloadUrl(
      audio.url,
      audioName,
      metadata.pageUrl,
      options.signal,
      options.onByteProgress,
      "DASH audio",
    );
    return [videoName, audioName];
  }

  throw new Error("Unsupported YouTube variant combination.");
}

async function downloadRutube(metadata, settings, log, options) {
  const hls = metadata.variants.find((v) => v.role === "hls");
  if (!hls) {
    throw new Error("No HLS manifest for RuTube.");
  }

  const fileName = outputPath(metadata.title, settings, options);
  const jobKey = `rutube-${options.jobId ?? Date.now()}`;
  const hlsProgress = (done, total) =>
    options.onByteProgress?.(done, total, "RuTube HLS");

  if (settings.rutubeStreamToDisk && options.writable) {
    log(`RuTube HLS → потоковая запись (${fileName})`);
    await downloadHlsToWritable(
      options.writable,
      hls.url,
      metadata.pageUrl,
      log,
      options.signal,
      hlsProgress,
    );
    return [fileName];
  }

  if (settings.rutubeUseOffscreen) {
    log(`RuTube HLS → offscreen + IDB (${fileName})`);
    try {
      await downloadHlsViaOffscreen(
        jobKey,
        hls.url,
        metadata.pageUrl,
        fileName,
      );
      return [fileName];
    } catch (err) {
      log(
        `Offscreen fallback: ${err instanceof Error ? err.message : err}`,
      );
    }
  }

  log(`RuTube HLS → IDB в service worker (${fileName})`);
  try {
    const blob = await downloadHlsViaIdb(
      jobKey,
      hls.url,
      metadata.pageUrl,
      log,
      options.signal,
      hlsProgress,
    );
    await chromeDownloadBlob(
      blob,
      fileName,
      options.signal,
      options.onByteProgress,
      "Сохранение MP4",
    );
    return [fileName];
  } catch {
    log("IDB fallback → сборка в памяти");
    const blob = await downloadHlsAsBlob(
      hls.url,
      metadata.pageUrl,
      log,
      options.signal,
      hlsProgress,
    );
    await chromeDownloadBlob(
      blob,
      fileName,
      options.signal,
      options.onByteProgress,
      "Сохранение MP4",
    );
    return [fileName];
  }
}

/** @param {string} title @param {import('./settings.js').UserSettings} settings @param {DownloadOptions} options */
function outputPath(title, settings, options) {
  const fileName = resolveOutputFileName(
    title,
    settings,
    "mp4",
    options.customFileName,
  );
  return downloadPath(settings, fileName);
}

/** @param {import('./settings.js').UserSettings} settings @param {string} fileName */
function downloadPath(settings, fileName) {
  const folder = settings.downloadSubfolder?.trim().replace(/\\/g, "/");
  if (!folder) {
    return fileName;
  }
  return `${folder}/${fileName}`;
}

/** @param {AbortSignal | undefined} signal */
function checkAborted(signal) {
  if (signal?.aborted) {
    throw new DOMException("Aborted", "AbortError");
  }
}

function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

function chromeDownloadUrl(url, filename, referer, signal, onByteProgress, label) {
  return new Promise((resolve, reject) => {
    chrome.downloads.download(
      {
        url,
        filename,
        saveAs: false,
        headers: [{ name: "Referer", value: referer }],
      },
      async (downloadId) => {
        const err = chrome.runtime.lastError;
        if (err || downloadId === undefined) {
          reject(new Error(err?.message ?? "chrome.downloads failed"));
          return;
        }
        const stopTrack = trackDownloadProgress(downloadId, signal, (done, total) =>
          onByteProgress?.(done, total, label),
        );
        try {
          await waitForDownloadComplete(downloadId, signal);
          stopTrack();
          resolve(downloadId);
        } catch (e) {
          stopTrack();
          reject(e);
        }
      },
    );
  });
}

function chromeDownloadBlob(blob, filename, signal, onByteProgress, label) {
  const objectUrl = URL.createObjectURL(blob);
  onByteProgress?.(blob.size, blob.size, label);
  return new Promise((resolve, reject) => {
    chrome.downloads.download({ url: objectUrl, filename, saveAs: false }, async (downloadId) => {
      const err = chrome.runtime.lastError;
      if (err || downloadId === undefined) {
        URL.revokeObjectURL(objectUrl);
        reject(new Error(err?.message ?? "chrome.downloads failed"));
        return;
      }
      const stopTrack = trackDownloadProgress(downloadId, signal, (done, total) =>
        onByteProgress?.(done, total, label),
      );
      try {
        await waitForDownloadComplete(downloadId, signal);
        stopTrack();
        setTimeout(() => URL.revokeObjectURL(objectUrl), 120_000);
        resolve(downloadId);
      } catch (e) {
        stopTrack();
        URL.revokeObjectURL(objectUrl);
        reject(e);
      }
    });
  });
}
