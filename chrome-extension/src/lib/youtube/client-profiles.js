/**
 * Innertube client profiles aligned with yt-dlp 2026.12.x.
 * VISIONOS currently returns direct googlevideo URLs; WEB/TV often answer
 * "The page needs to be reloaded"; ANDROID/IOS may be SABR-only (no url field).
 * @returns {Array<Record<string, unknown> & { clientId?: number }>}
 */
export function buildBaseClientProfiles() {
  return [
    {
      clientName: "VISIONOS",
      clientVersion: "1.02",
      clientId: 101,
      deviceMake: "Apple",
      deviceModel: "RealityDevice17,1",
      userAgent:
        "Mozilla/5.0 (Macintosh; Intel Mac OS X 15_7_3) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Safari/605.1.15",
      osName: "visionOS",
      osVersion: "26.5.23O471",
      omitCredentials: true,
    },
    {
      clientName: "TVHTML5",
      clientVersion: "5.20260707",
      clientId: 7,
      deviceMake: "Samsung",
      deviceModel: "UKS9800",
      userAgent:
        "Mozilla/5.0 (SMART-TV; Linux; Tizen 2.4.0) AppleWebKit/538.1 (KHTML, like Gecko) Version/2.4.0 TV Safari/538.1",
      osName: "Tizen",
      osVersion: "2.4.0",
    },
    {
      clientName: "WEB",
      clientVersion: "2.20260708.00.00",
      clientId: 1,
      hl: "en",
      gl: "US",
    },
    {
      clientName: "MWEB",
      clientVersion: "2.20260708.05.00",
      clientId: 2,
      hl: "en",
      userAgent:
        "Mozilla/5.0 (iPad; CPU OS 16_7_10 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/16.6 Mobile/15E148 Safari/604.1,gzip(gfe)",
    },
    {
      clientName: "ANDROID",
      clientVersion: "21.26.364",
      clientId: 3,
      androidSdkVersion: 30,
      userAgent:
        "com.google.android.youtube/21.26.364 (Linux; U; Android 11) gzip",
      osName: "Android",
      osVersion: "11",
      omitCredentials: true,
    },
    {
      clientName: "IOS",
      clientVersion: "21.26.4",
      clientId: 5,
      deviceMake: "Apple",
      deviceModel: "iPhone16,2",
      userAgent:
        "com.google.ios.youtube/21.26.4 (iPhone16,2; U; CPU iOS 18_3_2 like Mac OS X;)",
      osName: "iPhone",
      osVersion: "18.3.2.22D82",
      omitCredentials: true,
    },
    {
      clientName: "WEB_EMBEDDED_PLAYER",
      clientVersion: "2.20260708.00.00",
      clientId: 56,
    },
    {
      clientName: "TVHTML5_SIMPLY",
      clientVersion: "1.0",
      clientId: 75,
    },
  ];
}

/** Profiles that still tend to work for Innertube browse (playlists). */
export function buildPlaylistClientProfiles() {
  const all = buildBaseClientProfiles();
  const order = ["WEB", "ANDROID", "VISIONOS", "MWEB", "IOS"];
  return order
    .map((name) => all.find((p) => p.clientName === name))
    .filter(Boolean);
}

/** @param {Record<string, unknown>} client */
export function describeClient(client) {
  const name = typeof client.clientName === "string" ? client.clientName : "?";
  const ver =
    typeof client.clientVersion === "string" ? client.clientVersion : "";
  let label = ver ? `${name} ${ver}` : name;
  if (typeof client.gl === "string" && client.gl) {
    label += ` gl=${client.gl}`;
  }
  return label;
}

/** Numeric X-YouTube-Client-Name id for a profile. */
export function clientHeaderId(client) {
  if (typeof client.clientId === "number") {
    return client.clientId;
  }
  const name = typeof client.clientName === "string" ? client.clientName : "";
  switch (name) {
    case "WEB":
      return 1;
    case "MWEB":
      return 2;
    case "ANDROID":
      return 3;
    case "IOS":
      return 5;
    case "TVHTML5":
    case "TVHTML5_SIMPLY_EMBEDDED_PLAYER":
      return 7;
    case "WEB_EMBEDDED_PLAYER":
      return 56;
    case "TVHTML5_SIMPLY":
      return 75;
    case "VISIONOS":
      return 101;
    default:
      return null;
  }
}
