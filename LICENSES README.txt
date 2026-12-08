DreamlightVR - licences

DreamlightVR, a VR mod for Disney Dreamlight Valley, is released under the MIT licence (the LICENSE file):
Copyright (c) 2026 Izimzizi and contributors.

It started as a fork of King-EJ's Disney Dreamlight Valley VR mod (v0.1.26) and has since been rewritten as its
own code; none of King-EJ's code is left in it. Releases up to 0.2.0 contained King-EJ's code and stay under that
mod's licence (free, non-commercial).

Disney Dreamlight Valley is a game by Gameloft; DreamlightVR is not made, endorsed or supported by Gameloft or
Disney. Disney is a trademark of Disney Enterprises, Inc.

Third-party components the release zip redistributes, each under its own licence (in the licenses folder):

1. BepInEx

DreamlightVR uses and redistributes BepInEx, which is licensed under the:
GNU Lesser General Public License (LGPL) v2.1
A full copy of this license is provided in the file LICENSE-BepInEx.txt.
Official repository: https://github.com/BepInEx/BepInEx


2. OpenXR loader (openxr_loader.dll)

The mod's OpenXR bridge uses and redistributes the Khronos OpenXR loader, which is licensed under the
Apache License 2.0 (or MIT, at your choice). Copyright (c) The Khronos Group Inc. and contributors.
This license is available in Licenses folder as LICENSE-OpenXR-loader.txt.
Official repository: https://github.com/KhronosGroup/OpenXR-SDK-Source

3. NVIDIA DLSS (nvngx_dlss.dll, ddv_dlss.dll)

The DLAA anti-aliasing option uses NVIDIA DLSS. This mod redistributes NVIDIA's DLSS runtime (nvngx_dlss.dll)
and contains NVIDIA's NGX SDK library inside ddv_dlss.dll. These parts are NVIDIA's, licensed under the NVIDIA RTX
SDKs License (in Licenses folder as LICENSE-NVIDIA-DLSS.txt), not under the MIT licence: you may not reverse
engineer them, remove their notices or redistribute them on their own, apart from this mod.
NVIDIA, GeForce RTX and DLSS are trademarks and/or registered trademarks of NVIDIA Corporation.
Official repository: https://github.com/NVIDIA/DLSS


4. UnityDoorstop (winhttp.dll)

BepInEx is started by UnityDoorstop, which this mod's release zip redistributes. It is licensed under the
GNU Lesser General Public License (LGPL) v2.1, in Licenses folder as LICENSE-UnityDoorstop.txt.
Official repository: https://github.com/NeighTools/UnityDoorstop


5. .NET runtime (dotnet folder)

BepInEx's .NET runtime, redistributed in the release zip, is licensed under the MIT license, in Licenses folder
as LICENSE-dotnet-runtime.txt.
Official repository: https://github.com/dotnet/runtime
