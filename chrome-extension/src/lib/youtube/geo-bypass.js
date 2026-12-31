export const DEFAULT_COUNTRIES_CSV =
  "US,GB,DE,FR,JP,KR,CA,AU,NL,PL,IN,BR,IT,ES,MX,SE,NO,TR,ID";

/**
 * @param {Record<string, unknown>[]} baseProfiles
 * @param {boolean} geoBypassEnabled
 * @param {string | undefined} countriesCsv
 */
export function buildEffectiveClientProfiles(
  baseProfiles,
  geoBypassEnabled,
  countriesCsv,
) {
  if (!geoBypassEnabled) {
    return baseProfiles.map((p) => ({ ...p }));
  }

  let countries = parseCountryCodes(countriesCsv);
  if (countries.length === 0) {
    countries = parseCountryCodes(DEFAULT_COUNTRIES_CSV);
  }

  /** @type {Record<string, unknown>[]} */
  const result = [];
  for (const profile of baseProfiles) {
    if (!shouldExpandWithGl(profile)) {
      result.push({ ...profile });
      continue;
    }
    for (const gl of countries) {
      const clone = { ...profile, gl };
      if (!("hl" in clone)) {
        clone.hl = "en";
      }
      result.push(clone);
    }
  }
  return result;
}

/** @param {string | undefined} csv */
function parseCountryCodes(csv) {
  if (!csv?.trim()) {
    return [];
  }
  const set = new Set();
  for (const part of csv.split(",")) {
    const code = part.trim().toUpperCase();
    if (code.length === 2 && /^[A-Z]{2}$/.test(code)) {
      set.add(code);
    }
  }
  return [...set].sort();
}

/** @param {Record<string, unknown>} profile */
function shouldExpandWithGl(profile) {
  const name = profile.clientName;
  if (typeof name !== "string") {
    return false;
  }
  return ["WEB", "MWEB", "WEB_EMBEDDED_PLAYER", "ANDROID", "IOS"].includes(
    name,
  );
}
