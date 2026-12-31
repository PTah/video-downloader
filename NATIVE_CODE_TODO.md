# Native YouTube Migration Plan (without yt-dlp/node wrappers)

## Goal

Move YouTube downloads to a fully native pipeline in the app, while keeping current behavior stable for users during migration.

## Migration Strategy

1. Keep current `yt-dlp` mode as temporary fallback flag (where build allows).
2. Build and harden native pipeline in parallel.
3. Switch default to native mode after readiness criteria are met.
4. Remove `yt-dlp/node` integration in one final cleanup step (when product policy allows).

---

## Phase 0 - Safety and Baseline

- [x] **Automated build smoke:** `scripts/smoke-test.ps1` — `dotnet build` Release + verifies `Yurudo.exe` exists (run in CI or before manual QA).
- [ ] Freeze current behavior with **full automated** regression suite (URL matrix); smoke script is minimal substitute.
- [x] Internal session / HTTP logging (`dl_app.log`, optional extended logging in Settings).
- [x] Users can open `%LocalAppData%\Yurudo` from **Settings → Open app data folder...** (find `settings.json`, archive).

## Phase 1 - Native Metadata + Progressive Streams

- [x] Native metadata extraction from YouTube (Innertube `player`, HTML API key path).
- [x] Title; duration where surfaced in metadata path.
- [x] Stream variants (progressive + adaptive URLs).
- [x] Multiple Innertube client profiles + rotation on failure.
- [x] **Geo-style bypass**: expand WEB/MWEB/ANDROID/IOS profiles with multiple `gl` region codes (settings + built-in default list).
- [x] Quality selection rules: 720 / 1080 / 1440 / best (see app UI).
- [x] User-facing errors in log/status for common failures (ongoing refinement).

## Phase 2 - Native DASH + Mux (ffmpeg allowed)

- [x] DASH A/V pairing by target quality when separate streams beat progressive.
- [x] Retries / chunked `googlevideo` handling in download layer (`HlsHttp`).
- [x] Temp artifacts under configured temp folder.
- [x] Mux via `ffmpeg` stream copy to single `.mp4`.
- [x] Progress stages: download / mux / done.

## Phase 3 - Cookies and Session Layer (Native)

- [x] Netscape `cookies.txt` as first-class input.
- [x] Cookie container applied to shared `HttpClient` for YouTube domains.
- [x] Optional browser-profile import without wrappers (Chrome/Edge Default profile, Windows; toggle in Settings, **off** by default).
- [x] When a video needs a signed-in account, Yurudo auto-exports Chrome then Edge cookies to `%LocalAppData%\Yurudo`; if that fails, it opens WebView2 sign-in and saves cookies automatically.
- [x] Cookie test flow in Settings (Netscape + HTTP probe + native Innertube probe).
- [x] Public videos download anonymously; cookies are used only when a video cannot be opened without a login.
- [x] Desktop `Yurudo.exe` does not require the Chrome extension. The optional extension can use the current browser YouTube session (`credentials: include`).

## Phase 4 - Heavy YouTube Cases

- [x] Partial: tunable **HTTP proxy** (UI + `HTTPS_PROXY`/`HTTP_PROXY` when enabled).
- [x] Partial: **geo bypass** via Innertube `gl` permutations (not a guarantee for every restriction).
- [x] Partial: age-gated / login-required — cookies/account retry only for these videos; **`YouTubePlaybackHints`** appends actionable tips for common `playabilityStatus` / Innertube messages.
- [x] Partial: bot/challenge-style — no solver; **do not send account cookies**; proxy + retries + stream **URL refresh** (one Innertube re-fetch) on transient transport failure (progressive + DASH).
- [x] User-visible errors for unavailable/removed/private where API exposes status.

## Phase 5 - Migration Flip and Cleanup

- [ ] Formal readiness gate (sample URL set, success-rate bar).
- [x] Native engine default: **`BuildFlags.NativeYouTubeOnly`** (this repo build).
- [ ] Keep `yt-dlp` fallback behind advanced toggle for one transition release (non–Native-only builds only).
- [ ] Remove `yt-dlp/node` code path after transition window.
- [ ] Update Help/About text after cleanup (if product re-enables dual engine).

---

## Architectural TODO ("migration skeleton")

- [x] **Coordinator contract:** `IVideoDownloadCoordinator` with `DownloadCoordinator` implementation (place for future alternate strategy).
- [ ] `IYouTubeDownloadStrategy` split native vs yt-dlp when both ship in one build.
- [ ] Single coordinator decision point for strategy selection (non–Native-only).
- [ ] Unified progress/event model across strategies.
- [ ] Normalized result contract (path, size, skipped, diagnostics).

---

## Native parity with yt-dlp / CLI downloaders (rolling backlog)

End-user docs: **README.md** (RU), **README_ENG.md** (EN), **About** (tech stack).

**Implemented in app (conceptual alignment, not the same codebase):**

| Feature | Status |
|--------|--------|
| Multiple Innertube clients | [x] |
| Geo-style region tries (`gl`) | [x] |
| `--socket-timeout`-like connect + request timeouts | [x] |
| Retries on Innertube/HTML transport | [x] |
| Fragment / range retries on `googlevideo` | [x] |
| `--proxy` + env `HTTP(S)_PROXY` | [x] |
| Parallel `googlevideo` range windows (within bounded chunk download) | [x] |
| Refresh stream URLs once after failure (re-Innertube + retry) | [x] |

**Not implemented / future (intended order):**

| Priority (later → last) | Feature | Notes |
|--------------------------|--------|--------|
| 3 | **Help / Guide (Помощь → Справка)** | **[Done]** In-app Help updated; **re-sync** after major Settings/UI changes. |
| 4 | **Переименование папки настроек в Yurudo + миграция settings.json** | **[Done]** `%LocalAppData%\Yurudo\`; при первом запуске перенос/копирование из `%LocalAppData%\jdoe.VideoDownloader\`. |
| *last* | **SOCKS proxy in UI** | **Explicitly last:** needs extra handler/tunnel; until then use VPN client **HTTP** proxy or system routing. .NET `WebProxy` path is HTTP(S) only. |
| — | Same TLS fingerprint as Chrome/Python | Not achievable with stock `HttpClient`; proxy/VPN remains the practical fix. |

**Product priority:** In-app SOCKS is **not** core functionality. The main value is reliable native download (metadata, quality selection, DASH/mux, cookies, HTTP(S) proxy, retries/timeouts). SOCKS is optional convenience for edge setups and belongs **after** parity items like parallel fragments and URL refresh.

---

## Definition of Done (Native-Only Target)

- [ ] YouTube single/list/playlist downloads work in native mode without `yt-dlp`/`node` for the project’s supported scenarios (manual QA / future automation).
- [ ] Quality selection and final `.mp4` output stable across chosen matrix.
- [ ] Cookies + proxy + geo behave predictably (documented limits).
- [ ] Actionable error messages for unsupported cases (partially addressed via hints + refresh).
- [ ] `yt-dlp` + `node` removable without functional loss **when** product removes fallback builds.
