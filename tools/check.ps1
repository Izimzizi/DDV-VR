# Repository checks that need no game install. CI runs this on every push and pull request;
# run it locally before you push:  pwsh -File tools/check.ps1   (or: powershell -File tools/check.ps1)
#   -Base <ref>   also check what changed since <ref> (CI passes the PR's base branch):
#                 reference/ must stay untouched, the diff must have no whitespace errors / conflict markers, and a
#                 change under DDVVR/ must add a CHANGELOG.md entry.
#   -SkipChangelog  don't require the CHANGELOG.md entry (CI passes it for PRs with the no-changelog label).
param(
    [string]$Base,
    [switch]$SkipChangelog
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
$failed = 0
function Fail($msg) { Write-Host "FAIL  $msg" -ForegroundColor Red; $script:failed++ }
function Pass($msg) { Write-Host "ok    $msg" -ForegroundColor Green }

try {
    # 1. no binaries in git: game/Unity/BepInEx/OpenXR binaries may not be redistributed from this repo
    $bin = git ls-files | Where-Object { $_ -match '\.(dll|exe|pdb|zip|7z|so|dylib)$' }
    if ($bin) { Fail "binary files are tracked (not allowed, see CONTRIBUTING.md):`n      $($bin -join "`n      ")" }
    else { Pass 'no binaries tracked' }

    # 2. files the licence and tools/package.ps1 need
    $required = 'LICENSES README.txt', 'licenses/LICENSE-BepInEx.txt', 'licenses/LICENSE-UnityDoorstop.txt',
                'licenses/LICENSE-dotnet-runtime.txt', 'licenses/LICENSE-NVIDIA-DLSS.txt', 'tools/INSTALL.txt', 'FRAME_LAYOUT.md', 'CHANGELOG.md'
    $missing = $required | Where-Object { -not (Test-Path -LiteralPath $_) }
    if ($missing) { Fail "required files missing: $($missing -join ', ')" }
    else { Pass 'licence and package files present' }

    # 3. Plugin.Version is the only place the version is set; it must be major.minor.patch (BepInEx semver)
    $plugin = Get-Content -Raw 'DDVVR/DDVVR/Plugin.cs'
    $ver = [regex]::Match($plugin, 'const string Version = "([^"]+)"').Groups[1].Value
    if (-not $ver) { Fail 'Plugin.Version not found in Plugin.cs' }
    elseif ($ver -notmatch '^\d+\.\d+\.\d+$') { Fail "Plugin.Version '$ver' is not major.minor.patch" }
    elseif ($plugin -notmatch 'BepInPlugin\([^)]*\bVersion\)') { Fail 'BepInPlugin attribute must use Plugin.Version' }
    else { Pass "plugin version $ver" }

    # 3b. CHANGELOG.md has an Unreleased section, and its newest released version is Plugin.Version
    #     (tools/changelog.ps1 -Release adds that section when the version is bumped for a release)
    $log = Get-Content 'CHANGELOG.md' -Encoding UTF8
    $latest = $log | Where-Object { $_ -match '^## \[(\d+\.\d+\.\d+)\] - \d{4}-\d{2}-\d{2}$' } | Select-Object -First 1
    if (-not ($log -match '^## \[Unreleased\]$')) { Fail 'CHANGELOG.md has no "## [Unreleased]" section' }
    elseif (-not $latest) { Fail 'CHANGELOG.md has no "## [x.y.z] - yyyy-mm-dd" version section' }
    elseif ($latest -notmatch "^## \[$([regex]::Escape($ver))\]") {
        Fail "CHANGELOG.md's newest version is '$latest' but Plugin.Version is $ver (run tools/changelog.ps1 -Release when bumping the version)"
    }
    else { Pass "CHANGELOG.md has Unreleased and $ver" }

    # 4. PowerShell scripts parse (and pass PSScriptAnalyzer's error rules, when it is installed)
    foreach ($ps in Get-ChildItem tools -Filter *.ps1) {
        $errs = $null
        [System.Management.Automation.Language.Parser]::ParseFile($ps.FullName, [ref]$null, [ref]$errs) | Out-Null
        if ($errs) { Fail "$($ps.Name): $($errs[0].Message) (line $($errs[0].Extent.StartLineNumber))" }
    }
    if (Get-Module -ListAvailable PSScriptAnalyzer) {
        $issues = Invoke-ScriptAnalyzer -Path tools -Severity Error
        if ($issues) { $issues | ForEach-Object { Fail "$($_.ScriptName):$($_.Line) $($_.RuleName): $($_.Message)" } }
        else { Pass 'PowerShell scripts (PSScriptAnalyzer)' }
    } else { Pass 'PowerShell scripts parse (PSScriptAnalyzer not installed, skipped)' }

    # 5. changes since the base branch
    if ($Base) {
        $mergeBase = git merge-base $Base HEAD
        if ($LASTEXITCODE -ne 0) { throw "cannot find merge base with $Base" }
        $ref = git diff --name-only $mergeBase HEAD -- reference/
        if ($ref) { Fail "reference/ holds the untouched upstream sources and must not change:`n      $($ref -join "`n      ")" }
        else { Pass 'reference/ untouched' }

        $ws = git -c core.whitespace=-blank-at-eof diff --check $mergeBase HEAD -- . ':(exclude)reference/'
        if ($LASTEXITCODE -ne 0) { Fail "whitespace errors or conflict markers in the diff:`n$($ws -join "`n")" }
        else { Pass 'diff whitespace' }

        # every change to the mod is recorded under Unreleased, so a release can't miss it
        $code = git diff --name-only $mergeBase HEAD -- DDVVR/
        $logChanged = git diff --name-only $mergeBase HEAD -- CHANGELOG.md
        if (-not $code) { Pass 'CHANGELOG.md entry (no changes under DDVVR/)' }
        elseif ($logChanged) { Pass 'CHANGELOG.md entry' }
        elseif ($SkipChangelog) { Pass 'CHANGELOG.md entry skipped (no-changelog)' }
        else {
            Fail ("DDVVR/ changed but CHANGELOG.md didn't: add a line under '## [Unreleased]' (see CONTRIBUTING.md > Changelog)," +
                  "`n      or, for a change with nothing user-facing, label the PR no-changelog")
        }
    }
}
finally { Pop-Location }

if ($failed) { Write-Host "`n$failed check(s) failed." -ForegroundColor Red; exit 1 }
Write-Host "`nAll checks passed."
