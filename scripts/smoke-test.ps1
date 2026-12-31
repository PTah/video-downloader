#requires -Version 5.1
<#
.SYNOPSIS
    Fast CI/local smoke: build Release and verify Yurudo.exe exists.
#>
$ErrorActionPreference = 'Stop'
$RepoRoot = if ($PSScriptRoot) { (Resolve-Path (Join-Path $PSScriptRoot '..')).Path } else { (Get-Location).Path }
Set-Location -LiteralPath $RepoRoot

Write-Host "== smoke-test: $RepoRoot ==" -ForegroundColor Cyan
dotnet build (Join-Path $RepoRoot 'VideoDownloader.sln') -c Release -v minimal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$exe = Join-Path $RepoRoot 'VideoDownloader.App\bin\Release\net8.0-windows\Yurudo.exe'
if (-not (Test-Path -LiteralPath $exe)) {
    throw "Expected executable not found: $exe"
}

Write-Host "OK: $exe" -ForegroundColor Green
exit 0
