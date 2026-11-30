# DDV-VR — local fork of the Disney Dreamlight Valley VR mod

Personal, non-commercial fork of King-EJ's **Disney Dreamlight Valley VR** mod (v0.1.26,
https://github.com/King-EJ/Disney-Dreamlight-Valley-VR), recreated by decompiling `DDVVR.dll` with ILSpy.
The original licence allows free redistribution and modification, but **no commercial use**. Any
redistribution must include the original licence file (`LICENSES README.txt` in the upstream repo).

Tested with a Steam Frame headset over Steam Link (SteamVR OpenXR runtime) and BepInEx 6 be.788 (IL2CPP).
ViGEm is **not** needed any more (`[Input] VirtualGamepad = false`).

See `FRAME_LAYOUT.md` for the controller layout (Steam Frame and Quest-style controllers are detected automatically).

## Layout

| Folder | What |
|---|---|
| `DDVVR/` | The VR mod (decompiled + local fixes). Builds `DDVVR.dll`. |
| `DDVPadFix/` | Old helper plugin (not needed any more): keeps only non-Steam pads on Rewired player 0 and logs pad presses. |
| `reference/original_decompiled/` | Untouched decompiled source of upstream v0.1.26, for diffing. |
| `reference/releases/` | Decompiled source of the 3 upstream releases + `COMPARISON.md` (the release binaries are not included). |
| `Directory.Build.props` | `GameDir`: the game install path, used for the references. |

## Release package

`powershell -File tools/package.ps1` builds the mod and makes `dist/DDV-VR-v<version>.zip`, ready to copy into a fresh
game folder. It contains BepInEx 6 be.788 (IL2CPP) with its .NET runtime, `DDVVR.dll`, `OpenXR.dll`, `hand_left.obj`,
the licences and `INSTALL.txt`. BepInEx and `OpenXR.dll` are taken from a working game install (`GameDir`). Unity's base
libraries are not included; BepInEx downloads them on the first start. No `ddv.vr.cfg` is shipped (the defaults are used).

## Build & install

```
cd DDVVR      && dotnet build -c Release -o build
cd DDVPadFix  && dotnet build -c Release -o build
```

Copy `DDVVR/build/DDVVR.dll` to `<game>\BepInEx\plugins\DDVVR\` and `DDVPadFix/build/DDVPadFix.dll`
to `<game>\BepInEx\plugins\DDVPadFix\`. The upstream DLL is kept in the game as
`BepInEx\plugins\DDVVR\DDVVR.dll.original` (copy it back to undo).

## Local changes (0.1.26.1)

- `MenuFallback.cs` (new): on the start menu (`NewStartMenu`), A / d-pad up-down on the VR controllers
  select and click menu entries directly. It also logs a diagnostic line every 3 s (EventSystem, input
  module, window focus, VR presses vs presses Rewired saw on the pad) and dumps the menu's buttons once.
- Start menu: the game's start menu (`Mdl.Ui.NewStartMenu`) is not made of Unity UI buttons. Its main
  loop waits on the `_trigger` field. A on the main panel sets `_trigger = Trigger.Play` (Continue / New game).
- Focus fix (ruled out as the cause, kept harmless): switches off Rewired's `ignoreInputWhenAppNotInFocus` for Windows.
- `EventBridge.cs` (input without ViGEm): the upstream bridge never worked on this game, because
  `DelegateSupport.ConvertDelegate` can't wrap `Action<InputActionEventData>` (non-blittable struct). It now
  creates its own blank `InputActionEventData` (`il2cpp_object_new`) and fires the game's registered
  Rewired input events with it. Harmony prefixes on `InputActionEventData.GetAxis/GetButton/GetButtonUp`
  answer those fake events from the VR controllers.
- Game `Input.anyKeyDown` / `anyKey` (the game's own wrapper in Imported.dll): VR presses count as
  "any key". This is what got the start screen working without ViGEm.
- `HeldItem.cs` loose tools: the fishing rod hangs on its own bone (`avatarFull/root_rod`), not under the
  hand. Tools within `[Hands] LooseToolReach` (1.2 m) of the hand keep their animated offset to the hand
  and move with it.
- `OpenXRExtra.cs` (new): an in-process OpenXR layer. It hooks the runtime's `xrNegotiateLoaderRuntimeInterface`
  (SteamVR `vrclient_x64.dll`) and wraps `xrGetInstanceProcAddr`. It enables `XR_VALVE_frame_controller_interaction`,
  adds an action set (A B X Y, d-pad, bumpers, Menu, View) and suggests `/interaction_profiles/valve/frame_controller`
  bindings (the mod's own Index bindings copied over, plus the extras). It reads the extras after every
  `xrSyncActions`. Turn it off with `[OpenXR] FrameBindings = false`. XInput (SteamPad) gave nothing over Steam Link.
- `SteamPad.cs` (new): the native OpenXR.dll only binds Quest/Index inputs (A/B/X/Y, trigger, squeeze, stick,
  stick click), so the Steam Frame's d-pad, bumpers, View, Menu and right-hand X/Y never arrive. Steam Input
  still exposes the controllers as an XInput gamepad; SteamPad reads it (`XInputGetState`) and ORs the
  buttons listed in `[SteamPad] Buttons` into the mod's pad. `Mode = Auto` stops adding them if Rewired
  turns out to read that pad itself (avoids double presses). View + Menu held 0.6 s opens the VR settings.
- `HeldItem.cs`: the hand-bone search retries every 2 s (it used to try once, sometimes before the
  character's body had loaded), and logs bone names containing "hand".
- `VRRig.cs`: calls `MenuFallback.Tick()`.

## Known problems being worked on

- Sky gradient doesn't line up between the eyes (lighter/darker patches differ per eye).
- Inventory (Y) is cut off in first person; map and other menus switch the view to third person.
- The fishing rod doesn't follow the hand (other tools do).

## Licence

The original mod and OpenXR.dll are by King-EJ / Astien under a custom licence: free redistribution or
modification, **no commercial use**. See `LICENSES README.txt` (copied from the upstream repo), which must be
included in any redistribution. This fork is free and non-commercial under the same terms.
