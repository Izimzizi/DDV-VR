# DDV-VR: working notes

Fork of King-EJ's Disney Dreamlight Valley VR mod (decompiled 0.1.26 + our fixes). Licence: free and
non-commercial; `LICENSES README.txt` must ship with any redistribution. **Open tasks are in `TODO.md`** (local only, git-ignored; never commit it).

## Setup

- The game is at `E:\SteamLibrary\steamapps\common\Disney Dreamlight Valley` (`GameDir` in `Directory.Build.props`).
- Unity 6000.0.62f1 IL2CPP, BepInEx 6 be.788, Rewired 1.1.63. Interop assemblies are in `<game>\BepInEx\interop`.
- The user plays on a **Steam Frame over Steam Link**, with SteamVR as the OpenXR runtime. ViGEm is off (`[Input] VirtualGamepad = false`).

## Build / test

- `cd DDVVR && dotnet build -c Release -nologo -o build`, then copy `build\DDVVR.dll` to `<game>\BepInEx\plugins\DDVVR\`.
- Logs: `<game>\BepInEx\LogOutput.log`; the game's own log is `%USERPROFILE%\AppData\LocalLow\Gameloft\Disney Dreamlight Valley\Player.log`.
- Config: `<game>\BepInEx\config\ddv.vr.cfg`.
- Release zip: `powershell -File tools/package.ps1` → `dist/`.
- Repo checks (CI runs the same): `pwsh -File tools/check.ps1 [-Base origin/main]`. CI and the release workflow are in `.github/workflows/`; see `CONTRIBUTING.md`.

## Rules from the user

- Build on the mod, don't remove original behaviour. Quest/Index controllers keep the original controls;
  Steam Frame controllers get the Frame layout (auto-detected).
- In Frame mode the grips are reserved for VR interaction (grabbing).
- No polling for things that don't change mid-game (e.g. controller type comes from an event).
- When the user lists problems, collect the whole list before starting fixes.
- Releases happen only when the user says so: build the zip, the user tests that exact zip, then a draft
  GitHub release with it (CONTRIBUTING.md > Releasing). Versions are our own semver from 0.2.0, set only in
  `Plugin.Version`.

## Key internals

- `OpenXR.dll` is King-EJ's closed native bridge with the OpenXR loader linked in. `OpenXRExtra.cs` hooks the
  runtime's `xrNegotiateLoaderRuntimeInterface` and wraps `xrGetInstanceProcAddr` (CreateInstance, Suggest,
  Attach, Sync, PollEvent).
- Input reaches the game through Harmony patches on Rewired (`RewiredBridge`), fired Rewired events
  (`EventBridge`), and the game's own `global::Input` wrapper (Imported.dll).
- `VRInput.PadButtons` uses `PadControl` bits; `SteamPad.Merge` ORs in the Frame's d-pad / bumpers / Menu / View.
- `reference/` holds the untouched decompiled upstream sources, for diffing.
