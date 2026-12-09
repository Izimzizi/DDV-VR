# Steam Frame button layout for DreamlightVR

The Frame has every button of a normal gamepad, so the layout follows the game's own gamepad scheme
one-to-one. VR-only features use the buttons a gamepad doesn't have (the grips, and both stick clicks together).
Game actions come from the game's Rewired map (logged as "Game actions (Rewired) -> gamepad").

## Current layout

| Frame control | Acts as | Walking around | Menus | Build mode | Other modes |
|---|---|---|---|---|---|
| Left stick | LS | Move (follows the head/hand direction in first person) | Navigate | Move cursor | Swim, boat |
| Left stick click | L3 | - | - | Center cursor | - |
| Right stick | RS | Turn (snap/smooth, mod) | Previous / next tab | Rotate / zoom camera | Fishing camera |
| Right stick click | R3 | Reset camera | - | Find similar | Reset filters (cooking) |
| A | A | Interact | Submit | Place | Reel in fish |
| B | B | Cancel / dismount | Back | Cancel | - |
| X | X | Use tool | Sort | Remove / duplicate | Reel in fish, photo |
| Y | Y | Secondary interact | Mark item / recipe | Replace / quick save | Smart transfer |
| D-pad | D-pad | Boat cabin (up) | Navigate | Precision pan | - |
| LB (left bumper) | LB | Sprint | Mark recipe (cooking) | Rotate counter-clockwise, undo | Photo undo |
| RB (right bumper) | RB | - | Filters (cooking) | Rotate clockwise | Send to team feed |
| LT (left trigger) | LT | Emote wheel | Sort (cooking) | Camera mode 1 | Swim down, selfie zoom |
| RT (right trigger) | RT | Tool wheel | Request item | Camera mode 2 | Swim up, crane |
| Menu | Start | Game menu | Show filters | Group / diagonal mode | - |
| View | Back | Inventory | Track / reset filters | - | Show/hide UI (photo) |
| Right grip | - (VR) | First person: grab (tools, the reel), close the fingers. Diorama: drag / zoom the table | - (press menus with a finger) | Drag / zoom the table | - |
| Left grip | - (VR) | First person: grab (tools, the reel), close the fingers. Diorama: drag / zoom the table | - (press menus with a finger) | Drag / zoom the table | - |
| Both stick clicks | - (VR) | VR settings menu (click), re-centre (hold 0.8 s) | | | |

VR settings menu: either stick or the d-pad moves (up/down chooses, left/right changes a value),
A or the trigger selects, B closes.

**Controllers are detected automatically** (from the OpenXR interaction profile the runtime reports):
- **Steam Frame**: the layout above. The d-pad, LB/RB, Start and Back come from the real buttons; the grips send
  no gamepad buttons and are kept for VR interaction.
- **Quest / Index / anything else**: the same idea with the grips free. These controllers have no d-pad and no
  bumpers, so per game context those actions sit on buttons they have (`Layouts.cs`): sprint = left stick click,
  menu tabs = right stick left / right, build mode rotate = triggers; hold Y = Menu (or the Quest's Menu button),
  hold X = View; in walking mode B = use tool and X = the B actions (cancel, dismount). Where the stick already
  does it (menu navigation, precision pan) the d-pad is simply left out.

**Diorama view** (`[View] ViewMode = Diorama`, the default; first person is the other choice, switched in the VR
settings menu): the valley is a model on a table in front of you with your character in the middle. Hold one grip
and move the hand to drag the valley; hold both grips and pull apart / push together to zoom, twist to turn it.
Right stick: left / right turns the table in steps, up / down zooms. Re-centre (hold both stick clicks) puts the
character back in the middle at the starting size.

**Gestures** (`[Gestures]`): reach over a shoulder and squeeze the grip = the backpack
(`[UI] Backpack`; off: the inventory); with the bag out, grip at an item with your other hand to hold it (keep the
hand on it for half a second: the whole stack), let go over another slot to move it, throw it to drop it, bring it
to your mouth to eat / drink it, or hold that hand's trigger to use / open it; wave a raised hand at a villager = start talking to them (like A).

## Ideas not done yet

1. **Thumbrest touch** (both controllers report it) as a button of its own. The fingers already use the
   controller's touch sensors for their pose.
2. **More haptics:** a pulse when a tool hits something. Interact and fish bites already have one (`HapticCues`).
3. **Remapping inside the mod**, per game context, for runtimes without SteamVR's binding screen (Virtual
   Desktop / VDXR). The old bridge's `[Controls]` button mappings were removed with it, so this would build on
   `Layouts.cs`.
4. **A default SteamVR binding file** for the Frame. The extra actions (A, B, X, Y, d-pad, bumpers, Menu, View)
   already show in SteamVR's binding screen for the game.

Done or dropped from the earlier list: the grips now grab (tools, the diorama table), so the "left grip as a VR
modifier" idea is dropped; the Quest's own Menu button is bound too.
