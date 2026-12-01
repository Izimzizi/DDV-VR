# Changelog

All notable changes to DDV-VR are recorded here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and DDV-VR uses its own
[semantic versions](https://semver.org/) from 0.2.0 (see `CONTRIBUTING.md` > Versioning).

Every pull request that changes the mod adds a line under **Unreleased**. When a version is released, Unreleased
becomes that version's section, and the release notes on GitHub are taken from it.

## [Unreleased]

### Added

- Setting to skip the startup intros: `[General] SkipIntros` (off by default; also in the VR settings menu
  under Screen). With it on, the logo / notice screens, the start menu's copyright / warning screen, the intro
  video and Unity's own splash are skipped, so the game reaches the main menu sooner. (#8, #9)
- The fishing rod stays in the hand, also while fishing: `[Hands] RodInHand` (on by default). The cast
  circle and the thrown hook stay where they are when the rod moves, and the line is drawn from the rod
  tip. (#7)
- Tool and fishing diagnostic for developers: `[Diagnostics] ToolDiag` (off by default) logs tool use and
  fishing steps, and records controller motion to `BepInEx\ddvvr_tooldiag.csv`. (#7)

### Fixed

- With `SkipIntros` on, the game could crash just before the start menu's "press any key". (#9)

## [0.2.0] - 2026-11-30

First release of DDV-VR, a fork of King-EJ's
[Disney Dreamlight Valley VR mod](https://github.com/King-EJ/Disney-Dreamlight-Valley-VR), based on upstream
0.1.26. The zip includes BepInEx 6 (IL2CPP) and its .NET runtime.

### Added

- **Steam Frame support.** Frame controllers are detected automatically and get their own layout: real d-pad,
  bumpers, Menu and View (see `FRAME_LAYOUT.md`). The grips are kept free for VR interaction. Quest and Index
  controllers keep the original controls.
- **VR settings menu:** hold View + Menu (Steam Frame) or Y + left stick click (any controller).

### Changed

- **Works without ViGEm.** VR controller input now reaches the game directly, including the start screen and
  start menu. No ViGEm or other drivers are needed any more.
- Fresh installs start with upstream's tuned settings and the cartoon hand model.

### Fixed

- Tools stay in the hand more reliably (the hand bone is found even if the character loads late).

[Unreleased]: https://github.com/Izimzizi/DDV-VR/compare/v0.2.0...HEAD
[0.2.0]: https://github.com/Izimzizi/DDV-VR/releases/tag/v0.2.0
