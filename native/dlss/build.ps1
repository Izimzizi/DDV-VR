# Builds native/dlss/ddv_dlss.dll (the mod's DLSS bridge) with MSVC, against NVIDIA's DLSS SDK in native/dlss-sdk
# (fetch it first: pwsh -File tools/get-dlss-sdk.ps1). Output: native/dlss/build/ddv_dlss.dll, plus a copy of
# nvngx_dlss.dll next to it.
#
#   pwsh -File native/dlss/build.ps1
$ErrorActionPreference = 'Stop'
$Here = $PSScriptRoot
$Sdk = Join-Path $Here '../dlss-sdk'
if (-not (Test-Path (Join-Path $Sdk 'include/nvsdk_ngx.h'))) { throw "DLSS SDK missing: run tools/get-dlss-sdk.ps1" }

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -prerelease -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw "MSVC (Visual Studio C++ tools) not found" }
$vcvars = Join-Path $vs 'VC/Auxiliary/Build/vcvars64.bat'

$Out = Join-Path $Here 'build'
New-Item -ItemType Directory -Force $Out | Out-Null
$src = (Resolve-Path (Join-Path $Here 'ddv_dlss.cpp')).Path
$inc = (Resolve-Path (Join-Path $Sdk 'include')).Path
$lib = (Resolve-Path (Join-Path $Sdk 'lib/Windows_x86_64/x64/nvsdk_ngx_s.lib')).Path

# /MT: the NGX static library is built against the static C runtime
$cmd = "`"$vcvars`" >nul && cl /nologo /O2 /MT /EHsc /W3 /std:c++17 /LD /I`"$inc`" `"$src`" /Fo`"$Out\\`" /Fe`"$Out\ddv_dlss.dll`" /link `"$lib`" d3d11.lib d3dcompiler.lib advapi32.lib user32.lib"
cmd /c $cmd
if ($LASTEXITCODE -ne 0) { throw "build failed" }
Copy-Item (Join-Path $Sdk 'lib/Windows_x86_64/rel/nvngx_dlss.dll') $Out -Force
Write-Host "built $Out\ddv_dlss.dll"
