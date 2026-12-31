import { buildFileName, sanitizeFileName } from "./sanitize.js";

/**
 * @param {string} title
 * @param {import('./settings.js').UserSettings} settings
 * @param {string} [ext]
 * @param {string} [overrideName]
 */
export function resolveOutputFileName(title, settings, ext = "mp4", overrideName) {
  const custom = (overrideName ?? settings.customFileName ?? "").trim();
  if (custom) {
    const base = sanitizeFileName(custom);
    const lower = base.toLowerCase();
    if (lower.endsWith(`.${ext}`)) {
      return base;
    }
    return `${base}.${ext}`;
  }
  return buildFileName(title, ext);
}
