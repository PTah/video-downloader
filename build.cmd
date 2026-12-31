@echo off
setlocal EnableExtensions
cd /d "%~dp0"

set "SLN=%~dp0VideoDownloader.sln"
set "EXE=%~dp0VideoDownloader.App\bin\Release\net8.0-windows\Yurudo.exe"
set "BRANCH=native-code"

REM Skip git: run "set BUILD_CMD_SKIP_GIT=1" before this script in the same cmd session,
REM or:  set BUILD_CMD_SKIP_GIT=1&& build.cmd
if defined BUILD_CMD_SKIP_GIT goto :build

git rev-parse --is-inside-work-tree >nul 2>&1
if errorlevel 1 (
  echo [build.cmd] Not a git repo — building without branch checkout.
  goto :build
)

echo [build.cmd] Target branch: %BRANCH%
git fetch origin %BRANCH% 2>nul
git checkout %BRANCH% 2>nul
if errorlevel 1 (
  git checkout -b %BRANCH% origin/%BRANCH% 2>nul
  if errorlevel 1 (
    echo [build.cmd] ERROR: cannot checkout %BRANCH%. Check remotes and origin/%BRANCH%.
    exit /b 1
  )
)
git pull origin %BRANCH% 2>nul
if errorlevel 1 echo [build.cmd] WARNING: git pull failed ^(offline or no upstream^).

:build
echo [build.cmd] Building Release...
dotnet build "%SLN%" -c Release
if errorlevel 1 (
  echo [build.cmd] ERROR: dotnet build failed with code %ERRORLEVEL%.
  exit /b 1
)

if not exist "%EXE%" (
  echo [build.cmd] ERROR: exe not found: "%EXE%"
  exit /b 1
)

echo [build.cmd] Starting: "%EXE%"
start "" "%EXE%"
exit /b 0
