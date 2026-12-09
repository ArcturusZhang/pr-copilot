#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Builds and installs pr-copilot locally for development/testing.

.DESCRIPTION
    Publishes a Release build, then renames the running PrCopilot binary to
    a backup name (which gets cleaned up on next startup) and copies
    the new build in place. Just restart your Copilot CLI session afterward.

#>
param(
)
$ErrorActionPreference = "Stop"

$RepoRoot = $PSScriptRoot
if ($IsWindows) {
    $InstallDir = Join-Path $env:USERPROFILE ".copilot" "mcp-servers" "pr-copilot"
} else {
    $InstallDir = Join-Path $env:HOME ".copilot" "mcp-servers" "pr-copilot"
}
$StagingDir = Join-Path ([System.IO.Path]::GetTempPath()) "pr-copilot-staging"

# Detect platform RID
if ($IsWindows) {
    $rid = "win-x64"
    $exeName = "PrCopilot.exe"
    $uiExeName = "PrCopilot.UI.exe"
    $ext = ".exe"
} elseif ($IsMacOS) {
    $arch = uname -m
    $rid = if ($arch -eq "arm64") { "osx-arm64" } else { "osx-x64" }
    $exeName = "PrCopilot"
    $uiExeName = "PrCopilot.UI"
    $ext = ""
} else {
    Write-Error "Unsupported platform. pr-copilot currently supports Windows and macOS."
    exit 1
}

$ExePath = Join-Path $InstallDir $exeName
$UiDir = Join-Path $InstallDir "ui"
$UiExePath = Join-Path $UiDir $uiExeName

# Compute dev version from latest git tag
git -C $RepoRoot fetch --tags --quiet 2>$null
$latestTag = git -C $RepoRoot tag --list 'v*' --sort=-v:refname | Select-Object -First 1
if ($latestTag) {
    $ver = $latestTag -replace '^v', ''
    $parts = $ver -split '\.'
    $nextPatch = [int]$parts[2] + 1
    $prefix = "$($parts[0]).$($parts[1]).$nextPatch"
} else {
    $prefix = "0.1.0"
}
$seconds = [int]([datetime]::Now - [datetime]::Today).TotalSeconds
$devVersion = "$prefix-dev.$([datetime]::Now.ToString('yyyyMMdd')).$seconds"
Write-Host "📋 Version: $devVersion" -ForegroundColor DarkGray

Write-Host "🔨 Building Release..." -ForegroundColor Cyan
Remove-Item $StagingDir -Recurse -Force -ErrorAction SilentlyContinue
$csprojPath = Join-Path $RepoRoot "PrCopilot" "src" "PrCopilot" "PrCopilot.csproj"
$uiCsprojPath = Join-Path $RepoRoot "PrCopilot" "src" "PrCopilot.UI" "PrCopilot.UI.csproj"
dotnet publish $csprojPath `
    -c Release -r $rid --self-contained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:Version=$devVersion `
    -o $StagingDir --nologo -v quiet

if ($LASTEXITCODE -ne 0) {
    Write-Error "PrCopilot build failed."
    exit 1
}

$uiStagingDir = Join-Path $StagingDir "ui"
dotnet publish $uiCsprojPath `
    -c Release -r $rid --self-contained `
    -p:Version=$devVersion `
    -o $uiStagingDir --nologo -v quiet

if ($LASTEXITCODE -ne 0) {
    Write-Error "PrCopilot.UI build failed."
    exit 1
}

Write-Host "📂 Installing to $InstallDir..." -ForegroundColor Cyan
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null

# Remove legacy root-level PrCopilot.UI binary if present so UiProcessLauncher picks up ui/PrCopilot.UI
$legacyUiExe = Join-Path $InstallDir $uiExeName
if (Test-Path $legacyUiExe) {
    try {
        Remove-Item $legacyUiExe -Force
    } catch {
        $n = 0
        do {
            $bak = Join-Path $InstallDir "PrCopilot.UI.old.$n$ext"
            $n++
        } while (Test-Path $bak)
        Rename-Item $legacyUiExe $bak -Force
    }
}

# Rename running PrCopilot.UI binary inside ui/ before copying new build
if (Test-Path $UiExePath) {
    $n = 0
    do {
        $bakUi = Join-Path $UiDir "PrCopilot.UI.old.$n$ext"
        $n++
    } while (Test-Path $bakUi)
    try {
        Rename-Item $UiExePath $bakUi -Force
        Write-Host "  Renamed ui\$uiExeName → ui\$(Split-Path $bakUi -Leaf)" -ForegroundColor DarkGray
    } catch {
        Write-Warning "Could not rename existing ui\$uiExeName. Close PrCopilot.UI and retry."
        exit 1
    }
}

# Rename every existing staged file (exe, pdb, etc.) with next available .old.N suffix before
# copying. Windows allows renaming a file a running process still has open (e.g. a loaded pdb)
# even though overwriting it in place is refused, so this works without closing other instances.
Get-ChildItem -Path $StagingDir -File | ForEach-Object {
    $existingTarget = Join-Path $InstallDir $_.Name
    if (Test-Path $existingTarget) {
        $n = 0
        do {
            $bakTarget = if ($n -eq 0) {
                Join-Path $InstallDir "$($_.BaseName).old$($_.Extension)"
            } else {
                Join-Path $InstallDir "$($_.BaseName).old.$n$($_.Extension)"
            }
            $n++
        } while (Test-Path $bakTarget)
        try {
            Rename-Item $existingTarget $bakTarget -Force
            Write-Host "  Renamed $($_.Name) → $(Split-Path $bakTarget -Leaf)" -ForegroundColor DarkGray
        } catch {
            Write-Warning "Could not rename existing $($_.Name). Close any running instances and retry."
            exit 1
        }
    }
}

Copy-Item -Path (Join-Path $StagingDir "*") -Destination $InstallDir -Force -Recurse
Remove-Item $StagingDir -Recurse -Force -ErrorAction SilentlyContinue

# Write version sidecar for viewer update detection
Set-Content -Path (Join-Path $InstallDir "version.txt") -Value $devVersion -NoNewline

# Make binaries executable on Unix
if (-not $IsWindows) {
    chmod +x $ExePath
    if (Test-Path $UiExePath) {
        chmod +x $UiExePath
    }
}

Write-Host ""
Write-Host "⚙️  Running setup..." -ForegroundColor Cyan
& $ExePath --setup

Write-Host ""
Write-Host "✅ Installed! Restart your Copilot CLI session to pick up the new build." -ForegroundColor Green
