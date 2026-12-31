<#
.SYNOPSIS
    Собирает self-contained WPF-приложение и (опционально) portable yt-dlp / ffmpeg / node в tools\.

.DESCRIPTION
    1) dotnet publish VideoDownloader.App (win-x64, self-contained, папка — не single-file).
    2) Копирует вывод в artifacts\VideoDownloader-<версия>-win-x64-portable\
    3) Скачивает в tools\ yt-dlp.exe, ffmpeg.exe, node.exe (можно отключить -SkipTools).
    4) Упаковывает .zip рядом.

    Версия читается из VideoDownloader.App.csproj (<Version>).

.PARAMETER OutDir
    Корень артефактов (по умолчанию artifacts в корне репозитория).

.PARAMETER SkipTools
    Не скачивать внешние exe (только приложение).

.PARAMETER NodeVersion
    Версия Node для win-x64 zip с nodejs.org (например 22.24.0). yt-dlp для YouTube требует Node 22+.

.EXAMPLE
    .\build-release.ps1

.EXAMPLE
    .\build-release.ps1 -SkipTools
#>
param(
    [string] $OutDir = "",
    [ValidateSet("Release", "Debug")]
    [string] $Configuration = "Release",
    [string] $Runtime = "win-x64",
    [switch] $SkipTools,
    [string] $NodeVersion = "22.24.0",
    [string] $YtdlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe",
    [string] $FfmpegZipUrl = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$Root = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
if (-not $OutDir) {
    $OutDir = Join-Path $Root "artifacts"
}

$Csproj = Join-Path $Root "VideoDownloader.App\VideoDownloader.App.csproj"
if (-not (Test-Path -LiteralPath $Csproj)) {
    throw "Не найден проект: $Csproj (запускайте скрипт из корня репозитория)."
}

$csprojXml = Get-Content -LiteralPath $Csproj -Raw
if ($csprojXml -notmatch '<Version>([^<]+)</Version>') {
    throw "В csproj не найден <Version>."
}
$AppVersion = $Matches[1].Trim()

$PublishStaging = Join-Path $OutDir "_publish_staging"
$BundleName = "Yurudo-$AppVersion-$Runtime-portable"
$BundleDir = Join-Path $OutDir $BundleName
$ZipPath = Join-Path $OutDir "$BundleName.zip"

Write-Host "== Yurudo release $AppVersion ($Runtime) ==" -ForegroundColor Cyan
Write-Host "OutDir: $OutDir"

if (Test-Path -LiteralPath $PublishStaging) {
    Remove-Item -LiteralPath $PublishStaging -Recurse -Force
}
if (Test-Path -LiteralPath $BundleDir) {
    Remove-Item -LiteralPath $BundleDir -Recurse -Force
}
New-Item -ItemType Directory -Path $PublishStaging -Force | Out-Null
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

Write-Host "[1/4] dotnet publish..." -ForegroundColor Yellow
dotnet publish $Csproj `
    -c $Configuration `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=false `
    -o $PublishStaging
if ($LASTEXITCODE -ne 0) { throw "dotnet publish завершился с кодом $LASTEXITCODE." }

Write-Host "[2/4] Сборка portable-папки..." -ForegroundColor Yellow
New-Item -ItemType Directory -Path $BundleDir -Force | Out-Null
Copy-Item -Path (Join-Path $PublishStaging "*") -Destination $BundleDir -Recurse -Force

$ToolsDir = Join-Path $BundleDir "tools"
New-Item -ItemType Directory -Path $ToolsDir -Force | Out-Null

if (-not $SkipTools) {
    Write-Host "[3/4] Скачивание tools (yt-dlp, ffmpeg, node)..." -ForegroundColor Yellow
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

    $tmp = Join-Path $OutDir "_tmp_downloads"
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force }
    New-Item -ItemType Directory -Path $tmp -Force | Out-Null

    # yt-dlp
    $ytdlpDest = Join-Path $ToolsDir "yt-dlp.exe"
    Write-Host "  -> yt-dlp" -ForegroundColor DarkGray
    Invoke-WebRequest -Uri $YtdlpUrl -OutFile $ytdlpDest -UseBasicParsing

    # ffmpeg (из zip BtbN, только ffmpeg.exe)
    $ffZip = Join-Path $tmp "ffmpeg.zip"
    Write-Host "  -> ffmpeg (zip)" -ForegroundColor DarkGray
    Invoke-WebRequest -Uri $FfmpegZipUrl -OutFile $ffZip -UseBasicParsing
    $ffExtract = Join-Path $tmp "ffmpeg_extracted"
    Expand-Archive -LiteralPath $ffZip -DestinationPath $ffExtract -Force
    $ffExe = Get-ChildItem -Path $ffExtract -Filter "ffmpeg.exe" -Recurse -File | Select-Object -First 1
    if (-not $ffExe) { throw "В архиве ffmpeg не найден ffmpeg.exe." }
    Copy-Item -LiteralPath $ffExe.FullName -Destination (Join-Path $ToolsDir "ffmpeg.exe") -Force

    # node (portable zip — только node.exe в корне распакованной папки)
    $nodeZipName = "node-v$NodeVersion-win-x64.zip"
    $nodeUrl = "https://nodejs.org/dist/v$NodeVersion/$nodeZipName"
    $nodeZip = Join-Path $tmp $nodeZipName
    Write-Host "  -> node $NodeVersion" -ForegroundColor DarkGray
    Invoke-WebRequest -Uri $nodeUrl -OutFile $nodeZip -UseBasicParsing
    $nodeExtract = Join-Path $tmp "node_extracted"
    Expand-Archive -LiteralPath $nodeZip -DestinationPath $nodeExtract -Force
    $nodeFolder = Get-ChildItem -Path $nodeExtract -Directory | Select-Object -First 1
    if (-not $nodeFolder) { throw "Не удалось распаковать архив Node." }
    $nodeExe = Join-Path $nodeFolder.FullName "node.exe"
    if (-not (Test-Path -LiteralPath $nodeExe)) { throw "В архиве Node не найден node.exe." }
    Copy-Item -LiteralPath $nodeExe -Destination (Join-Path $ToolsDir "node.exe") -Force

    Remove-Item -LiteralPath $tmp -Recurse -Force
}
else {
    Write-Host "[3/4] Пропуск tools (-SkipTools)." -ForegroundColor DarkYellow
}

# Короткая памятка для пользователя
$readmePortable = @"
Yurudo portable bundle
Version: $AppVersion
Runtime: $Runtime (self-contained .NET)

Запуск: Yurudo.exe из этой папки.
Расширение Chrome для этой программы не нужно.
Внешние утилиты лежат в подпапке tools\ (yt-dlp.exe, ffmpeg.exe, node.exe). При запуске Yurudo сама проверяет и при необходимости докачивает или обновляет их. PowerShell не нужен.
Открытые ролики качаются без входа в YouTube. Если ролик без аккаунта не открывается, Юрудо сама берёт cookies из Chrome/Edge или открывает окно входа.

Лицензии сторонних бинарников: см. официальные сайты yt-dlp, FFmpeg, Node.js.
"@
Set-Content -LiteralPath (Join-Path $BundleDir "README-PORTABLE.txt") -Value $readmePortable -Encoding UTF8

Write-Host "[4/4] ZIP: $ZipPath" -ForegroundColor Yellow
if (Test-Path -LiteralPath $ZipPath) { Remove-Item -LiteralPath $ZipPath -Force }
$parent = Split-Path -Parent $BundleDir
$nameOnly = Split-Path -Leaf $BundleDir
Push-Location $parent
try {
    Compress-Archive -Path $nameOnly -DestinationPath $ZipPath -CompressionLevel Optimal -Force
}
finally {
    Pop-Location
}

Write-Host "Готово: $ZipPath" -ForegroundColor Green
Write-Host "Папка: $BundleDir" -ForegroundColor Green
