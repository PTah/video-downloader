/** @typedef {'pending'|'running'|'done'|'error'|'cancelled'} JobStatus */

import { resolveAndDownload } from "./download-coordinator.js";

/**
 * @typedef {Object} JobRecord
 * @property {number} id
 * @property {JobStatus} status
 * @property {string} pageUrl
 * @property {string} label
 * @property {number} progress
 * @property {number} total
 * @property {number} [bytesDone]
 * @property {number} [bytesTotal]
 * @property {number} [percent]
 * @property {string} [stageLabel]
 * @property {string[]} logs
 * @property {string[]} [files]
 * @property {string} [error]
 * @property {number} startedAt
 * @property {number} [finishedAt]
 */

/** @type {Map<number, { record: JobRecord, abort: AbortController }>} */
const jobs = new Map();
let nextId = 1;
let offscreenActive = false;

const JOBS_STORAGE_KEY = "yurudoActiveJob";

/** @returns {number} */
export function createJob(pageUrl, label = "Download") {
  const id = nextId++;
  const record = /** @type {JobRecord} */ ({
    id,
    status: "pending",
    pageUrl,
    label,
    progress: 0,
    total: 0,
    logs: [],
    startedAt: Date.now(),
  });
  const abort = new AbortController();
  jobs.set(id, { record, abort });
  persistJobSnapshot(record);
  ensureOffscreen().catch(() => {});
  return id;
}

/** @param {number} id */
export function getJob(id) {
  return jobs.get(id)?.record ?? null;
}

/** @param {number} id */
export function getJobSignal(id) {
  return jobs.get(id)?.abort.signal ?? null;
}

/** @param {number} id */
export function cancelJob(id) {
  const job = jobs.get(id);
  if (!job) {
    return false;
  }
  job.abort.abort();
  job.record.status = "cancelled";
  job.record.finishedAt = Date.now();
  pushLog(id, "Отменено пользователем.");
  finishJob(id, { ok: false, error: "Cancelled", files: [], logs: job.record.logs });
  return true;
}

/**
 * @param {number} id
 * @param {Partial<JobRecord>} patch
 */
export function updateJob(id, patch) {
  const job = jobs.get(id);
  if (!job) {
    return;
  }
  Object.assign(job.record, patch);
  if (patch.bytesDone !== undefined && patch.bytesTotal && patch.bytesTotal > 0) {
    job.record.percent = Math.min(
      100,
      Math.round((patch.bytesDone / patch.bytesTotal) * 100),
    );
  }
  persistJobSnapshot(job.record);
  updateBadge();
  chrome.runtime
    .sendMessage({ type: "yurudo/progress", jobId: id, ...job.record })
    .catch(() => {});
}

/** @param {number} id @param {string} msg */
export function pushLog(id, msg) {
  const job = jobs.get(id);
  if (!job) {
    return;
  }
  job.record.logs.push(msg);
  if (job.record.logs.length > 500) {
    job.record.logs.shift();
  }
  persistJobSnapshot(job.record);
  chrome.runtime
    .sendMessage({ type: "yurudo/log", jobId: id, message: msg })
    .catch(() => {});
}

/**
 * @param {number} id
 * @param {{ ok: boolean, files?: string[], error?: string, logs?: string[] }} result
 */
export function finishJob(id, result) {
  const job = jobs.get(id);
  if (!job) {
    return;
  }

  job.record.status = result.ok
    ? "done"
    : job.record.status === "cancelled"
      ? "cancelled"
      : "error";
  if (result.ok) {
    job.record.files = result.files ?? [];
  } else if (result.error && job.record.status !== "cancelled") {
    job.record.error = result.error;
  }
  job.record.finishedAt = Date.now();
  persistJobSnapshot(job.record);

  chrome.runtime
    .sendMessage({ type: "yurudo/done", jobId: id, result })
    .catch(() => {});

  if (result.ok) {
    notifyComplete(job.record);
  }

  updateBadge();
  scheduleOffscreenClose();
  setTimeout(() => {
    jobs.delete(id);
    clearJobSnapshot().catch(() => {});
  }, 300_000);
}

