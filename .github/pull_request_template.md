## What and why

<!-- What does this change, and which problem does it fix (link the issue / TODO.md item)? -->

## Tested in game

<!-- The mod can't be tested in CI. Say what you tried in VR. -->

- Headset / runtime: <!-- e.g. Steam Frame over Steam Link, SteamVR OpenXR -->
- Controllers: <!-- Steam Frame / Quest Touch / Index -->
- What I checked:

## Checklist

- [ ] `pwsh -File tools/check.ps1` passes
- [ ] Builds with `dotnet build -c Release` in `DDVVR/`
- [ ] Original behaviour kept (Quest/Index controls unchanged, or the change is behind a config option)
- [ ] Nothing under `reference/` changed, no binaries added
- [ ] New config entries have a sensible default and a description
- [ ] `README.md` / `FRAME_LAYOUT.md` / `TODO.md` updated if needed
