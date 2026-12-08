# Contributing to DDV-VR

Thanks for helping! DDV-VR started as a fork of King-EJ's
[Disney Dreamlight Valley VR mod](https://github.com/King-EJ/Disney-Dreamlight-Valley-VR) (decompiled v0.1.26)
and is being rewritten as our own code, so that it plays like a game made for VR. Bugs and feature requests go in
[GitHub issues](https://github.com/Izimzizi/DDV-VR/issues).

## Licence

The mod is **free and non-commercial**: the parts from King-EJ's mod are under their custom licence (see
[`LICENSES README.txt`](<LICENSES README.txt>), which must ship with every redistribution). Once the rewrite has
replaced all of King-EJ's code, DDV-VR switches to the **MIT licence**. By contributing you agree your changes are
released under the current terms and may be relicensed under MIT at that switch.

Never commit binaries: no game, Unity, BepInEx, interop or `openxr_loader.dll` files, and no release zips. `.gitignore`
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

- **Make it feel like a VR game.** A change may replace upstream behaviour when the VR way is better; the mod
  doesn't have to keep King-EJ's way of doing things. When a setting or feature goes, list it under `Removed` in
  `CHANGELOG.md` with what replaces it. Old values left in `ddv.vr.cfg` must be ignored or carried over (e.g. a
  `ViewMode` of `Normal` becomes `Diorama`), never break the mod.
- **Add a config option for a real choice** (comfort, hardware, taste), not to keep an old way around. New
  entries need a default that works on a fresh install, and a description.
- **Controllers are detected automatically.** Steam Frame controllers get the Frame layout; Quest and Index
  controllers get their own column in `Layouts.cs` (no d-pad or bumpers, so those actions move to buttons they
  have). Both are described in [`FRAME_LAYOUT.md`](FRAME_LAYOUT.md). A change to one layout must not break the
  other.
- **Frame mode keeps the grips free** for VR interaction (grabbing); they send no gamepad buttons.
- **No polling for things that don't change mid-game.** For example, the controller type comes from the OpenXR
  `INTERACTION_PROFILE_CHANGED` event, and the player and cameras come from the game's own events.
- **Rewritten code is our own.** A file that replaces upstream code is written fresh from how the game works (its
  decompiled code), not by editing King-EJ's version, so no upstream code is left in it. Files not
  rewritten yet keep the decompiled style of the surrounding code; don't reformat them, because it makes diffs
  against `reference/` useless.
- **Leave `reference/` alone** while the rewrite lasts. It holds the untouched decompiled upstream sources, for
  diffing, and CI fails a PR that changes it. It is removed in one PR at the end of the rewrite, which also drops
  that check from `tools/check.ps1`.
- Update `README.md` or `FRAME_LAYOUT.md` when your change affects them.

## Where things are

| Area | Files |
|---|---|
| Plugin entry, config | `DDVVR/DDVVR/Plugin.cs`, `SettingsMenu.cs` |
| OpenXR bridge (frames, poses, controller actions, Steam Frame bindings) | `OwnXR.cs`, `OwnXRInput.cs`, `OwnXRTypes.cs`, `XR.cs`, `FrameControls.cs` |
| Input into the game | `Controls.cs` (VR controller state), `GameControls.cs` (our Rewired controller), `Layouts.cs` (per-context controls), `Gestures.cs`, `HapticCues.cs`, `SteamPad.cs` |
| Rig, camera, rendering | `VRRig.cs`, `EyeCameras.cs`, `FrameSubmit.cs`, `ViewAnchor.cs`, `Game.cs`, `Diorama.cs`, `EyeMatch.cs`, `RenderFix.cs` |
| Full body, fingers | `FullBody.cs`, `BodyCalibration.cs`, `BodyFacing.cs`, `FirstPersonBody.cs`, `RoomScale.cs`, `Fingers.cs`, `FingerPoses.cs`, `FingerEditor.cs`, `FingerTouch.cs` |
| Hands, tools | `FullBody.cs` (the drawn body and hands), `HeldItem.cs`, `ItemCalibration.cs`, `RodModel.cs`, `Tool*.cs`, `ControllerMarkers.cs` |
| Menus, UI | `VrScreen.cs`, `ScreenPlace.cs`, `HandMenus.cs`, `Watch.cs`, `ToolRing.cs`, `VrGlyphs.cs`, `WorldPrompts.cs`, `MenuTheater.cs`, `UiPass.cs` |

The OpenXR bridge is our own managed code against the Khronos OpenXR loader (`openxr_loader.dll`, from the
official [OpenXR SDK release](https://github.com/KhronosGroup/OpenXR-SDK-Source/releases), x64 build in the
`OpenXR.Loader` NuGet package). King-EJ's closed `OpenXR.dll` is no longer used.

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
3. Add a line to `CHANGELOG.md` under `## [Unreleased]` (see [Changelog](#changelog)).
4. Fill in the PR template, including what you tested in game.
5. CI must pass. The maintainer builds and tests in game before merging.

## Changelog

[`CHANGELOG.md`](CHANGELOG.md) records every change that reaches `main`, in
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) style. It ships in the release zip and the GitHub release
notes are taken from it, so a release contains exactly what is listed there.

- **Every PR adds its own entry** under `## [Unreleased]`, in the right group: `Added`, `Changed`, `Fixed`,
  `Removed` (create the `###` heading if it isn't there yet). Write for players, not for developers: what changed in
  game, and the new `ddv.vr.cfg` setting with its default, if any. End the line with the PR number, e.g. `(#12)`.
- A PR that changes `DDVVR/` without touching `CHANGELOG.md` fails CI (`tools/check.ps1 -Base origin/main`).
  If the change has nothing user-facing (refactoring, logging, comments), add the **`no-changelog`** label to the
  PR instead; CI re-runs when the label is added. Locally: `tools/check.ps1 -Base origin/main -SkipChangelog`.
- Fixing a PR that was merged in the same release cycle? Update its existing entry instead of adding a second one.
- Never edit a released version's section, except for typos.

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
`CHANGELOG.md` has an Unreleased section and its newest version is `Plugin.Version`; on PRs also `reference/`
untouched (until the rewrite removes it), no whitespace errors in the diff, and a `CHANGELOG.md` entry when `DDVVR/` changed (unless the PR has
the `no-changelog` label).

CI can't compile the mod: that needs the game's interop assemblies, which can't be redistributed. The
maintainer builds and tests every change locally before merging.

### Releasing

Releases are made by hand, from the maintainer's PC (the zip needs BepInEx and `openxr_loader.dll` from a
game install):

1. On a `version-<version>` branch from the latest `main`: set `Version` in `Plugin.cs`, then run
   `powershell -File tools/changelog.ps1 -Release`. It moves everything under `## [Unreleased]` into a new
   `## [<version>] - <today>` section and updates the compare links. Check that the section lists every PR merged
   since the last release (`gh pr list --state merged --search "merged:>=<last release date>"`), tidy the wording,
   update `README.md`, commit.
2. Build the zip: `powershell -File tools/package.ps1` → `dist\DDV-VR-v<version>.zip` (with `CHANGELOG.md` in
   it) and `dist\DDV-VR-v<version>-notes.md` (the release notes: that version's changelog section plus install,
   bug report and licence lines).
3. Test **that zip** on a fresh game folder (don't rebuild after testing; the release must be the tested zip).
4. Push, merge the version PR, then create a draft release with the tested zip and the notes:
   `gh release create v<version> dist\DDV-VR-v<version>.zip --draft --notes-file dist\DDV-VR-v<version>-notes.md --title "DDV-VR v<version>"`
5. Add known problems to the notes on GitHub if needed, then publish the draft.
