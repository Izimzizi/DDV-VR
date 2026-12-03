# Downloads the parts of NVIDIA's DLSS SDK that the native DLSS helper (native/dlss) needs, into native/dlss-sdk
# (git-ignored: the SDK is NVIDIA's, under its own licence, native/dlss-sdk/LICENSE.txt, and is never committed).
# Downloading it means accepting that licence. Pinned to one SDK release; change $Tag to update.
#
#   pwsh -File tools/get-dlss-sdk.ps1 [-Force]
param([switch]$Force)
$ErrorActionPreference = 'Stop'

$Tag = 'v310.9.16'
$Repo = 'NVIDIA/DLSS'
$Root = Join-Path $PSScriptRoot '..'
$Out = Join-Path $Root 'native/dlss-sdk'

$files = @(
	'LICENSE.txt',
	'lib/Windows_x86_64/x64/nvsdk_ngx_s.lib',
	'lib/Windows_x86_64/rel/nvngx_dlss.dll'
)
# all NGX headers of that release
$tree = Invoke-RestMethod "https://api.github.com/repos/$Repo/git/trees/$($Tag)?recursive=1"
$files += $tree.tree | Where-Object { $_.type -eq 'blob' -and $_.path -like 'include/*.h' } | ForEach-Object { $_.path }

foreach ($f in $files) {
	$dest = Join-Path $Out $f
	if ((Test-Path $dest) -and -not $Force) { continue }
	New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
	Write-Host "get $f"
	Invoke-WebRequest "https://raw.githubusercontent.com/$Repo/$Tag/$f" -OutFile $dest
}
Set-Content (Join-Path $Out 'VERSION.txt') $Tag
Write-Host "DLSS SDK $Tag in $Out"
