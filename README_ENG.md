# Yurudo — YouTube / RuTube Video Downloader (C# / WPF)

**Russian README:** [README.md](./README.md)

Desktop downloader for YouTube and RuTube with a native Windows UI.

## Download ready-made files

Releases: [https://github.com/PTah/video-downloader/releases](https://github.com/PTah/video-downloader/releases)

- Windows app: `Yurudo-*-win-x64-portable.zip` from release `v0.7.12` — unpack and run `Yurudo.exe`
- Chrome extension: `yurudo-chrome-v0.4.5.zip` — see [chrome-extension/README.md](./chrome-extension/README.md)
- yt-dlp in PowerShell (Russian, beginner): [docs/YT-DLP.md](./docs/YT-DLP.md)

## Goals

- Standalone WPF app (no Python/Node required for the native path).
- Behaviour aligned with the earlier PowerShell prototype:
  - URL input, output folder, optional custom file name.
  - Quality selection (`best`, `1080`, `720`, `1440`).
  - Skip when the target `.mp4` already exists (yt-dlp-like), optional force redownload.
  - Clear result summary (path, size, timestamp).

## Migration plan (from PowerShell to native C#)

The legacy script relied on external tools (`yt-dlp`, `ffmpeg`, `node`). This repo replaces most of that with native .NET pieces:

1. **Extractor** — site metadata and stream URLs (YouTube Innertube, RuTube API/HLS).
2. **Manifest** — HLS/DASH parsing (`.m3u8` / adaptive URLs).
3. **Download engines** — progressive, DASH split streams, fMP4 HLS with retries.
4. **Muxer** — single `.mp4` via external `ffmpeg` stream copy where needed.
5. **ArchiveStore** — local index of downloaded video IDs.
6. **UI + Settings** — WPF, persisted settings, optional Russian UI.

## Current status (high level)

- [.NET 8](https://dotnet.microsoft.com/) + WPF solution.
- **RuTube:** JSON → `m3u8`, fMP4 HLS download path.
- **YouTube:** watch-page `ytInitialPlayerResponse` first, then Innertube `player` (**VISIONOS** plus fallbacks), geo-style `gl` bypass (Settings).
- **YouTube DASH:** separate video+audio when better than progressive; **ffmpeg** mux to one `.mp4`.
- **Cookies:** Netscape file, WebView2 sign-in window, optional **Chrome/Edge profile import** (Windows, Settings toggle).
- **Resilience:** HTTP timeouts/retries, `googlevideo` range retries, optional HTTP proxy + env `HTTPS_PROXY`/`HTTP_PROXY`.
- **This build:** native YouTube only (`BuildFlags.NativeYouTubeOnly`); yt-dlp integration is disabled here.
- **YouTube playlists:** native Innertube enumeration (**Playlist URL** tab) — see below.

Details and backlog: **[NATIVE_CODE_TODO.md](./NATIVE_CODE_TODO.md)**.

## YouTube playlists (**Playlist URL** tab)

**YouTube only.** The URL must be a playlist: e.g. `list=…` in a `youtube.com/…` link or a `…/playlist?list=…` page (the app uses its own detection heuristics).

### Auto-opening the playlist tab

- Paste a playlist URL into **Single URL** **or** put it in the **List of URLs**.
- As soon as those fields contain a recognized playlist URL, the app will:
  1. **Show** the **Playlist URL** tab (it starts hidden);
  2. **Switch** the tab control to it;
  3. Copy the same URL into that tab’s field;
  4. **Automatically resolve** the playlist (Innertube `browse` + continuations). Large playlists may take a while; a log line warns you. On first detection the window **may grow slightly** in height for readability.
- **Resolve playlist** repeats resolution manually if you need to refresh the list.

### When the playlist tab **closes**

- Remove the playlist URL **from Single URL** **and** from the **list** (no playlist URL left anywhere) — the **Playlist URL** tab is **hidden**, the parsed list is **cleared**, and focus returns to the **previous** tab (*Single* or *List*) you used before the playlist flow.
- Clearing the URL field **on the Playlist URL tab** (empty text) does the same: playlist input is gone, the tab **collapses**, previous mode is restored.
- **Clear** on the playlist tab: clears input and **closes** the playlist tab the same way.

### Download

After resolution you get normal `https://www.youtube.com/watch?v=…` links. Starting download in playlist mode processes **all** of them **in one batch** (same quality, output folder, etc.).

### Note

Re-resolving the **same** playlist URL may yield a **different** item count — YouTube responses are not always stable (the app logs a reminder).

## Skip / duplicate output

The app resolves the final path once (`OutputPathResolver`). Default (**recommended**): skip download if the resolved `.mp4` **already exists**, even when the video ID is not yet in the archive. Turn off in Settings if you prefer archive-only skip. **Force redownload** bypasses skips.

## Where settings are stored

Not next to the `.exe`. Default path:

`%LocalAppData%\Yurudo\settings.json`

On first run the app copies data from the previous settings folder when it exists. Use **Settings → Open app data folder…** to open it in Explorer. Downloads default to `%USERPROFILE%\Videos\Yurudo`.

## Build

```powershell
dotnet build .\VideoDownloader.sln
```

**ffmpeg:** for DASH mux and some paths, install **ffmpeg** on `PATH` or place `.\tools\ffmpeg.exe` next to the app.

### YouTube cookies (optional)

Point **Settings → YouTube cookies file** to a **Netscape** cookie jar, use **Sign in (browser)…** (WebView2), or enable **browser profile merge** (Chrome/Edge Default, Windows). Requires **WebView2 Runtime** for the built-in browser.

### Native YouTube HTTP (Settings)

Comparable ideas to common **yt-dlp** switches (different TLS stack):

- Connect/request timeouts, HTTP retries, per-chunk retries on `googlevideo`.
- **HTTP(S) proxy** field; optional **`HTTPS_PROXY` / `HTTP_PROXY`** when the field is empty (checkbox).

#### Geo bypass

Usually **leave defaults**: when enabled, the app expands Innertube `player` tries with multiple **`gl`** region codes (WEB, MWEB, ANDROID, IOS, etc.). Optional comma-separated **ISO 3166-1 alpha-2** list; empty = built-in list. Not a full substitute for VPN — hard blocks may still need proxy or cookies. See logs for `Geo-bypass` / `gl=`.

### yt-dlp mode

**Disabled in this repository build.** For a separate CLI workflow see **[docs/YT-DLP.md](./docs/YT-DLP.md)**.

Released binaries and scripts may refer to **Yurudo.exe**. Root docs: **README.md** (Russian), this file (English).
