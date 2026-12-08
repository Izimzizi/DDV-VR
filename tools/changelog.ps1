# CHANGELOG.md helper for releases.
#   powershell -File tools/changelog.ps1 -Release
#       Moves everything under "## [Unreleased]" into a new "## [<version>] - <today>" section (version from
#       Plugin.Version, or -Version), leaves an empty Unreleased section and updates the compare links at the end.
#   powershell -File tools/changelog.ps1 -Notes [-OutFile <path>]
#       Prints (or writes) the release notes for that version: its CHANGELOG.md section plus install / bug report /
#       licence lines. tools/package.ps1 writes them to dist\DreamlightVR-v<version>-notes.md for `gh release create`.
param(
    [switch]$Release,
    [switch]$Notes,
    [string]$Version,
    [string]$OutFile
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$path = Join-Path $root 'CHANGELOG.md'
$repo = 'https://github.com/Izimzizi/DreamlightVR'

if ($Release -eq $Notes) { throw 'pass exactly one of -Release or -Notes' }
if (-not $Version) {
    $m = Select-String -Path (Join-Path $root 'DreamlightVR\DreamlightVR\Plugin.cs') -Pattern 'const string Version = "([^"]+)"' | Select-Object -First 1
    $Version = $m.Matches[0].Groups[1].Value
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "version '$Version' is not major.minor.patch" }

$lines = [System.Collections.Generic.List[string]](Get-Content -LiteralPath $path -Encoding UTF8)

# index of each "## [...]" heading
function Get-Heading([string]$name) {
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match "^## \[$([regex]::Escape($name))\]") { return $i }
    }
    return -1
}
function Get-SectionEnd([int]$start) {
    for ($i = $start + 1; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '^## \[' -or $lines[$i] -match '^\[[^\]]+\]: ') { return $i }
    }
    return $lines.Count
}

if ($Release) {
    $u = Get-Heading 'Unreleased'
    if ($u -lt 0) { throw 'CHANGELOG.md has no "## [Unreleased]" section' }
    if ((Get-Heading $Version) -ge 0) { throw "CHANGELOG.md already has a section for $Version" }
    $end = Get-SectionEnd $u
    $body = $lines.GetRange($u + 1, $end - $u - 1) | Where-Object { $_ -match '^\s*[-*] ' }
    if (-not $body) { throw 'the Unreleased section is empty: nothing to release' }

    # previous version, for the compare link
    $prev = $null
    for ($i = $end; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '^## \[(\d+\.\d+\.\d+)\]') { $prev = $Matches[1]; break }
    }

    $date = (Get-Date).ToString('yyyy-MM-dd')
    $lines.Insert($u + 1, '')
    $lines.Insert($u + 2, "## [$Version] - $date")

    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '^\[Unreleased\]: ') {
            $lines[$i] = "[Unreleased]: $repo/compare/v$Version...HEAD"
            $link = if ($prev) { "[$Version]: $repo/compare/v$prev...v$Version" } else { "[$Version]: $repo/releases/tag/v$Version" }
            $lines.Insert($i + 1, $link)
            break
        }
    }
    # UTF-8 without BOM, LF line endings, on Windows PowerShell 5.1 too
    [System.IO.File]::WriteAllText($path, (($lines -join "`n") + "`n"), (New-Object System.Text.UTF8Encoding $false))
    Write-Host "CHANGELOG.md: Unreleased is now [$Version] - $date"
    return
}

# -Notes
$s = Get-Heading $Version
if ($s -lt 0) { throw "CHANGELOG.md has no section for $Version (run tools/changelog.ps1 -Release first)" }
$section = $lines.GetRange($s + 1, (Get-SectionEnd $s) - $s - 1)
$text = (($section -join "`n").Trim()) -replace '\n### ', "`n## " -replace '^### ', '## '
$text += @"


## Install

Unzip everything into the game folder (the one with ``Disney Dreamlight Valley.exe``), start SteamVR (or another
OpenXR runtime), then start the game. See ``INSTALL.txt`` in the zip; ``CHANGELOG.md`` lists the changes in every
version.

## Bug reports

Please use the [bug report form]($repo/issues/new/choose) and attach ``BepInEx\LogOutput.log``.

## Licence

DreamlightVR is MIT-licensed (``LICENSE``); see ``LICENSES README.txt`` in the zip for the parts it ships. BepInEx and
UnityDoorstop are LGPL 2.1, the .NET runtime is MIT, the Khronos OpenXR loader is Apache 2.0 (``licenses`` folder).
"@
if ($OutFile) {
    [System.IO.File]::WriteAllText($OutFile, $text + "`n", (New-Object System.Text.UTF8Encoding $false))
    Write-Host "Release notes: $OutFile"
} else { $text }
