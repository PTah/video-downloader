# Yurudo — YouTube / RuTube Video Downloader (C# / WPF)

**Russian README:** [README.md](./README.md)

Desktop downloader for YouTube and RuTube. Everyday use does not require a command line, Python, or a manual tool install.

## Use Yurudo (no command line)

Releases: [https://github.com/PTah/video-downloader/releases](https://github.com/PTah/video-downloader/releases)

- Windows app: `Yurudo-*-win-x64-portable.zip` from release `v0.7.14` — unpack and run `Yurudo.exe`
- Chrome extension: `yurudo-chrome-v0.4.5.zip` — see [chrome-extension/README.md](./chrome-extension/README.md)

On first start Yurudo **checks and, if needed, downloads** `yt-dlp`, `ffmpeg`, and `Node.js`, then periodically updates `yt-dlp`. You do not need PowerShell. If YouTube starts blocking downloads, start Yurudo again or retry the download so it can fetch a newer `yt-dlp`.

Public videos are downloaded **without a YouTube login**. Saved cookies are used only when a specific video cannot be opened anonymously. Everyday downloads do not require signing in.

## yt-dlp in PowerShell (without the Yurudo window)

Use this only if you want **yt-dlp by itself** in PowerShell. If you already use Yurudo, skip this section.

Full beginner guide (Russian): **[docs/YT-DLP.md](./docs/YT-DLP.md)**.

Short version:

1. Open **Windows PowerShell**.
2. Install the tools:

```powershell
winget install --id yt-dlp.yt-dlp -e --accept-package-agreements --accept-source-agreements
winget install --id Gyan.FFmpeg -e --accept-package-agreements --accept-source-agreements
winget install --id OpenJS.NodeJS.LTS -e --accept-package-agreements --accept-source-agreements
```

3. Close PowerShell and open it again.
4. Download a video:

```powershell
cd $HOME\Videos
yt-dlp --js-runtimes node --merge-output-format mp4 "https://www.youtube.com/watch?v=XXXXXXXXXXX"
```

5. If downloads start failing, update yt-dlp:

```powershell
winget upgrade --id yt-dlp.yt-dlp -e
```

YouTube needs **yt-dlp**, **ffmpeg**, and **Node.js 22 or newer**.

## Goals

- A windowed app that prepares its own tools.
- Behaviour aligned with the earlier PowerShell prototype:
  - URL input, output folder, optional custom file name.
  - Quality selection (`best`, `1080`, `720`, `1440`).
  - Skip when the target `.mp4` already exists (yt-dlp-like), optional force redownload.
  - Clear result summary (path, size, timestamp).

## Current status (high level)

- [.NET 8](https://dotnet.microsoft.com/) + WPF solution.
- **YouTube:** downloads go through **yt-dlp**. The app installs and updates `yt-dlp`, `ffmpeg`, and `Node.js`. If yt-dlp fails, the built-in engine is tried as a fallback.
- **RuTube:** JSON → `m3u8`, fMP4 HLS download path.
- **Mux:** `ffmpeg` combines video and audio into one `.mp4`.
- **Cookies:** Netscape file, WebView2 sign-in window, optional **Chrome/Edge profile import**. Downloads start without an account; cookies are used only for videos that require a login.
- **YouTube playlists:** Innertube enumeration (**Playlist URL** tab) — see below.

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

On first run the app copies data from the previous settings folder when it exists. Use **Settings → Open app data folder…** to open it in Explorer. Downloads default to `%USERPROFILE%\Videos\Yurudo`. If the app folder is not writable, tools are stored in `%LocalAppData%\Yurudo\tools`.

## Build

```powershell
dotnet build .\VideoDownloader.sln
```

`.\build-release.ps1` packs `Yurudo.exe` and `tools\` (`yt-dlp.exe`, `ffmpeg.exe`, `node.exe`). If those files are missing, the app downloads them on start.

### YouTube cookies (optional)

Point **Settings → YouTube cookies file** to a **Netscape** cookie jar, use **Sign in (browser)…** (WebView2), or enable **browser profile merge** (Chrome/Edge Default, Windows). This is not required for ordinary videos: Yurudo tries an anonymous download first. Requires **WebView2 Runtime** for the built-in browser.

Released binaries may refer to **Yurudo.exe**. Root docs: **README.md** (Russian), this file (English).
