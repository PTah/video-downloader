import { loadSettingsCached, saveSettings } from "./settings.js";

/** Apply chrome.proxy from stored settings (no-op when disabled). */
export async function applyProxyFromSettings() {
  const settings = await loadSettingsCached();
  if (!settings.proxyEnabled || !settings.proxyUrl?.trim()) {
    await chrome.proxy.settings.clear({ scope: "regular" });
    return;
  }

  let parsed;
  try {
    parsed = new URL(settings.proxyUrl.trim());
  } catch {
    throw new Error("Invalid proxy URL in settings.");
  }

  const scheme = parsed.protocol.replace(":", "").toLowerCase();
  if (!["http", "https", "socks4", "socks5"].includes(scheme)) {
    throw new Error(`Unsupported proxy scheme: ${scheme}`);
  }

  await chrome.proxy.settings.set({
    value: {
      mode: "fixed_servers",
      rules: {
        singleProxy: {
          scheme: scheme === "https" ? "https" : scheme,
          host: parsed.hostname,
          port: Number.parseInt(parsed.port || "8080", 10),
        },
        bypassList: ["localhost", "127.0.0.1"],
      },
    },
    scope: "regular",
  });
}

/** @param {Partial<import('./settings.js').UserSettings>} patch */
export async function saveSettingsAndApplyProxy(patch) {
  await saveSettings(patch);
  await applyProxyFromSettings();
}
