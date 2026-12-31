# Package chrome-extension/ as zip for GitHub Releases.
param(
  [string]$Version = "",
  [string]$OutDir = "dist"
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$ExtDir = Join-Path $Root "chrome-extension"

if (-not (Test-Path $ExtDir)) {
  throw "chrome-extension folder not found: $ExtDir"
}

if (-not $Version) {
  $manifest = Get-Content (Join-Path $ExtDir "manifest.json") -Raw | ConvertFrom-Json
  $Version = $manifest.version
}

$destRoot = Join-Path $Root $OutDir
New-Item -ItemType Directory -Force -Path $destRoot | Out-Null

$zipName = "yurudo-chrome-v$Version.zip"
$zipPath = Join-Path $destRoot $zipName

if (Test-Path $zipPath) {
  Remove-Item $zipPath -Force
}

$staging = Join-Path $env:TEMP "yurudo-chrome-pack-$Version"
if (Test-Path $staging) {
  Remove-Item $staging -Recurse -Force
}
New-Item -ItemType Directory -Path $staging | Out-Null

Copy-Item -Path (Join-Path $ExtDir "*") -Destination $staging -Recurse -Force

Compress-Archive -Path (Join-Path $staging "*") -DestinationPath $zipPath -Force
Remove-Item $staging -Recurse -Force

Write-Host "Created $zipPath"
Write-Host "Upload to GitHub Release tag: chrome-extension-v$Version"
