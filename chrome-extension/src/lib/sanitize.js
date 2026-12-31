/** @param {string} value */
export function sanitizeFileName(value) {
  const invalid = /[<>:"/\\|?*\u0000-\u001f]/g;
  const sanitized = String(value ?? "")
    .replace(invalid, "_")
    .trim();
  return sanitized || "video";
}

/** @param {string} title @param {string} [ext] */
export function buildFileName(title, ext = "mp4") {
  const base = sanitizeFileName(title);
  const lower = base.toLowerCase();
  if (lower.endsWith(`.${ext}`)) {
    return base;
  }
  return `${base}.${ext}`;
}
