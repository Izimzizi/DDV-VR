# Changelog

All notable changes to DreamlightVR (called DDV-VR until 0.2.0) are recorded here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and DreamlightVR uses its own
[semantic versions](https://semver.org/) from 0.2.0 (see `CONTRIBUTING.md` > Versioning).

Every pull request that changes the mod adds a line under **Unreleased**. When a version is released, Unreleased
becomes that version's section, and the release notes on GitHub are taken from it.

## [Unreleased]

### Added

- **One setting for the VR UI's anti-aliasing** ([Camera] `UiAntiAliasing2`, Off by default): Off draws the UI (the
  backpack, the tool wheel, the UI screen) after the world in every anti-aliasing mode, sharp and in its own colours
  (the game's tonemapping and colour grading no longer darken it), against the world's depth, so your hands and the
  world in front still cover it; On draws it with the world. Replaces `UiAntiAliasing` and `[UI] BackpackPass`.

- **Full body in first person** (test): see your whole body except the head. Its arms reach your controllers
  (the elbows bend down and out, the shoulders follow long reaches, the forearms stretch a little if your arms are
  longer than the character's), and it leans, bends and crouches with your head while the feet stay planted. Tools
  stay in the hand `[Hands] ToolsHand` picks: in your right hand the body's own right hand holds the tool with the
  game's grip. The body faces where your hands are and lets your head turn up to 45 deg on its own before following it (turning just your head no longer moves the shoulders), holds still while you stand (no idle sway), keeps its own upper body (the spine, shoulders and arms start from the character's rest pose - upright, shoulders level - instead of the game's animation, which turned the chest when holding a tool; the legs still walk with the game's animation and the fingers take the game's grip), and the elbow swings and the forearm turns with your wrist
  (look at your watch). With it on, your eyes are at the character's eyes (its eye bones; the game's
  first-person spot sits lower). It is drawn by a copy of the character, so the game's own animation is left untouched. `[View] FullBody` (off by default),
  "Full body" in the settings menu.
- **Fingers follow yours** on the controller: hold the grip for a fist (all but the index and thumb), the index
  closes as you pull the trigger, the thumb closes on the stick or a face button when the other fingers close too.
  Grip held with the index off the trigger points (the index straightens), with the thumb off gives a thumbs-up, and
  the trigger pulled with the grip let go and the thumb on gives an OK sign. The poses start from the game's own (the
  standing hand and a fist from its animations), tuned in game; the fingers bend only round their own hinge, so they
  no longer lean toward the thumb, and the index rests along the other fingers and curls into the palm past the thumb.
  **Adjust finger poses** (settings menu, Hands): make a pose with your other hand and tune each joint (bend, turn,
  roll, move) with the tools-hand stick; saved to `BepInEx\config\ddvvr_finger_poses.txt`, which is read again when
  you edit it by hand. The drawn body's
  index moves apart from the other fingers (its own copy of the mesh, skin cut between them by where each vertex sits;
  locked outfit meshes are measured first), so pointing doesn't stretch them. A hand holding a tool keeps the game's
  grip round it. Gloves that join the index and middle finger past the knuckles (the Dreamlight armour) are
  blended there, so the skin between them stretches far less when you point (it stretches in the game's own animation too). `[Hands] FingerTouch` (on).
- Full body: in first person the torso stays under your head when the game counts a menu as open (also when its
  camera goes off after loading in with no menu showing), so the arms no longer fold back over the body.
- **Body calibration** for the full body: "Calibrate body (T-pose)" in the settings menu. Stand with your arms out
  to the sides, hold both triggers for two seconds, let go to save (`[View] BodyCalibration`). The character's arms
  then have your length, so its elbows bend where yours do, and its shoulders sit where yours are. It also measures the line each forearm turns round and the line each wrist bends round (turn your palms, then bend your wrists), so turning a palm turns only the forearm, the elbow stays put, and a bent wrist (web-shooter) keeps the forearm where it is; the drawn wrist never bends past 85 deg.
- **Room scale in first person**: walk around your room and the character walks with you, along the ground it can
  walk on (a wall or a drop stops it), smoothly from a few centimetres, so you stay in its body. `[View] RoomScale` (on), "Room scale" in the
  settings menu.
- **Menus at arm's length, pressed with a finger**: a game menu (inventory, map, quest log...) opens on a panel
  within reach in front of you, a little low and tilted towards your eyes; touch it with a fingertip (either
  hand: the tip of the drawn index finger, so it follows your finger; `FingerTip` without a drawn hand) to press (it acts on touch, like a real button; menu tabs too), slide a held finger to scroll. The panel
  stays where it opened while you go between tabs, pages and details, until the menus are closed. A dot shows where your finger is over. Stick and buttons still work. `[UI]
  TouchMenus`, `PanelDistance`, `PanelWidth`, `PanelHeight`, `FingerTip`.
- **Conversations in VR**: they stay in first person (or the diorama) instead of switching to the game's camera
  (your view turns to face the speaker when they are off to the side); every other menu stays in your view too,
  except those that show something with the game's camera (wardrobe, photo mode, house expansion, mounts);
  what the villager says floats in a bubble over their head, and your answers are on the panel in front of you
  (a long quest answer makes the panel bigger instead of being cut off). `[UI] BubbleHeight`, `BubbleScale`.
- **A backpack you can look into** (instead of the flat inventory): reach over a shoulder and grip, and a copy of
  the bag your character wears comes into that hand, held by the small handle on top of the bag body (found from the
  model's bones, so the shoulder straps don't count) and hanging, front turned towards you (it swings as you move
  your hand); the plain backpack if none is worn, and it changes when your outfit does. Let go and it stays in the
  world, hanging from where its handle was and still swinging until it settles (your hands pass through it, giving
  it a slight nudge on the way in); grip near it to take it back; bring it over your shoulder and let go (or walk 2
  m away) to put it away. Your items rise out of the middle of its top when it comes out or the page changes and
  float above the bag, its companion row moved just clear of the handle (or 15 cm in front of its front face), a
  page of 14 slots at a time (two of the game's sets of 7: rows of 5, or each set a block of 4 over 3) in the game's
  slot order, as real 3D models with their counts (kept up to date as items come and go) (an icon card for items
  without a model), empty slots as faint rings; after them the next set of slots you can buy (padlocked, with a buy
  button and its price over it: it opens the game's own purchase popup) and the set after that (crossed out). Touch
  a round page number at the panel's right edge with a fingertip to turn the page. The companion's slots are a row
  below (up to 7; the ones it can't hold yet dimmed), its picture at the left. Slots carry the game's quest and
  favourite-gift markers. Your hand near an item makes it grow with a light buzz and shows a small playing card over
  it: its kind (quest item, liked gift), its name, the energy it gives and what it sells for with the inventory's
  own icons and amounts, a meal's stars (the inventory's star, a row of their own), and its description (`[UI]
  BackpackItemCard`), see-through to taste (`[UI] BackpackCardOpacity`), in one of two looks (`[UI]
  BackpackCardStyle`: Collectible, with the item's kind on a band; Art, with the item's inventory picture in a
  window); grip there and you hold one (keep the hand on it for half a second and you hold the whole stack, a buzz
  says so; the slot shows what is left). It stays in your hand while you hold the grip: let go over another slot
  (yours or the companion's) and it moves there, let go with a throw (faster than 1.5 m/s, away from the bag) and it
  drops on the ground (the game drops only whole slots, so part of a stack first goes to an empty slot, yours or the
  companion's; with the bag full only a whole stack can be thrown), let go anywhere else and it flies back to its
  slot. Keep it at your mouth for 0.4 s to eat it or drink an elixir, one per touch; hold that hand's trigger to use
  a consumable or open a present (0.8 s; both holds rumble rising from very mild with a ring filling around the
  item, and nothing is used if you stop sooner) (the trigger doesn't reach the game while you hold an item);
  anything refused (part of a stack with no free slot, not food, can't be used) gets one clear "no": two short sharp
  pulses, the game's own can't-drop sound, the item shaking before it flies back, and a few words on what to do
  instead on the game's tool wheel cloud (its real particle effect, without its flashes), coming out of the bag
  where the items aren't (in front of it, or above it when the items are in front), drawn over everything. The
  game's own inventory is opened once out of sight the first time the bag comes out, for eating, dropping and
  buying. `[UI] Backpack`, `BackpackItemSize`, `BackpackItemsPlace2`, `BackpackLayout2`, `BackpackPanelGap`,
  `BackpackSlotsPerPage4`, `BackpackSlotsPerRow3`, `BackpackFloatDistance`, `BackpackTakeAllHold`,
  `BackpackThrowSpeed`, `BackpackUseHold`, `BackpackEatHold`, `BackpackHold`, `BackpackHoldTurn`. The companion's
  slots go lower under the items, leaving a gap to grab the handle, or at the handle or beside the items (`[UI]
  BackpackCompanionPlace`), facing you, moved and turned to taste (`[UI] BackpackCompanionX` / `Y` / `Z` / `Turn` /
  `Tilt`). The items and slots are drawn with the world, so they stay right with the UI drawn apart (`[Camera]
  UiAntiAliasing`). A bag left behind goes back to your back when you walk away from it, shrinking to a ball that
  flies over your shoulder or flying back whole (`[UI] BackpackFlyBack`), and stays out while the VR settings are
  open. Each item's amount is on a badge at its top right, as in the inventory. Split a stack by gripping it with
  your other hand and pulling apart: the further you pull, the more you take (`[UI] BackpackSplitPull`); let go and
  the part goes to an empty slot, like the game's Split. The item your hand is at sways gently or turns slowly
  (`[UI] BackpackHoverMotion`). Each slot is marked by a ring of the tool wheel's cloud (`[UI] BackpackSlotLook2`,
  `BackpackCloud*`; or a plain disc).
- **Tool ring**: holding the tool button shows your real tools in a ring around your hand instead of the flat
  wheel; reach into one to pick it (it grows and turns), let go of the button to take it. The stick still works.
  `[UI] ToolRing`, `ToolRingRadius`, `ToolRingModelSize`. The emote wheel stays the game's wheel, on the HUD screen.
- **VR button pictures**: the game's button prompts (by "Talk", "Use tool", menu tabs...) show the button on your
  VR controller that does that action now (Steam Frame layout or Quest / Index layout), drawn by the mod: a letter
  on a disc, a stick with its arrows, a d-pad arrow, LT / RT / LB / RB, Menu's bars; on Quest / Index a held Y / X
  (Menu / View) has a ring. `[UI] VRButtonPictures` (off: the game's Xbox pictures).
- **Prompts where they belong**: the game's floating prompts (interact button, progress circle, quest marks) hang
  over what they belong to only when it is near your character or you look right at it, and fade in and out;
  item pickers stay on the screen, which comes within reach so they can be pressed. `[UI] PromptNear`,
  `PromptLookAngle`.
- In first person your character's body, clothes and hair are drawn as shadow only: you don't see them, but the
  shadow on the ground stays. Hands, held items and tools stay visible.
- `[Audio] HearFromHead` (on by default; VR settings menu: Hear from your head): the game's sound is heard from
  your head, so it comes from around you as you turn (diorama and build mode: as if you stood at the table's
  middle). Before, it came from the game's camera whichever way you looked. (#22)
- Anti-aliasing in the headset: `[Camera] AntiAliasing` (also in the VR settings menu under Picture). MSAA2 /
  MSAA4 / MSAA8 draw the eyes with hardware multisampling (steady edges; MSAA4 by default), FXAA / SMAA use an
  edge-smoothing pass (needs post-processing), TAA is URP's temporal anti-aliasing (also smooths the game's
  cut-out leaves, which MSAA can't; needs post-processing), Auto follows the game's graphics preset as before (its TAA
  becomes SMAA), None is off. DLAA runs NVIDIA DLSS at full resolution on each eye (NVIDIA RTX
  graphics cards; needs post-processing): temporal like TAA but sharper; `[Camera] DlssPreset` picks the DLSS
  model. The mod now ships NVIDIA's `nvngx_dlss.dll` and its own `ddv_dlss.dll` (NVIDIA RTX SDKs License, see
  `LICENSES README.txt`). Changes apply live. The flat game camera stays without MSAA.
  DLSS Quality / Balanced / Performance draw the eyes at 67 / 58 / 50 % size per side and let DLSS bring them up to
  the headset's resolution (faster; the same `DlssPreset`; textures get a matching mip bias).
  `[Camera] UiAntiAliasing` keeps the VR UI (UI screen, world prompts) out of the world's anti-aliasing:
  it is drawn on its own and laid over each eye afterwards, so TAA / DLAA don't smear it and FXAA / SMAA don't blur
  its text (Auto: with those modes; the UI is then always on top, so world prompts show through walls). (#18, #19)
- **Diorama view** (replaces the Normal view): the valley as a model on a table in front of you, your character in
  the middle. One grip drags it, both grips zoom and turn it, the right stick turns it in steps and zooms
  (`[Diorama] Scale`, `TableTop` above your real floor, `TableDistance`). Cutscenes still show the
  game's own camera, life size. Menus and the tool ring keep their real size at any scale. (#20)
- Comfort: the view's edges darken while you turn with the stick in first person (`[Comfort] Vignette`: Off, Light,
  Medium, High). (#20, #21)
- **Your real floor is the game's floor:** the mod tracks from the room's floor (OpenXR STAGE space; the old start
  position if the runtime has none). First person puts your floor on the character's feet and scales the world so
  your eyes are at the character's eyes (`[View] MatchCharacterSize`, on), so ducking and leaning move you as in real
  life. "Measure your height" in the VR settings menu stores your standing eye height (`[View] YourEyeHeight`);
  `[View] Seated` lifts you to it while sitting. Automatic re-centres (view changes, cutscenes) only turn and move
  the view, never change its height. (#21)
- **New input system:** the VR controllers are now a controller of their own inside the game's input system, with
  a layout per game context (walking, build mode, each menu, fishing, photo mode, ...). Rewired, the game's input
  library, makes the presses, releases and menu events itself, so every menu reacts like it does to a gamepad.
  Replaces King-EJ's fake-gamepad bridge (about 2,700 lines and 40 patches). (#20)
- Quest / Index controllers get the grip-free layout too: actions that need a d-pad or bumpers move to buttons
  these controllers have, per context (see `FRAME_LAYOUT.md`); hold Y = Menu (or the Quest's own Menu button),
  hold X = View. (#20)
- **Gestures** (`[Gestures] Enabled`): reach over a shoulder and grip = inventory; wave a raised hand at a villager =
  start talking to them (like A). (#20)
- Haptic cues: a tap when an interaction of your character goes through (pick up, harvest, open, talk), three
  pulses when a fish bites. (#20)
- **Own OpenXR bridge:** the mod talks to the headset through its own managed code and the official Khronos
  OpenXR loader (`openxr_loader.dll` 1.1.65, Apache 2.0). King-EJ's closed `OpenXR.dll` is no longer used or
  shipped. Each frame is submitted with the exact display time, eye poses and FOVs it was drawn with (no more
  whole-view judder from the old bridge sending the next frame's values), eyes and hands are located at the exact
  frame time, and the frame calls take less time (xrWaitFrame + xrBeginFrame about 4 ms less per frame). Same
  controls (Quest/Index and the Steam Frame layout). Direct3D 11 only. `[Camera] SubmitMatchingPose` is gone
  (the fix it switched is built in). (#16)
- Setting to skip the startup intros: `[General] SkipIntros` (off by default; also in the VR settings menu
  under Screen). With it on, the logo / notice screens, the intro video and Unity's own splash are skipped, so
  the game reaches the main menu sooner. The start menu's copyright / warning screen still shows. (#8, #9, #12)
- The fishing rod stays in the hand, also while fishing: `[Hands] RodInHand` (on by default). The cast
  circle and the thrown hook stay where they are when the rod moves, and the line is drawn from the rod
  tip. (#7)
- Tool and fishing diagnostic for developers: `[Diagnostics] ToolDiag` (off by default) logs tool use and
  fishing steps, and records controller motion to `BepInEx\ddvvr_tooldiag.csv`. (#7)
- **The character's own hands** in first person, instead of King-EJ's VR hand models (always on). They line up
  with the controllers by themselves, are mirrored like the VR hands, show the game's finger animation and leave
  armour out. `[Hands] ToolsHand` (Right by default) picks which of your hands
  holds tools; "Calibrate left / right hand" in the VR settings menu fine-tunes each hand (`[Hands] HandOffsets`).
  They are drawn in the game's menus too. (#10)
- **Grab tools:** with character hands, a tool you pick floats in front of you; grip near it to take it exactly
  where and how you grab it, and grab it again with either hand any time. `[Hands] GrabTools` (on by default).
  (#10)
- **Swing the pickaxe or shovel** to use it: a fast downward swing hits or digs at contact, where the tool head
  is. `[Hands] PhysicalSwing` (on), `SwingSpeed` (2.5 m/s) and `AimWithTool` (on). The use-tool button keeps
  working. (#10)
- **Tilt the watering can** to water under its spout: `[Hands] PhysicalPour` (on by default). (#10)
- **Physical fishing:** hold the rod back and fling it forward to cast, pull it up to hook a fish or reel, pull
  up with no bite to cancel. The line stays on the rod tip and the hook hangs from it on a short string.
  `[Hands] PhysicalCast` (on), `CastSpeed` and `YankSpeed` (2 m/s). (#10)
- **Two-handed fishing:** while one hand holds the rod, grip anywhere on the reel with the other hand to take
  the reel (not the rod), and crank it round. The fist closes round the crank handle and the reel turns with
  your hand around the spool's own axis. Cranking 120 degrees while a fish bites answers it, like the pull; the
  same crank with nothing biting reels the line in, and once a fish is on, a crank outside the zone misses it,
  so cranks have to be timed. The held rod is drawn as a copy with the reel as its own turning piece (the
  game's rod model has no reel part). `[Hands] TwoHandedReel` (on) and `ReelCrankDegrees` (120), also in the
  VR settings menu. (#13)
- The character faces where your headset faces, also when walking sideways or backwards: `[View] BodyFacesHead`
  (on by default). (#10)
- "Calibrate this item" in the VR settings menu: grab the held item with the other hand and move / turn it to
  set its placement (`[Hands] HeldItemOffsets`). The fishing rod gets its own placement. (#10)
- **Grass, sky, fog and shadows look the same in both eyes** (`[Camera] MatchEyeEffects` and `MatchEyeShadows`,
  both on; "Eye matching" in the VR settings menu). Both eyes cull with one shared view, so they draw the same
  objects. They also share one grass mask, so grass is cut the same way at the edges of roads and placed objects.
  The sky, fog and water caustics shaders get each eye's off-centre view right; before, each eye's sky and haze
  were turned about 12° to its own side. The right eye uses the left eye's shadow maps each frame. (#14)
- `[Camera] GrassDistance` (1.5): how far grass is drawn, times the game's distance. `[Camera] DetailDistance`
  (2): models keep their detailed version further away (LOD bias). `[Camera] SkyNoise` (on): the weather's noise
  on the sky / fog. All also in the VR settings menu, with switches for the game's render passes for testing. (#14)
- Diagnostic for developers: `[Diagnostics] PerfLog` (off by default) logs the frame rate, the mod's time per part,
  the OpenXR frame calls, the frame submit check and Unity's own main-thread / render-thread / GPU frame times
  and the main thread's time per stage of Unity's frame (scripts, animation, particles, rendering...) every 10 s. (#16)
- **Smart cull:** `[Camera] SmartCull` (Auto by default) hides small objects far away, by how big they look from
  your head, so buildings, ground and trees stay. Fixed hides objects smaller than `SmartCullSize` degrees (1) past
  25 m; Auto hides only as much as needed to keep the headset's frame rate (at most what Fixed would hide), and shows
  them again when there is time to spare; it also hides more while the headset gets fewer than 94% of its frame
  rate. Only still objects (no characters, animals or effects). Also in the VR settings menu (Picture). (#17, #20)
- `[Camera] OcclusionCulling` (on): the eyes use the game's own skipping of objects hidden behind others; off is for
  testing what it saves. In the VR settings menu (Picture). (#17)
- `[Camera] CullDistance` (0 = off): the eyes stop drawing objects past this many metres, on the layers the
  game's Ultra Low preset culls. `[Camera] ExtraLights` (on): off leaves only the sun lighting the world. Both in the
  VR settings menu (Picture), for less work per eye on high presets. (#17)
- `[Camera] MaxShadowCascades` (0 = the game's): at most this many sun shadow layers; each is drawn for both eyes,
  so fewer layers is less work per frame. "Shadow layers" in the VR settings menu (Picture). (#17)
- `[Camera] UnityFrameLimiter` (on by default): Unity's frame limiter at the headset's refresh rate; off leaves the
  pacing to the VR runtime alone. Also in the VR settings menu (Picture), for testing. (#16)
- **Title screen room:** before the game world (intros, title / start menu, loading) you stand in a quiet room
  with a starry sky, in front of a big fixed screen with the game's menus. `[UI] MenuTheater` (on by default),
  `TheaterScreenDistance`, `TheaterScreenWidth`; also in the VR settings menu under Screen. (#15)

### Changed

- Start of the native VR UI: the watch, the backpack / paper map / book held in the off hand and menus turning
  towards crafting stations are taken out (never released), so the HUD and all menus show on the VR screen as in
  the flat game while their VR versions are built. Conversations, the title screen room, the tool ring, VR button
  pictures and world prompts stay.
- **Grabbed tools are held by their handles:** a hand holds a tool while its grip is held; let go (with no other
  hand on it) and it floats back to its spot in front of you. Taking it doesn't move or turn the tool: your drawn
  hand closes on the nearest point of its handle (the shovel's shaft and the top of its D-grip, the watering can's
  whole handle down to the lower handle past the knob, the pickaxe's shaft, the fishing rod at the game's grip) and
  stays on that point until you let go; take it again somewhere else to move your hand. On the handle the hand only
  turns round it (your wrist's roll), never off it or into it, and the middle of the fist is where the game's own
  hold puts the handle. Both hands can hold it at once, each at its own point: the tool aims between your hands
  and stays aimed when the second lets go; when one hand is left holding it, the tool eases into that hand as
  you hold it (the hand isn't left bent onto the handle).
  Tools are held the same way in either hand, except the fishing rod, whose reel is always on the side of the hand
  that doesn't hold its grip (worked out from the rod's model each time it floats or is taken, and the rod drawn
  mirrored when needed). With the rod the other hand takes the reel's crank: the hand closes on the crank's
  knob and stays on it while you crank; your hand drives the knob like a real crank (its move along the knob's way
  round turns it, at any speed), so it keeps turning when your circles drift off the reel's middle or tilt. The fingers curl round the handle (or the knob) until their tips meet it,
  instead of closing into a fist. The held fishing rod no longer sways with the character's idle. Each tool's hold
  is recorded once per session (`Tool hold:` lines in the log, meshes in `BepInEx\dreamlightvr_tool_holds\`).
  Floating, the pickaxe points forward, the shovel stands blade down and the watering can sits on its bottom, and
  each bobs and sways gently in the air. A picked tool appears in place instead of jumping there: once it has
  settled in the character's hand (still, its handle in the fist) its place there is kept for every later pick,
  and it is hidden until then (past the game's equip and its summon effect, which are kept from drawing) and pops
  up once settled (0.4 s, with a
  small bounce; it can be taken while it grows). A tool you let go of in
  the middle of an action doesn't play that action on in the air, and while a tool's action plays the full body
  keeps standing as you are (it doesn't bend down to dig). Held in one hand a tool has weight (`[Hands] ToolWeight`): the watering
  can dangles from its handle and swings as you move, the other tools lag your hand a little and droop a few
  degrees; in both hands they are held still. Each tool's weight has its own slider (`[Hands] WeightPickaxe`,
  `WeightShovel`, `WeightCan`, `WeightRod`). "Set float position ..." on the Hands page lets you grab a floating
  tool, move and turn it where you like and save that as its float place (`[Hands] FloatPoses`); the
  built-in places were set that way. A floating tool faces the hand that reaches for it: as your left hand
  comes nearer than your right it turns into the mirror image of its place (and back for the right), so either
  hand takes it the proper way round; the fishing rod's reel goes to the other side with it. Held by its D-grip the shovel swings forward and back round the grip's bar; the
  watering can held by its lower handle is a solid weight (its body is in front of the hand). `[Hands] ReelAngle` (45 degrees by default)
  turns the rod round its grip so the reel sits where you like (mirrored in the left hand). Taking a tool with
  the other hand no longer changes the `ToolsHand` setting (only for that pick).
  `[Hands] FloatTools` off (settings: "tools float in front") puts a picked tool straight into your tools hand,
  where it stays until the other hand takes it. `[Diagnostics] ToolGripDiag` (off) shows and logs the handles and
  hands for testing.
- **The mod is now DreamlightVR** (it was DDV-VR) and is **MIT-licensed** (`LICENSE`, copyright Izimzizi and
  contributors): all of King-EJ's code has been replaced, so none of it is left. It still credits King-EJ's
  original mod as its starting point. Releases up to 0.2.0 stay under that mod's licence.
  - The plugin is `BepInEx\plugins\DreamlightVR\DreamlightVR.dll` and the settings are `BepInEx\config\dreamlightvr.cfg`.
    The first start takes over `ddv.vr.cfg` and `ddvvr_finger_poses.txt` (the old files are left), and the log warns
    when the old `BepInEx\plugins\DDVVR` folder is still there: delete it, or both versions load.
  - Diagnostic files are named `dreamlightvr_*` and the release zip `DreamlightVR-v<version>.zip`. SteamVR keeps your
    controller bindings: the name the mod gives OpenXR and its action sets are unchanged.
  - A few log lines are worded differently.
- First person draws one body, posed by you, and the new "Body" choice (`[View] BodyShown`, replacing the Full
  body on / off switch `[View] FullBody`) says how much of it you see: Full body (as before), Hands only (cut at the
  wrists) or Hand and forearm (up to the elbows). The hands, arms and finger tracking are the same in all three
  (without full body they were a separate set of hand meshes, and showed a second, half-tracked pair after full
  body had been on). An existing FullBody = true becomes Full body, false becomes Hand and forearm. The game's
  character is always drawn as shadow only in first person. Where the hands are cut, the openings are closed, so you
  can't see into the arm. Match character size scales the world the same in all three: the eye height comes from
  the character's eyes whatever is drawn (the hands used to start sized for the lower first-person spot until
  full body had been on once).
- Turning full body on in play no longer twists the arms: the body is already built at load-in, so it is never
  measured from a skeleton whose hands were just moved to the controllers.
- The game's own render effects (weather / haze, film look, painterly look, SSAO...) are switched on the Picture
  page under "Game effects", with the other picture settings (they were test rows on the Eye matching page; the
  choice is saved in `[Camera] DisabledRenderFeatures`, as before).
- "Show the headset view on the monitor" (`[General] MirrorToDesktop`) is in the settings menu's General page.
- The character's hands line up with the controller as SteamVR (the OpenXR runtime) defines it: the middle of
  the fist on its grip pose, the knuckles along its aim pose (the controller's pointing ray), the thumb on top.
  This replaces the mod's own 5 cm drop and 25° forward tilt. `[Hands] HandOffsets` and "Calibrate left / right
  hand" still fine-tune it.
- Build mode shows the house / valley on the diorama table, centred where the game's build camera looks and
  turned with it (the right stick still turns and zooms the game's camera). Both grips zoom, one grip drags; its
  size is kept apart from the valley's. This replaces the life-size view from the game's camera. (#22)
- The rig, eye cameras, frame submit, game state and camera anchor are rewritten (no King-EJ code left in
  them); the game's player, camera, menu cameras and cutscenes are now followed through the game's own events
  instead of being looked up every second. (#22)
- Held items are rewritten (no King-EJ code left): the hand bones, the tool cloud's and the feet's anchors come
  from the game's own character nodes and are looked up again when the game swaps the character's visual; the
  player's tools, the reward spot and the spot for collected consumables come from the player and its camera
  instead of searches through the whole scene; whether the player is busy is worked out once a frame. The code is
  split into `HeldItem` (hands, item, placing), its parts for offsets, hands, grabbing, loose tools and the rod,
  and `HandVfx` and `ShownItems`.
- The settings and the VR settings menu are rewritten (no King-EJ code left): every config key and default is
  the same, so existing `ddv.vr.cfg` files keep working, and the menu has the same pages and rows. The settings
  are in `Settings.cs`, the menu in `SettingsMenu` (input), `.Pages` (rows) and `.Panel` (drawing). Edits to
  `ddv.vr.cfg` outside the game are now noticed by a file watcher instead of checking the file every second.
- The render fixes are rewritten (no King-EJ code left): render passes in `RenderFix`, picture effects (depth of
  field, fog, detail distance) in `RenderFix.Picture`, the URP asset (shadows, extra lights, MSAA) and the eyes' cull
  distance in `RenderFix.Urp`. A change to one of their settings applies at once instead of within 2 to 5 s;
  picture-effect profiles are searched again when a scene loads or unloads, and the eyes' shadow settings are put
  back right after the game applies its own shadow settings. The slower checks stay only to catch the game
  changing things on its own.
- **Menus stay in first person:** with the first person view, the map, quest log, settings and other menus open
  on the screen in front of you instead of switching to the game's camera. Menus that show something
  with the game's camera (wardrobe, photo mode, house expansion, mounts) still use it. `[UI] MenusInFirstPerson` (on
  by default). A menu that opens shows up straight in front of you. (#15)
- **The VR settings menu opens with both stick clicks** (holding them re-centres the view). The Steam Frame's
  View + Menu combo is removed (`[SteamPad] SettingsCombo` / `SettingsComboHold` are gone), because it also
  opened the game's menu. Y + left stick click still works. (#10)
- The VR settings menu's Hands section shows only what applies to the chosen hands. (#10)
- `[Camera] MatchEyeShadows` now makes the shadows the same in both eyes; before, it only made them sharper and
  steadier. (#14)
- **The VR settings menu has sections:** a sidebar (General, View, First person, Controls, Hands, Tools, Tool wheel, Screen, Picture, Eye matching) and one page per section, with values in their own column and a help line
  for the chosen setting. Sidebar: up/down picks a section, right or A opens it; on a page, B goes back to the
  sidebar (B on the sidebar closes). The bumpers (Steam Frame) or the grips (other controllers) switch sections
  from anywhere. (#14)
- A caught fish or reward floats above the controller that isn't holding a tool. The fishing rod is mirrored when
  it is held in the right hand. (#10)

### Removed

- The Hide body option (`[View] HideBodyInFirstPerson`): the body is always hidden in first person, and what you
  see is set by Body.
- `[General] LeftHanded` and its menu row: the right controller is the main hand; tools go in either hand and
  interactions work with both.
- `[Camera] PostProcessing` and its menu row: the eyes use the game's post-processing as the game does; single
  effects are switched on the Picture page.
- `[Camera] NearClip` and `MinFarClip`: the eyes keep 0.03 m and 300 m, the old defaults.
- Opening the VR settings menu by holding Y + left stick click: both stick clicks open it.
- The pointer (right grip + A, `[Controls] PointerInteract`) and the VR screen's follow modes (`[UI] FollowMode`,
  `HandWidth`, `HandOffset`, `ResolutionX`, `ResolutionY`, `MatchGameResolution`, `UIPlainRender`): menus are
  pressed with a finger now; the screen always matches the game window and never takes the game's picture effects.
- The hand HUD and hand wheels (`[UI] HandHud`, `HandHudScale`, `HandHudLeftOffset`, `HandHudRightOffset`,
  `HandHudRightScale`, `HandWheels`, `HandWheelSize`, `HandWheelScale`, `HandWheelOffset`): replaced by the tool ring; the HUD is on the
  VR screen as in the flat game, until the native VR UI replaces it.
- `[UI] XboxButtonIcons` (replaced by `VRButtonPictures`), `PickerDistance`, `PickerHeight`, `PickerSize` and
  `WorldPromptItemHeight` (pickers are on the reachable screen; prompts sit on top of what they belong to).
- `[View] BuildModeTilt` (build mode is on the diorama table now) and `[Camera] MoveAudioListenerToHead` (it moved
  a Unity audio listener the game doesn't use; replaced by `[Audio] HearFromHead`). (#22)
- The Normal view and its `[View] NormalViewZoom`, `NormalViewHeightOffset`, `NormalViewPitch` (the diorama view
  replaces it; a `ViewMode` of `Normal` becomes `Diorama`). (#20)
- The first-person eye settings `[View] EyeFromHeadBone`, `EyeHeight`, `[Camera] FirstPersonEyeOffset` and
  `WorldScale`: your measured height and the character's size set the eye level now. (#21)
- Input settings of the old bridge: the 16 `[Controls]` button mappings (`ButtonSouth`, `DpadUp`, ...),
  `[Input] ActionOverrides`, `GamePlayer`, `ForceGamepadMode` (gamepad mode is always kept while VR runs),
  `[Controls] SwapXBFirstPerson`, `BuildModeGamepad`, `[OpenXR] FrameLayout`, `FrameSwapXBFirstPerson`,
  `[View] ViewToggleCombo` and `ViewToggleHold` (the view is switched in the VR settings menu) and
  `[SteamPad] Sticks`.
  `[SteamPad] Buttons` is now `[SteamPad] ExtraButtons` with new names (`LB`, `RB`, `Menu`, `View`, ...). (#20)
- **King-EJ's VR hand models** and `hand_left.obj`: the character's own hands are always used in first person.
  Where they are not on the controllers (outside first person), small controller markers show where the
  controllers are (teal = left, orange = right). The 17 hand-model settings are gone (`HandModel`, `CustomHand*`, `HandShader`, `SwapHandShape`, `FlipHandFaces`,
  `HandDoubleSided`, `HandColor`, `Left/RightHand Position/Rotation/Scale`, `MirrorRightFromLeft`), and so is
  `WeaponInHand`. (#20)
- `[Camera] FlatCameraMode` and "Flat game camera" in the VR settings menu: the game's own (flat) camera is
  always off. Lite and Full drew the scene a second time for nothing (the desktop window shows the headset's view,
  and the fish bubbles show without it). (#20)
- **ViGEm virtual gamepad** (`[Input] VirtualGamepad`): input reaches the game through Rewired directly. (#20)
- The aiming laser (`[Aiming] LaserSight`, `LaserButton`) and the developer scene dump. (#20)
- King-EJ's held-item log dumps (every renderer on the character, and with `[Diagnostics] ToolDiag` every tool and
  the fish ripples): `ToolDiag` logs the tools on its own.
- Settings that nothing read (also not in upstream 0.1.26), so they did nothing: "Same picture in both eyes"
  in the VR settings menu (`[Camera] SameImageBothEyes`), and the config entries `[Camera] EyeFix`,
  `DisableFlatCameraRendering` (the flat camera is always off), `[View] EyeHeightSmoothing`, `HideReticle`,
  `NoAimCrouch`, `FirstPersonKeepWalls`, `[Aiming] FlashlightInLeftHand`, `FlashlightPositionOffset`,
  `AdjustHoldTime`, `AdjustWeapon`, `ShotsAlongLaser`, `NoAutoAim`, `[Controls] PointerTapMode`,
  `[UI] HandHudGunOffset`, `SpeechBubbleSize` and `[Input] ControlsVersion`. Old values left in the config file
  are ignored. (#14)

### Fixed

- Full body: shadow edges near and far swam while you walked or turned your head. The view's eye height followed
  the character's eye bones, which bob with every step, so the world's scale (and with it the eyes' near plane and
  the shadow cascades) changed every frame. The eye height is now measured once while the character stands idle
  and held until something real changes (a new character or outfit, a loading screen,
  Match character size); the log says each time ("Full body: eye height measured").
- The settings menu's help for Gestures said a wave or clap is an emote; it now says what the gesture does: wave
  a raised hand at a villager to talk to them.
- Return to title closed the game in VR. The game resets itself for it: it destroys every object that lives across
  scene loads except its own list, and that took the VR rig, the eye cameras and the mod's other objects with it.
  The mod's objects are now on that list ("Keep on reset" in the log), and the VR controller is made again
  with the game's new input system after the reset (it was left on the old one, so the world never loaded).
- Full body: taking out or putting away the fishing rod twisted the arms and hands. The rod's mesh hangs under the
  character, so the body was built again each time it came or went, in the middle of the take-out animation. Tools
  no longer count as part of the body (they were already left out of what it draws). A log line now says why the
  body is built again ("Full body: building again - added / gone").
- Full body: the arms were sometimes broken right after loading in. You stand in the world before the game's
  loading screen is gone, and the game's camera stays off until it is; the body was sometimes built then, from the
  character's spawn pose (turned away from you). The body is now built only once the game's camera is back on. Log
  lines say why the body is thrown away and whether it was built in a menu.
- Menus (the title screen, the inventory and others) were cut off or off centre on the VR screen. The game places
  parts of its menus by the window size, and the VR screen was drawn at a different size; it now follows the game
  window (`[UI] MatchGameResolution`, on by default). (#15)
- **The whole view juddered** (jumped about while turning your head) a few seconds after loading, even at full
  frame rate. The VR bridge often sent a frame to the headset with the next frame's display time and eye
  positions; each frame now goes out with the ones it was drawn with. (#16)
- Smoother frame times: the character hands' skinning, scene searches and the render-effect scan no longer cost
  several milliseconds a frame or cause regular spikes. Frames are handed to the VR bridge without waiting for
  Unity's render thread (it made busy scenes jump between about 1 and 11 ms; there is no switch for the old way). The tool check, the feet search and the world prompts no longer search the whole scene or the whole
  character every second. (#16)
- The render effects the game switches with its graphics preset (SSAO) stayed as they were when the mod first saw
  them (off at the title screen), so SSAO never came on and its switch in the VR settings menu did nothing. They now
  follow the game's preset; the menu switch turns them off. (#17)
- With the flat game camera off, the eyes could stay without post-processing (it was read from the flat
  camera once, e.g. on the title screen) and the Post processing switch did nothing. The eyes now follow the
  game's own post-processing setting. (#17)
- With `SkipIntros` on, the game could crash at the start menu. (#9, #12)
- `[Camera] NoFog` now switches the game's fog / haze off for good; before, it came back and flickered. (#14)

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

[Unreleased]: https://github.com/Izimzizi/DreamlightVR/compare/v0.2.0...HEAD
[0.2.0]: https://github.com/Izimzizi/DreamlightVR/releases/tag/v0.2.0
