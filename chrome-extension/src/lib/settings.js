/** @typedef {'best' | '1080' | '720' | '1440'} DownloadQuality */
/** @typedef {'separate' | 'mux'} DashMode */

/**
 * @typedef {Object} UserSettings
 * @property {DownloadQuality} quality
 * @property {boolean} geoBypassEnabled
 * @property {string} geoBypassCountries
 * @property {boolean} proxyEnabled
 * @property {string} proxyUrl
 * @property {string} netscapeCookies
 * @property {DashMode} dashMode
 * @property {boolean} rutubeStreamToDisk
 * @property {boolean} rutubeUseOffscreen
 * @property {string} downloadSubfolder
 * @property {boolean} skipArchived
 * @property {number} playlistDelayMs
 * @property {boolean} updateCheckEnabled
 * @property {string} updateManifestUrl
 * @property {boolean} forceRedownload
 * @property {number} playlistMaxItems
 * @property {string} customFileName
 * @property {boolean} googlevideoParallel
 */

/** @type {UserSettings} */
export const DEFAULT_SETTINGS = {
  quality: "best",
  geoBypassEnabled: true,
  geoBypassCountries:
    "US,GB,DE,FR,JP,KR,CA,AU,NL,PL,IN,BR,IT,ES,MX,SE,NO,TR,ID",
  proxyEnabled: false,
  proxyUrl: "",
  netscapeCookies: "",
  dashMode: "mux",
  rutubeStreamToDisk: true,
  rutubeUseOffscreen: true,
  downloadSubfolder: "Yurudo",
  skipArchived: true,
  playlistDelayMs: 800,
  updateCheckEnabled: true,
  updateManifestUrl:
    "https://raw.githubusercontent.com/PTah/video-downloader/main/chrome-extension/version.json",
  forceRedownload: false,
  playlistMaxItems: 0,
  customFileName: "",
  googlevideoParallel: true,
};

/** @type {UserSettings | null} */
let settingsCache = null;

/** @param {unknown} url */
function migrateUpdateManifestUrl(url) {
  if (typeof url !== "string" || !url.trim()) {
    return DEFAULT_SETTINGS.updateManifestUrl;
  }
  if (url.includes("/video-downloader/chrome-extension/chrome-extension/version.json")) {
    return DEFAULT_SETTINGS.updateManifestUrl;
  }
  return url;
}

/** @returns {Promise<UserSettings>} */
export async function loadSettings() {
  const stored = await chrome.storage.sync.get(DEFAULT_SETTINGS);
  const updateManifestUrl = migrateUpdateManifestUrl(stored.updateManifestUrl);
  if (stored.updateManifestUrl && stored.updateManifestUrl !== updateManifestUrl) {
    await chrome.storage.sync.set({ updateManifestUrl });
  }
  settingsCache = {
    quality: stored.quality ?? DEFAULT_SETTINGS.quality,
    geoBypassEnabled:
      stored.geoBypassEnabled ?? DEFAULT_SETTINGS.geoBypassEnabled,
    geoBypassCountries:
      stored.geoBypassCountries ?? DEFAULT_SETTINGS.geoBypassCountries,
    proxyEnabled: stored.proxyEnabled ?? DEFAULT_SETTINGS.proxyEnabled,
    proxyUrl: stored.proxyUrl ?? DEFAULT_SETTINGS.proxyUrl,
    netscapeCookies: stored.netscapeCookies ?? DEFAULT_SETTINGS.netscapeCookies,
    dashMode: stored.dashMode ?? DEFAULT_SETTINGS.dashMode,
    rutubeStreamToDisk:
      stored.rutubeStreamToDisk ?? DEFAULT_SETTINGS.rutubeStreamToDisk,
    rutubeUseOffscreen:
      stored.rutubeUseOffscreen ?? DEFAULT_SETTINGS.rutubeUseOffscreen,
    downloadSubfolder:
      stored.downloadSubfolder ?? DEFAULT_SETTINGS.downloadSubfolder,
    skipArchived: stored.skipArchived ?? DEFAULT_SETTINGS.skipArchived,
    playlistDelayMs: stored.playlistDelayMs ?? DEFAULT_SETTINGS.playlistDelayMs,
    updateCheckEnabled:
      stored.updateCheckEnabled ?? DEFAULT_SETTINGS.updateCheckEnabled,
    updateManifestUrl,
    forceRedownload: stored.forceRedownload ?? DEFAULT_SETTINGS.forceRedownload,
    playlistMaxItems:
      stored.playlistMaxItems ?? DEFAULT_SETTINGS.playlistMaxItems,
    customFileName: stored.customFileName ?? DEFAULT_SETTINGS.customFileName,
    googlevideoParallel:
      stored.googlevideoParallel ?? DEFAULT_SETTINGS.googlevideoParallel,
  };
  return settingsCache;
}

/** @returns {Promise<UserSettings>} */
export async function loadSettingsCached() {
  if (settingsCache) {
    return settingsCache;
  }
  return loadSettings();
}

/** @param {Partial<UserSettings>} patch */
export async function saveSettings(patch) {
  await chrome.storage.sync.set(patch);
  settingsCache = null;
}
