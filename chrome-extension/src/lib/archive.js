const ARCHIVE_KEY = "yurudoArchive";

/** @returns {Promise<Set<string>>} */
export async function loadArchiveIds() {
  const data = await chrome.storage.local.get(ARCHIVE_KEY);
  const list = data[ARCHIVE_KEY];
  if (!Array.isArray(list)) {
    return new Set();
  }
  return new Set(list.filter((x) => typeof x === "string"));
}

/** @param {string} videoId @param {string} fileName */
export async function markArchived(videoId, fileName) {
  const ids = await loadArchiveIds();
  ids.add(videoId);
  await chrome.storage.local.set({ [ARCHIVE_KEY]: [...ids] });
  const history = await loadHistory();
  history.unshift({
    videoId,
    fileName,
    at: new Date().toISOString(),
  });
  await chrome.storage.local.set({
    yurudoHistory: history.slice(0, 200),
  });
}

/** @param {string} videoId */
export async function isArchived(videoId) {
  const ids = await loadArchiveIds();
  return ids.has(videoId);
}

/** @returns {Promise<{ videoId: string, fileName: string, at: string }[]>} */
export async function loadHistory() {
  const data = await chrome.storage.local.get("yurudoHistory");
  const list = data.yurudoHistory;
  return Array.isArray(list) ? list : [];
}

/** Clear archive (settings action). */
export async function clearArchive() {
  await chrome.storage.local.remove([ARCHIVE_KEY, "yurudoHistory"]);
}
