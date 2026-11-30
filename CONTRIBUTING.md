# Contributing to DDV-VR

Thanks for helping! DDV-VR is a fork of King-EJ's
[Disney Dreamlight Valley VR mod](https://github.com/King-EJ/Disney-Dreamlight-Valley-VR), rebuilt from the
decompiled v0.1.26 plus our own fixes. Open work is tracked in [GitHub issues](https://github.com/Izimzizi/DDV-VR/issues).

## Licence

The mod is **free and non-commercial**. By contributing you agree your changes are released under the same terms
(see [`LICENSES README.txt`](<LICENSES README.txt>)), which must ship with every redistribution.

Never commit binaries: no game, Unity, BepInEx, interop or `OpenXR.dll` files, and no release zips. `.gitignore`
blocks most of them and CI checks it.

## What you need

- Disney Dreamlight Valley (Steam) with **BepInEx 6 be.788 (IL2CPP)** installed and started once, so
  `<game>\BepInEx\interop` exists. The easiest way is to install a DDV-VR release zip.
- .NET SDK 6 or newer (the project targets `net6.0`).
- A PC VR headset with an OpenXR runtime (SteamVR, Meta, Virtual Desktop...).
- Optional: PowerShell 7 (`pwsh`) for `tools/check.ps1`; Windows PowerShell 5.1 works too.

If the game isn't at `E:\SteamLibrary\steamapps\common\Disney Dreamlight Valley`, don't edit
`Directory.Build.props`. Set a `GameDir` environment variable once instead (MSBuild picks it up):

```powershell
[Environment]::SetEnvironmentVariable('GameDir', 'D:\Games\Disney Dreamlight Valley', 'User')
```

or pass it per build with `-p:GameDir="D:\Games\Disney Dreamlight Valley"`.

## Build and test

```powershell
cd DDVVR
dotnet build -c Release -nologo -o build
copy build\DDVVR.dll "<game>\BepInEx\plugins\DDVVR\"
```

Then start the game in VR. Useful files:

| File | What |
|---|---|
| `<game>\BepInEx\LogOutput.log` | Mod log |
| `%USERPROFILE%\AppData\LocalLow\Gameloft\Disney Dreamlight Valley\Player.log` | Game log |
| `<game>\BepInEx\config\ddv.vr.cfg` | Mod config (delete it to get the defaults back) |

The mod can't be tested in CI. Every pull request needs to have been tried in game. Say in the PR what you
tested, with which headset, runtime and controllers.

Before you push, run the repository checks (the same ones CI runs):

```powershell
pwsh -File tools/check.ps1 -Base origin/main
```

## Rules for changes

- **Build on the mod, don't remove original behaviour.** Quest and Index controllers keep the original
  controls; Steam Frame controllers get the Frame layout ([`FRAME_LAYOUT.md`](FRAME_LAYOUT.md)), detected
  automatically. If a change alters how something behaves, put it behind a `ddv.vr.cfg` option.
- **Frame mode keeps the grips free** for VR interaction (grabbing).
- **No polling for things that don't change mid-game.** For example, the controller type comes from the OpenXR
  `INTERACTION_PROFILE_CHANGED` event, not a per-frame check.
- **New config entries** need a default that works on a fresh install, and a description.
- **Leave `reference/` alone.** It holds the untouched decompiled upstream sources, for diffing. CI fails a PR
  that changes it.
- Keep the decompiled code style of the surrounding file. Don't reformat files you aren't changing, because it
  makes diffs against `reference/` useless.
- Update `README.md` or `FRAME_LAYOUT.md` when your change affects them.

## Where things are

| Area | Files |
|---|---|
| Plugin entry, config | `DDVVR/DDVVR/Plugin.cs`, `SettingsMenu.cs` |
| OpenXR layer (Steam Frame bindings) | `OpenXRExtra.cs`, `Native.cs` |
| Input into the game | `RewiredBridge.cs` (Harmony patches on Rewired), `EventBridge.cs` (fired Rewired events), `VRInput.cs`, `PadControl.cs`, `SteamPad.cs` |
| Camera, rendering | `VRRig.cs`, `Game.cs`, `RenderFix.cs` |
| Hands, tools, UI | `HandModels.cs`, `HeldItem.cs`, `HandHud.cs`, `UIPanel.cs`, `Laser.cs`, `Pointer.cs` |

`OpenXR.dll` is King-EJ's closed native bridge; we don't have its source.

## Bug reports

Use the issue form. Always attach `BepInEx\LogOutput.log`, and say which headset, runtime and controllers
you use.

## Pull requests

We use [GitHub flow](https://docs.github.com/en/get-started/using-github/github-flow): `main` is always
releasable and protected, nobody pushes to it directly, and every change lands through a pull request.

1. Create a branch from the latest `main`, named after what it does: short, lowercase words joined by hyphens,
   no prefixes (`fishing-rod-follows-hand`, `frame-haptics`, `inventory-cutoff-first-person`,
   `version-0.2.1`). Keep it short-lived and delete it once merged.
2. Keep a PR to one topic. Short imperative commit subjects ("Carry the fishing rod with the hand").
3. Fill in the PR template, including what you tested in game.
4. CI must pass. The maintainer builds and tests in game before merging.

## Versioning

DDV-VR has its own version numbers, `major.minor.patch`, starting at **0.2.0** (upstream ended at 0.1.26).
The version is set in one place, `Version` in `DDVVR/DDVVR/Plugin.cs`; the BepInEx attribute and the log use it.

- Bug fixes only: bump the patch (0.2.0 → 0.2.1).
- New features or changed controls: bump the minor (0.2.x → 0.3.0).
- 1.0.0 when the mod is considered complete.

## Maintainers

### CI

`.github/workflows/ci.yml` runs `tools/check.ps1` on every push and PR: no binaries tracked, licence and package
files present, `Plugin.Version` is `major.minor.patch` and used by the BepInEx attribute, PowerShell scripts clean;
on PRs also `reference/` untouched and no whitespace errors in the diff.

CI can't compile the mod: that needs the game's interop assemblies, which can't be redistributed. The
maintainer builds and tests every change locally before merging.

### Releasing

Releases are made by hand, from the maintainer's PC (the zip needs BepInEx and `OpenXR.dll` from a game
install):

1. Set `Version` in `Plugin.cs`, update `README.md`, commit.
2. Build the zip: `powershell -File tools/package.ps1` → `dist\DDV-VR-v<version>.zip`.
3. Test **that zip** on a fresh game folder (don't rebuild after testing; the release must be the tested zip).
4. Push, then create a draft release with the tested zip:
   `gh release create v<version> dist\DDV-VR-v<version>.zip --draft --generate-notes --title "DDV-VR v<version>"`
5. Edit the notes on GitHub, then publish the draft.
