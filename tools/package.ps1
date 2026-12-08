# Builds a ready-to-copy release zip: BepInEx 6 (IL2CPP) + the VR mod, for a fresh game folder.
# BepInEx, the .NET runtime and openxr_loader.dll are taken from a working game install (GameDir in
# Directory.Build.props, or -GameDir). Unity's own libraries are NOT included: BepInEx downloads them on the
# first start (Unity's licence doesn't allow redistributing them separately).
param(
    [string]$GameDir,
    [string]$Version
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

if (-not $GameDir) {
    $m = Select-String -Path (Join-Path $root 'Directory.Build.props') -Pattern '<GameDir[^>]*>([^<]+)</GameDir>' | Select-Object -First 1
    $GameDir = $m.Matches[0].Groups[1].Value
}
if (-not $Version) {
    $m = Select-String -Path (Join-Path $root 'DreamlightVR\DreamlightVR\Plugin.cs') -Pattern 'Version = "([^"]+)"' | Select-Object -First 1
    $Version = $m.Matches[0].Groups[1].Value
}
Write-Host "Game folder: $GameDir"
Write-Host "Version:     $Version"

# 1. build the mod
Push-Location (Join-Path $root 'DreamlightVR')
dotnet build -c Release -nologo -o build | Out-Null
if ($LASTEXITCODE -ne 0) { Pop-Location; throw 'build failed' }
Pop-Location

# 2. stage
$stage = Join-Path $root "dist\DreamlightVR-v$Version"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null

function Copy-From($rel, $dest = $rel) {
    $src = Join-Path $GameDir $rel
    if (-not (Test-Path $src)) { throw "missing in game folder: $rel" }
    $to = Join-Path $stage $dest
    New-Item -ItemType Directory -Force (Split-Path $to -Parent) | Out-Null
    Copy-Item $src $to -Recurse -Force
}

Copy-From 'winhttp.dll'
Copy-From 'doorstop_config.ini'
Copy-From '.doorstop_version'
Copy-From 'dotnet'
Copy-From 'BepInEx\core'
Copy-From 'BepInEx\config\BepInEx.cfg'
Copy-From 'BepInEx\plugins\DreamlightVR\openxr_loader.dll'   # Khronos OpenXR loader (Apache 2.0), from the official SDK release
New-Item -ItemType Directory -Force (Join-Path $stage 'BepInEx\patchers') | Out-Null
Copy-Item (Join-Path $root 'DreamlightVR\build\DreamlightVR.dll') (Join-Path $stage 'BepInEx\plugins\DreamlightVR\DreamlightVR.dll') -Force
# DLSS (DLAA option): the mod's native bridge and NVIDIA's runtime (NVIDIA RTX SDKs License, licenses/LICENSE-NVIDIA-DLSS.txt)
$dlss = Join-Path $root 'native\dlss\build'
if (-not (Test-Path (Join-Path $dlss 'ddv_dlss.dll'))) {
    if (-not (Test-Path (Join-Path $root 'native\dlss-sdk\include'))) { & (Join-Path $root 'tools\get-dlss-sdk.ps1') }
    & (Join-Path $root 'native\dlss\build.ps1')
}
Copy-Item (Join-Path $dlss 'ddv_dlss.dll') (Join-Path $stage 'BepInEx\plugins\DreamlightVR\ddv_dlss.dll') -Force
Copy-Item (Join-Path $dlss 'nvngx_dlss.dll') (Join-Path $stage 'BepInEx\plugins\DreamlightVR\nvngx_dlss.dll') -Force

Copy-Item (Join-Path $root 'LICENSE') $stage
Copy-Item (Join-Path $root 'LICENSES README.txt') $stage
Copy-Item (Join-Path $root 'licenses') (Join-Path $stage 'licenses') -Recurse
Copy-Item (Join-Path $root 'tools\INSTALL.txt') $stage
Copy-Item (Join-Path $root 'FRAME_LAYOUT.md') $stage
Copy-Item (Join-Path $root 'CHANGELOG.md') $stage

# never ship a personal mod config: dreamlightvr.cfg is created with the defaults on the first start
$cfg = Join-Path $stage 'BepInEx\config\dreamlightvr.cfg'
if (Test-Path $cfg) { Remove-Item $cfg }

# 3. zip
$zip = Join-Path $root "dist\DreamlightVR-v$Version.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
# Compress-Archive skips dot-files, so add .doorstop_version explicitly
Add-Type -AssemblyName System.IO.Compression.FileSystem
$z = [System.IO.Compression.ZipFile]::Open($zip, 'Update')
if (-not ($z.Entries | Where-Object { $_.FullName -eq '.doorstop_version' })) {
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, (Join-Path $stage '.doorstop_version'), '.doorstop_version') | Out-Null
}
$z.Dispose()

$size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Done: $zip ($size MB)"

# 4. release notes for `gh release create --notes-file`, from this version's CHANGELOG.md section
$notes = Join-Path $root "dist\DreamlightVR-v$Version-notes.md"
if (Test-Path $notes) { Remove-Item $notes }
if (Select-String -Path (Join-Path $root 'CHANGELOG.md') -Pattern "^## \[$([regex]::Escape($Version))\]" -Quiet) {
    & (Join-Path $PSScriptRoot 'changelog.ps1') -Notes -Version $Version -OutFile $notes
} else {
    Write-Warning "CHANGELOG.md has no section for $Version yet, so no release notes were written. Fine for a test build; for a release run tools/changelog.ps1 -Release first."
}
