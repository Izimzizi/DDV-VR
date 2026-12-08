# DreamlightVR - a VR mod for Disney Dreamlight Valley

A VR mod for Disney Dreamlight Valley that aims to make the game play like it was made for VR. It started as a
fork of King-EJ's [Disney Dreamlight Valley VR mod](https://github.com/King-EJ/Disney-Dreamlight-Valley-VR)
(v0.1.26) - thanks to King-EJ for the original that made it possible - and has since been rewritten as its own code.
It was called DDV-VR until 0.2.0.

Free and open source under the [MIT licence](LICENSE).

## What you get

- **Diorama view** (the default): the valley as a model on a table in front of you, your character in the
  middle. Grab it to drag, zoom and turn it. Build mode uses the same table.
- **First person** at your real height: your room's floor is the character's floor and the world is scaled to
  the character's eyes.
- **Your character's body in first person** (`[View] BodyShown`: full body, hands only, or hands and forearms):
  its arms reach your controllers with natural elbows, its fingers follow yours on the controller, and a T-pose
  calibration gives it your arm length.
- Physical tool use (swing, pour, cast, two-handed reeling) and gestures.
- **Menus within reach**: game menus open on a panel at arm's length that you press with a finger; the inventory,
  map and journal are held in your off hand, a watch on your wrist shows the time, energy and currencies, and
  your tools sit in a ring around your hand.
- **Controls made for VR controllers**, inside the game's own input system. Steam Frame controllers get a full
  gamepad layout with the grips kept for grabbing; Quest and Index controllers get a layout of their own. Both
  are detected automatically. See [`FRAME_LAYOUT.md`](FRAME_LAYOUT.md).
- Both eyes matched (sky, fog, grass, shadows), several anti-aliasing modes including DLAA / DLSS, and
  performance options for the headset.

[`CHANGELOG.md`](CHANGELOG.md) lists every change and every setting.

## Install

Download the zip of the [latest release](https://github.com/Izimzizi/DreamlightVR/releases) and follow its
`INSTALL.txt`: copy everything into the game folder, start SteamVR (or another OpenXR runtime), start the game.
The zip includes BepInEx 6 (IL2CPP). No ViGEm or other drivers are needed.

Updating from DDV-VR 0.2.0 or older: delete the folder `<game>\BepInEx\plugins\DDVVR` (otherwise both versions load).
Your settings and finger poses are taken over on the first start.

- VR settings menu: click both sticks together (hold them to re-centre).
- Settings file: `<game>\BepInEx\config\dreamlightvr.cfg` (most settings are also in the VR settings menu).
- Log for bug reports: `<game>\BepInEx\LogOutput.log`.

Requirements: Direct3D 11 (the game's default), an OpenXR runtime. Tested mostly with a Steam Frame over Steam
Link and SteamVR.

## Status

All of the mod is our own code: the OpenXR bridge, the input system, the diorama, room scale, the rig and eye
cameras, the render fixes, the menus and UI, held items and tools, and the body. Next: making more of the game
work the way a VR game would.

Bugs and feature requests: [GitHub issues](https://github.com/Izimzizi/DreamlightVR/issues).

## Repository

| Folder | What |
|---|---|
| `DreamlightVR/` | The mod. Builds `DreamlightVR.dll`. |
| `native/` | `ddv_dlss.dll`, the small native bridge to NVIDIA DLSS. |
| `tools/` | Repository checks, release packaging, changelog helper, `INSTALL.txt`. |
| `licenses/` | Licences of the third-party parts the release zip ships. |
| `Directory.Build.props` | `GameDir`: the game install path, used for the references. |

Building, testing, the rules for changes, CI and releases: [`CONTRIBUTING.md`](CONTRIBUTING.md).

## Licence

DreamlightVR is released under the [MIT licence](LICENSE), copyright Izimzizi and contributors. The release zip
also ships third-party parts under their own licences (BepInEx, UnityDoorstop, the .NET runtime, the Khronos
OpenXR loader, NVIDIA DLSS): see [`LICENSES README.txt`](<LICENSES README.txt>) and `licenses/`.

Releases up to 0.2.0 (as DDV-VR) contained code from King-EJ's mod and stay under its licence (free,
non-commercial). DreamlightVR is a fan-made mod, not made or endorsed by Gameloft or Disney.