/** @param {JobRecord} record */
function notifyComplete(record) {
  if (!chrome.notifications) {
    return;
  }
  chrome.notifications.create(`yurudo-${record.id}-${Date.now()}`, {
    type: "basic",
    iconUrl: chrome.runtime.getURL("icons/icon128.png"),
    title: "Yurudo — готово",
    message: record.files?.join(", ") ?? record.label,
  });
}

function updateBadge() {
  const running = [...jobs.values()].filter((j) => j.record.status === "running");
  if (running.length === 0) {
    chrome.action.setBadgeText({ text: "" });
    return;
  }
  const job = running[0].record;
  if (job.percent !== undefined && job.percent > 0) {
    chrome.action.setBadgeText({ text: `${job.percent}%` });
  } else if (job.total > 0) {
    chrome.action.setBadgeText({ text: `${job.progress}/${job.total}` });
  } else {
    chrome.action.setBadgeText({ text: "…" });
  }
  chrome.action.setBadgeBackgroundColor({ color: "#1e4078" });
}

/** @param {JobRecord} record */
async function persistJobSnapshot(record) {
  await chrome.storage.session.set({ [JOBS_STORAGE_KEY]: record });
}

async function clearJobSnapshot() {
  const running = [...jobs.values()].some((j) =>
    ["pending", "running"].includes(j.record.status),
  );
  if (!running) {
    await chrome.storage.session.remove(JOBS_STORAGE_KEY);
  }
}

/** @returns {Promise<JobRecord | null>} */
export async function loadPersistedJob() {
  const data = await chrome.storage.session.get(JOBS_STORAGE_KEY);
  return data[JOBS_STORAGE_KEY] ?? null;
}

async function ensureOffscreen() {
  if (offscreenActive || !chrome.offscreen) {
    return;
  }
  const existing = await chrome.runtime.getContexts({
    contextTypes: ["OFFSCREEN_DOCUMENT"],
  });
  if (existing.length > 0) {
    offscreenActive = true;
    return;
  }
  await chrome.offscreen.createDocument({
    url: "src/offscreen/offscreen.html",
    reasons: ["WORKERS"],
    justification: "Long HLS downloads and service worker keepalive",
  });
  offscreenActive = true;
}

function scheduleOffscreenClose() {
  setTimeout(async () => {
    const busy = [...jobs.values()].some((j) =>
      ["pending", "running"].includes(j.record.status),
    );
    if (busy || !chrome.offscreen) {
      return;
    }
    try {
      await chrome.offscreen.closeDocument();
      offscreenActive = false;
    } catch {
      // ignore
    }
  }, 5000);
}

/** Run download job in background. */
export async function runJob(id, jobOptions = {}) {
  const entry = jobs.get(id);
  if (!entry) {
    return;
  }

  entry.record.status = "running";
  updateJob(id, { status: "running" });

  const signal = entry.abort.signal;

  const result = await resolveAndDownload(
    entry.record.pageUrl,
    (msg) => pushLog(id, msg),
    {
      signal,
      jobId: id,
      customFileName: jobOptions.customFileName,
      onProgress: (p, t) => updateJob(id, { progress: p, total: t }),
      onByteProgress: (done, total, label) =>
        updateJob(id, { bytesDone: done, bytesTotal: total, stageLabel: label }),
    },
  );

  if (signal.aborted) {
    return;
  }

  finishJob(id, result);
}

/** @param {string} pageUrl @param {string} [label] @param {{ customFileName?: string }} [jobOptions] @returns {number} job id */
export function startDownloadJob(pageUrl, label, jobOptions = {}) {
  const id = createJob(pageUrl, label);
  runJob(id, jobOptions).catch((err) => {
    finishJob(id, {
      ok: false,
      error: err instanceof Error ? err.message : String(err),
      files: [],
    });
  });
  return id;
}
