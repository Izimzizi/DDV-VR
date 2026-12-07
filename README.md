# DDV-VR: Disney Dreamlight Valley in VR

A VR mod for Disney Dreamlight Valley that aims to make the game play like it was made for VR. It started as a
fork of King-EJ's [Disney Dreamlight Valley VR mod](https://github.com/King-EJ/Disney-Dreamlight-Valley-VR)
(v0.1.26, decompiled) and is being rewritten as our own code, part by part (see [Status](#status)).

Free and non-commercial (see [Licence](#licence)).

## What you get

- **Diorama view** (the default): the valley as a model on a table in front of you, your character in the
  middle. Grab it to drag, zoom and turn it. Build mode uses the same table.
- **First person** at your real height: your room's floor is the character's floor and the world is scaled to
  the character's eyes.
- **The character's own hands**, physical tool use (swing, pour, cast, two-handed reeling) and gestures.
- **Controls made for VR controllers**, inside the game's own input system. Steam Frame controllers get a full
  gamepad layout with the grips kept for grabbing; Quest and Index controllers get a layout of their own. Both
  are detected automatically. See [`FRAME_LAYOUT.md`](FRAME_LAYOUT.md).
- Both eyes matched (sky, fog, grass, shadows), several anti-aliasing modes including DLAA / DLSS, and
  performance options for the headset.

[`CHANGELOG.md`](CHANGELOG.md) lists every change and every setting.

## Install

Download the zip of the [latest release](https://github.com/Izimzizi/DDV-VR/releases) and follow its
`INSTALL.txt`: copy everything into the game folder, start SteamVR (or another OpenXR runtime), start the game.
The zip includes BepInEx 6 (IL2CPP). No ViGEm or other drivers are needed.

- VR settings menu: click both sticks together (hold them to re-centre).
- Settings file: `<game>\BepInEx\config\ddv.vr.cfg` (most settings are also in the VR settings menu).
- Log for bug reports: `<game>\BepInEx\LogOutput.log`.

Requirements: Direct3D 11 (the game's default), an OpenXR runtime. Tested mostly with a Steam Frame over Steam
Link and SteamVR.

## Status

The rewrite free of King-EJ's code is about halfway. Our own so far: the OpenXR bridge, the input system, the
diorama, room scale, the rig, eye cameras, frame submit and game state. Menus and UI, held items and the
settings menu are next. When no upstream code is left, `reference/` is removed and the licence changes (see
[Licence](#licence)).

Bugs and feature requests: [GitHub issues](https://github.com/Izimzizi/DDV-VR/issues).

## Repository

| Folder | What |
|---|---|
| `DDVVR/` | The mod. Builds `DDVVR.dll`. |
| `native/` | `ddv_dlss.dll`, the small native bridge to NVIDIA DLSS. |
| `tools/` | Repository checks, release packaging, changelog helper, `INSTALL.txt`. |
| `licenses/` | Licences of the third-party parts the release zip ships. |
| `reference/` | Untouched decompiled upstream sources, for diffing while the rewrite lasts. |
| `Directory.Build.props` | `GameDir`: the game install path, used for the references. |

Building, testing, the rules for changes, CI and releases: [`CONTRIBUTING.md`](CONTRIBUTING.md).

## Licence

DDV-VR is free and non-commercial. The parts that come from King-EJ / Astien's mod are under their custom
licence: free redistribution or modification, **no commercial use**. See
[`LICENSES README.txt`](<LICENSES README.txt>), which must be included in any redistribution, and `licenses/` for
the third-party parts.

Once the rewrite has replaced all of King-EJ's code, DDV-VR will switch to the MIT licence.
