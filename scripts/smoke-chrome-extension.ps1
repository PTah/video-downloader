# Smoke checks for chrome-extension/ (no browser required).
param(
  [string]$Root = ""
)

$ErrorActionPreference = "Stop"
if (-not $Root) {
  $Root = Split-Path -Parent $PSScriptRoot
}

$ExtDir = Join-Path $Root "chrome-extension"
$ManifestPath = Join-Path $ExtDir "manifest.json"
$VersionPath = Join-Path $ExtDir "version.json"

if (-not (Test-Path $ManifestPath)) {
  throw "manifest.json not found: $ManifestPath"
}

$manifest = Get-Content $ManifestPath -Raw | ConvertFrom-Json
$versionJson = Get-Content $VersionPath -Raw | ConvertFrom-Json

if ($manifest.version -ne $versionJson.version) {
  throw "Version mismatch: manifest=$($manifest.version) version.json=$($versionJson.version)"
}

Write-Host "Version: $($manifest.version)"

$requiredFiles = @(
  "src/background.js",
  "src/lib/download-coordinator.js",
  "src/lib/googlevideo-fetch.js",
  "src/lib/youtube/sapisid-auth.js",
  "src/lib/youtube/client-profiles.js",
  "src/lib/dash-mux.js",
  "src/lib/rutube/playlist-client.js",
  "src/popup/popup.html",
  "src/options/options.html",
  "icons/icon128.png"
)

foreach ($rel in $requiredFiles) {
  $path = Join-Path $ExtDir $rel
  if (-not (Test-Path $path)) {
    throw "Missing required file: $rel"
  }
}

$jsFiles = Get-ChildItem -Path (Join-Path $ExtDir "src") -Filter "*.js" -Recurse
foreach ($file in $jsFiles) {
  node --check $file.FullName | Out-Null
}

Write-Host "Smoke OK: $($jsFiles.Count) JS files syntax-checked."
