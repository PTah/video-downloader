#requires -Version 5.1
<#
.SYNOPSIS
    Build Yurudo from branch native-code and start the exe.

.PARAMETER SkipGit
    Skip git fetch/checkout/pull.

.EXAMPLE
    .\build.ps1
.EXAMPLE
    .\build.ps1 -SkipGit
#>
param(
    [switch] $SkipGit
)

$ErrorActionPreference = 'Stop'

# UTF-8 console output (dotnet/SDK messages may still follow system locale)
try {
    $utf8NoBom = New-Object System.Text.UTF8Encoding $false
    [Console]::OutputEncoding = $utf8NoBom
    if ($PSVersionTable.PSVersion.Major -ge 6) {
        [Console]::InputEncoding = $utf8NoBom
    }
    $OutputEncoding = $utf8NoBom
}
catch {
}

$Root = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
Set-Location -LiteralPath $Root

$Branch = 'native-code'
$Sln = Join-Path $Root 'VideoDownloader.sln'
$Exe = Join-Path $Root 'VideoDownloader.App\bin\Release\net8.0-windows\Yurudo.exe'

function Write-Step([string] $Message) {
    Write-Host "[build.ps1] $Message" -ForegroundColor Cyan
}

function Get-ProjectVersionFromCsproj([string] $CsprojPath) {
    if (-not (Test-Path -LiteralPath $CsprojPath)) {
        return $null
    }
    $prevEa = $ErrorActionPreference
    $ErrorActionPreference = 'SilentlyContinue'
    try {
        $msbOut = & dotnet msbuild $CsprojPath -getProperty:Version -nologo 2>$null
        if ($LASTEXITCODE -eq 0 -and $msbOut) {
            $line = ($msbOut | Select-Object -First 1)
            if ($line) { return $line.ToString().Trim() }
        }
    }
    finally {
        $ErrorActionPreference = $prevEa
    }
    try {
        [xml]$doc = Get-Content -LiteralPath $CsprojPath
        foreach ($pg in $doc.Project.PropertyGroup) {
            if ($pg.Version) {
                return $pg.Version.Trim()
            }
        }
    }
    catch {
    }
    return $null
}

function Write-BuildIdentitySummary {
    param(
        [string] $RepoRoot,
        [string] $ExePath
    )
    $csproj = Join-Path $RepoRoot 'VideoDownloader.App\VideoDownloader.App.csproj'
    $projVer = Get-ProjectVersionFromCsproj $csproj

    Write-Host ""
    Write-Step "Application identity (what you should see in Help > About after this build)"
    Write-Host "  Version from VideoDownloader.App.csproj: $(if ($projVer) { $projVer } else { '(could not read)' })"

    try {
        $exeResolved = (Resolve-Path -LiteralPath $ExePath).Path
        $vi = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exeResolved)
        Write-Host "  Exe FileVersion:                        $($vi.FileVersion)"
        Write-Host "  Exe ProductVersion:                     $($vi.ProductVersion)"
    }
    catch {
        Write-Host "  Exe version info:                       (could not read $ExePath)" -ForegroundColor DarkYellow
    }

    $gitTree = Invoke-Git @('rev-parse', '--is-inside-work-tree')
    if ($gitTree -eq 0) {
        $prevEa = $ErrorActionPreference
        $ErrorActionPreference = 'SilentlyContinue'
        try {
            Push-Location -LiteralPath $RepoRoot
            $short = & git rev-parse --short HEAD 2>$null
            $full = & git rev-parse HEAD 2>$null
            if ($LASTEXITCODE -eq 0 -and $full) {
                Write-Host "  Git HEAD (short):                       $short"
                Write-Host "  Git HEAD (full):                        $full"
            }
            else {
                Write-Host "  Git:                                    (rev-parse failed)" -ForegroundColor DarkYellow
            }
        }
        finally {
            Pop-Location
            $ErrorActionPreference = $prevEa
        }
    }
    else {
        Write-Host "  Git:                                    (not a repository)" -ForegroundColor DarkYellow
    }
    Write-Host ""
}

# Git prints "From https://..." on stderr even on success. With $ErrorActionPreference = 'Stop',
# PowerShell treats native stderr as NativeCommandError and aborts. Run git under SilentlyContinue.
function Invoke-Git {
    param(
        [Parameter(Mandatory)]
        [string[]] $Arguments
    )
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'SilentlyContinue'
    $code = 0
    try {
        $null = & git @Arguments 2>&1
        $code = [int]$LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prev
    }
    return $code
}

if (-not $SkipGit) {
    $gitExit = Invoke-Git @('rev-parse', '--is-inside-work-tree')
    if ($gitExit -ne 0) {
        Write-Step "Not a git repository -- skipping git."
    }
    else {
        Write-Step "Branch: $Branch"
        $fetchExit = Invoke-Git @('fetch', 'origin', $Branch)
        if ($fetchExit -ne 0) {
            Write-Host "[build.ps1] Warning: git fetch failed (network?). Continuing with local tree." -ForegroundColor DarkYellow
        }
        $coExit = Invoke-Git @('checkout', $Branch)
        if ($coExit -ne 0) {
            $coExit = Invoke-Git @('checkout', '-b', $Branch, "origin/$Branch")
            if ($coExit -ne 0) {
                Write-Host "[build.ps1] ERROR: cannot checkout $Branch. Run: git fetch origin && git branch -a" -ForegroundColor Red
                exit 1
            }
        }
        $pullExit = Invoke-Git @('pull', 'origin', $Branch)
        if ($pullExit -ne 0) {
            Write-Host "[build.ps1] Warning: git pull failed (offline or no upstream)." -ForegroundColor DarkYellow
        }
    }
}
else {
    Write-Step "Skipping git (-SkipGit)."
}

if (-not (Test-Path -LiteralPath $Sln)) {
    Write-Error "Solution not found: $Sln"
}

Write-Step "Building Release..."
dotnet build $Sln -c Release
if ($LASTEXITCODE -ne 0) {
    Write-Host "[build.ps1] dotnet build failed (exit $LASTEXITCODE)." -ForegroundColor Red
    exit $LASTEXITCODE
}

if (-not (Test-Path -LiteralPath $Exe)) {
    Write-Error "Exe not found: $Exe"
}

Write-BuildIdentitySummary -RepoRoot $Root -ExePath $Exe

Write-Step "Starting: $Exe"
Start-Process -FilePath $Exe
exit 0
