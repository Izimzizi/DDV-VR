# Upstream releases compared

Downloaded from github.com/King-EJ/Disney-Dreamlight-Valley-VR. Each folder holds `zip/` (download),
`files/` (unzipped) and `src/` (DDVVR.dll decompiled with ILSpy).

| Release | Mod version | What's in the zip |
|---|---|---|
| Disney_Dreamlight_Valley_VR (base, 2026-10-11) | 0.1.17 | Full install: BepInEx loader (winhttp.dll, doorstop), config, DDVVR.dll, OpenXR.dll, ViGEmClient.dll, hand_left.obj |
| update1 (2026-10-11) | 0.1.25 | DDVVR.dll, OpenXR.dll, ViGEmClient.dll, config (**overwrites ddv.vr.cfg**), README |
| update2 (2026-11-06) | 0.1.26 | DDVVR.dll, OpenXR.dll, README only (**no ViGEmClient.dll, no config**) |

update2's DDVVR.dll is byte-identical to the one that was installed (`DDVVR.dll.original`).

## The input code is the same in all three

`RewiredBridge.cs`, `EventBridge.cs`, `VirtualGamepad.cs`, `Patches.cs`, `VRControl.cs` and `PadControl.cs`
are identical in 0.1.17, 0.1.25 and 0.1.26. Every version does the same thing:

- **ViGEm active** (ViGEmBus installed + ViGEmClient.dll present + `VirtualGamepad = true`): the VR
  controllers drive a virtual Xbox 360 pad. The mod's own injection (RewiredBridge Harmony patches and
  EventBridge) is **switched off** (`if (VirtualGamepad.Active)` in Game.cs and RewiredBridge.cs).
- **ViGEm not active**: the mod injects through Harmony patches on Rewired `Player.GetButton*`/`GetAxis*`
  and through EventBridge. On this game EventBridge fails ("Delegate has parameter of type
  Rewired.InputActionEventData (non-blittable struct) which is not supported"), so title screen / menu
  events can't be faked. The README says ViGEm is "needed for title screen / pause / menus / dialogue".

## What each update changed

- **0.1.17 → 0.1.25 (update1)**: Pointer (laser) interaction (`Pointer.cs`, `PointerInteract`,
  `PointerTapMode`), rewards / caught fish shown above the right hand (`RewardsInHand`...), held-item
  work (HeldItem.cs +270 lines, tool animations, player tasks), custom hand file sizing/shader
  (`CustomHandSize`, `HandShader`), cutscene camera handling, picker width.
- **0.1.25 → 0.1.26 (update2)**: build mode (furniture): plain gamepad controls, view tilt
  (`BuildModeTilt`, `BuildModeGamepad`), working "Normal view tilt". Nothing input/menu related.

## Why "update2 only" behaved differently

With only update2 extracted, ViGEmClient.dll was missing, so ViGEm never started. The mod then used its
injection path, and SteamVR's "use as gamepad" (Steam Input presenting the Steam Frame controllers as Steam
pads, which Rewired reads natively) carried the menu input. That combination worked for menus and interactions.
