# TODO

## Open problems (reported by the user, to fix next)

1. **Sky gradient doesn't match between the eyes.** Some patches look lighter in one eye and darker in the other;
   the gradient doesn't line up. Probably not the OpenXR bridge (geometry is fine). Suspects: a sky dome that
   follows the game camera instead of each eye, the game's sky camera not feeding the VR eyes (the eye cameras
   fall back to Skybox/SolidColor in `Game.cs` ~916), or a screen-space sky/fog effect. Next step: a diagnostic
   that dumps the sky renderers, `RenderSettings.skybox` and what they're parented to, while in the valley.
2. **Menus in first person.** Inventory (Y) opens cut off (not full size). Map and the other menus open full
   size but switch the view to third person. Wanted: every menu opens full size in front of the player, in
   first person.
3. **Fishing rod doesn't follow the hand** (it floats next to the player). Shovel, pickaxe and watering can
   work. The rod is on its own bone `avatarFull/root_rod`, not under the hand. `HeldItem.CaptureLooseTools`
   should carry it, but it didn't work in the test. Check the log for "is not on the hand bone - it is carried
   with your hand". Possibly the distance check (`[Hands] LooseToolReach` 1.2 m) or the tool's renderers/active
   state at that moment.
4. (the user may add more)

## Release

- Release **v0.2.0** (first release of this fork; was planned as 0.1.26.1): the user tests
  `dist/DDV-VR-v0.2.0.zip` on a fresh game folder (cartoon hands, tools in hand, Frame controls), then says
  "release". Process: CONTRIBUTING.md > Releasing. Releases are only made when the user says so.

## Phase 2: controls (see FRAME_LAYOUT.md)

- Grips = grab things in VR (the grips are kept free in Frame mode for this).
- Left grip as a "VR modifier" until then (recenter / height on the right stick).
- Thumbrest touch keeps the laser pointer on.
- Haptics per action (interact, tool hit, fish bite).
- Allow `DpadUp`, `LeftBumper`, `Menu`, `View`, `Thumbrest` as sources in `[Controls]` and the VR settings menu
  (runtimes without SteamVR's binding screen, e.g. Virtual Desktop / VDXR).
- Suggest the extra actions for the Quest Touch profile too (left Menu button) for non-SteamVR runtimes.
- Optionally ship a default SteamVR binding file for the Frame.

## Done (for reference)

- Input without ViGEm: EventBridge with own `InputActionEventData`; the game's `Input.anyKeyDown` answered by
  the mod (the original throws an NRE).
- Steam Frame support: `OpenXRExtra.cs` hooks SteamVR's OpenXR runtime, adds `valve/frame_controller` and
  12 extra buttons. Controller type is detected from the `INTERACTION_PROFILE_CHANGED` event (no polling).
  Quest/Index keep the original controls.
- VR settings: View + Menu (Frame) or Y + left stick click; the d-pad or either stick navigates.
- Fresh-install defaults = upstream's shipped config (cartoon hand, tool offsets, UI sizes...), ViGEm off,
  X/B swap off on the Frame.
