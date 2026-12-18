# Seated tabletop controls

## Trigger selection, orders and input after loading, 17 December 2026

Turning your head as you release the trigger should keep the same unit,
building or selection box under the pointer. GuardSelectionRelease holds
automatic camera follow until the game sees the left mouse button up.
GuardOrderRelease does the same for the right button on A/X orders.
Both default on. Follow can resume as soon as the release is observed.

After loading, changing context or regaining tracking, each trigger, grip
and primary button must cross its own release threshold before it works.
Resting fingers on the grip no longer blocks a fresh trigger press.
The transition cancels old input without moving a panel or resetting the view.

The public launcher turns Diagnostics.RecordHands off at startup.
For local debugging, set RecordHands to true in the live config and
back to false to stop. Each recording creates a separate file under
BepInEx/xr-input in the VR copy. It includes hand poses and button
presses. No audio is recorded. Files grow with play time. Keep these
files private and save any you need before updating or uninstalling.

Use frame and utc to follow a press. Compare left/right sample (OpenXR
aim and grip poses, buttons and sticks), world-space beam start/end and
ground, hit, panel and UI candidate with cursor (routed), output (queued
mouse event and observed device state) and pixelGround. Check later
selected/count and orders for the actual game response. The observed
mouse can lag the request. UI candidates alone cannot prove activation.
On build 27288060, order targets use Unity x,z (game x, minus map y).
A null target or missing order readback means unknown. Pan rows show
why focus was requested. Gate changes may have no hand sample.

## Local player options, 13 December 2026

Choose controllers with Snap (default) or Smooth before launch. Smooth
maps right-stick X proportionally to turn speed after the dead zone,
90 degrees per second at full deflection by default. The first dominant
axis wins until neutral. Returning from tracking loss, a grip or a click
requires neutral again. Height stays on right-stick Y. World scale does
not multiply angular speed. SmoothTurn and SmoothTurnSpeed are live.

KeyboardMouse is a startup choice. The game owns key bindings, scrolling,
zoom, minimap, click and drag. The headset follows the RTS camera with
head tracking. Look at the fixed HUD and move the mouse to point. A
white dot follows the native pixel on panels and the camera's ray on
terrain. A terrain miss falls back to the panel. This mode keeps the
desktop visible, skips controller actions and suppresses VR camera follow,
edge blocking, hand patches, dashboard splitting and synthetic events.
F8 recenters the headset in both modes. Game focus is needed for input.

## Battle controls, 13 December 2026

Aim at **VR CONTROLS** below the left end of the roster and pull the trigger. Trigger anywhere
on the card to close it. The card follows the roster, including its angle and
scale. Adjust GuideWidth (zero hides the card) and GuideGap under Hud.

| Touch input | In battle |
| --- | --- |
| Trigger | Left-click. Select, drag a box, activate a command or target an ability. |
| A on the right or X on the left | Tap for right-click or hold and move to right-drag. Repeat to give orders to the same selection. On a command button the game decides what right-click does. |
| Hold the other hand's A or X, then trigger | Shift + left-click or drag to modify the selection. |
| Hold the other hand's A or X, then tap the pointing hand's A or X | Shift + right-click to queue. For example, hold X and tap A at each waypoint. |
| Tap B or Y | Close the guide, otherwise clear the selection. With nothing selected, send Escape. |
| Hold B or Y | Recenter without sending Escape. |
| Click right stick | Pause using the native Pause key on Touch and Index. |

While the game is paused you can still fly, turn and two-hand scale the
world, and the dashboard stays where you put it, so you can look around the
battlefield. The pause menu (Escape) uses one continuous panel.

On a plain trigger tap between squadmates, a direct hit still wins.
If the game picks nothing, the nearest of your squads surrounding the
tap wins. Empty ground still clears the selection. This leaves box drags,
Shift, commands and placement alone.

Standalone right-click happens on release at the press point. Move past the
drag threshold while held to start a native right drag from that point.
A/X orders on the battlefield use the larger OrderDragThreshold (0.15 of
the display height), so a hand drifting during a shift-queued order still
lands the waypoint where you pressed.
A held trigger selection box keeps growing until you release, even where
the game's own screen UI (roster bar, minimap, build menu) or the screen
edge would have stopped it (DragOverScreenUi).
If a tall building or cliff hides your laser point from the desktop camera,
a press pans that camera to the point first so the click lands where you
aimed (OcclusionLimit, 2 m; zero turns it off).
The test build shows an orange box when the game's attack rectangle
is active. Otherwise it shows the gold order line. Trigger selection is
cyan. On clear terrain tap A/X to move. A right drag there did not move
the squad in r53. The Attack Move command card is a separate control.
Keep the modifier hand steady until the other hand presses its button.
Using the held button as Shift consumes its tap. Index uses A/B on
each hand, Vive uses menu/trackpad click, and Microsoft uses menu/stick click.
The card shows Touch labels. The game retains its own keyboard bindings.

For a scripted test use `panel guide 0.5 0.5 0.5 0.5` to tap the guide,
`world confirm` for right-click, `world orderdrag .46 .47 .57 .55` for a held
right drag, `panel prompt .5 .5 .5 .5` for A without a pose at the title,
`world queue` for the two-hand chord, or
`panel pause` for a right stick click. Supply the same start and end UVs
for each single point. Clear the request before repeating it. Check the
default Hold pose at HeadPitch −38 with `tools/check_vr_guide.py LEFT RIGHT`
on both mirror images. It compares the rendered card with the atlas from
`tools/control_guide.ps1`. A turned or moved panel needs a new reference pose.

### Controller rays and load transitions, 13 December 2026

In the candidate, Motion.ClipHighRays defaults on. If a downward
controller ray starts above SurfaceHeight, the terrain query starts
where it crosses that height. It keeps the original maximum reach.
This skips an overhead collision on Chill Grave. Turn it off to compare
with the original behaviour. Native viewport probes and upward rays
are unchanged. Tabletop taps on headquarters and a stationary squad
passed on each hand at scale 50. Moving and ground-level taps remain
unreliable. At the base, zooming around the point below the player
can put the view in ice. FixedPivot=false and re-aiming before the
second spread reached open ground in cg13.

Diagnostics.TraceInput logs the current prerequisite on transitions.
An idle scripted probe differs from a focus or tracking loss. After
a window resize, wait for a fresh HUD at the new dimensions and return
the controls to neutral. The title, map and battle accepted scripted
first presses without a panel move. That does not validate physical
controller sync. For native outcomes and evidence see
docs/CHILL_GRAVE_2026-12-13.md.

### Squad taps, 17 December 2026

The router keeps the initial ground point of a plain world click. On the
frame after mouse-up, check for an empty native selection and no hovered
target in the same battle. Use the local battle slot's active, selectable,
visible, ungarrisoned units. Two living members of one unit must each be
within Motion.SquadTapRadius (3 game metres, zero disables) and form an
angle of at least 90 degrees at the tap. Rank by distance to the mean of
all living member positions. Equal distances use the lower entity ID.
Call SelectEntity once and verify the resulting MainSelection and count.

In solo Skirmish at pitch -41, select the starting squad and send
`world confirm .49 .57 .49 .57`. Once settled, compare a cleared selection
and `world click .528 .552 .528 .552` at radius 0 and 3. Member spacing
can change between runs. Check the probe log for a native miss and nearby
members, then verify the selected ID, count and subsequent clear.
Also test `world left`, a direct hit, drag, Shift and A/X.

### Solo match driver, 13 December 2026

HandProbe uses normalized bottom-left coordinates. Use `left` and
`leftorder` instead of `click` and `confirm` to send the same actions from
the left hand. `add` holds the left primary around a right trigger press.
Compare selectedCount and the selected portraits before and after. The
driver never writes the selection or orders directly. For example,
`panel add .298 .070 .298 .070` aims at the second roster slot. Use
`world pull .4 .5 .5 .5` to drag with one grip or `world twist .4 .5 .5 .5`
to rotate with two grips at constant span. Compare eye, yaw and scale
in snapshot.json. These are simulated poses and buttons, so controller
hardware and comfort still need a wearer.

For an additive box, select a unit first, then probe
`world adddrag .25 .39 .40 .61`. Compare selectedCount and the actual
highlighted portraits before and after. For a two-grip panel resize, use
`panel resize .267 .07 .16 .24` over the roster. The last pair specifies
initial and final hand half-spans in metres. Right grip takes the panel
first, left grip joins, then both hands spread. Check rosterScale in the
snapshot alongside world scale, then recenter. Use at least four frames
per phase for these two probes.

## Setup screen and scale, 13 December 2026

With MotionControls enabled at launch, MenuScreen defaults on in the
RenderEvent / TwoCameras / Separate path. The screen starts at the seated
centre until the loading screen closes and both the battle HUD and RTS
camera are present. Put on the headset and face forward. Hold **B or Y for
one second** (Touch), either B (Index), trackpad click (Vive) or thumbstick
click (Microsoft) to reset position, yaw, scale and table. No aiming needed.
Release before repeating. F8 works too. RecenterHold sets the duration.

In [Motion], MenuScale defaults to 1.5 for the title, setup and loading
screens. At the default PanelWidth of 1.5 m, these screens are 2.25 m wide.
Set MenuScale to 1 for the original size. PanelDistance and the battle HUD
stay the same.

At the title prompt pull either trigger or press A/X (A on Index, menu on
Vive or Microsoft). Only this prompt accepts active buttons without tracked
poses. Release and press again if the button was held when the screen opened. Later
menus use the laser and trigger. A press stays on its original pixel until
the hand moves farther than UiDragThreshold (6% of display height). Beyond
that distance the game receives a drag. Battlefield clicks allow 4% of screen
height for the first quarter second (WorldClickTolerance, WorldClickSeconds).
After that, WorldDragThreshold (1.2%) permits fine movement. Crossing the
threshold unlocks the drag until release. Setup accepts page grips but ignores world movement,
orders and groups. A new screen camera or
a switch into battle cancels the old press and requires neutral input.
MenuScreen=false disables the setup screen. The monitor remains available.

### Travel and scale, 12 December 2026

- Push the left stick to travel in the direction you face or strafe. Looking
  down doesn't add vertical motion. Right stick up raises you, down lowers
  you. Flick sideways to turn 30 degrees. Return to neutral for another
  turn. SnapDegrees=0 turns this off. SnapThreshold defaults to 0.7.
- Grab open space with one grip to pull the table. Use both grips to twist
  or change size around the point beneath you. The game samples the surface
  once at the start of each two-hand gesture (GroundPlane fallback 0).
  Move over the troops, then spread. Repeat to reach soldier scale.
  Recenter with B/Y or F8.
- The sticks use tracking metres per second. TravelSpeed defaults to 1,
  LiftSpeed to 0.8, StickDeadZone to 0.18 and TravelMaxStep to 0.05 seconds.
  Below tabletop scale both speeds rise by the inverse square root of the
  scale ratio, capped by TravelBoost (5 by default, 1 disables). Sticks stop on
  a press, grip, menu, tracking loss or focus loss. Return them to neutral.
  Touch, Index and Microsoft have thumbstick suggestions. Vive wands keep
  grip travel.
- FixedPivot defaults on. Turn it off to use the previous approach below.

### Modular dashboard, 13 December 2026

Battle starts with four panels 38 degrees below the seated horizon
(BattlePitch). Resources and population sit above the minimap on the left.
The squad roster and its five hotkeys sit below the opening squad and HQ
selection rays. RosterDrop shifts just that strip down the dashboard
in metres (default 0.44). Selection, abilities and construction sit on
the right. DashboardScale defaults to 1.5. Setup
keeps the separate MenuScale setting. Pause uses one continuous page.

- Aim at a control or the **short tab below its panel**. The brass theme
  marks each tab with a diamond that brightens under the pointer. Hold one
  grip, move your hand and rotate your wrist, then release to park it.
  The panel keeps its offset from the gripping hand, including wrist roll.
  The two striped handles beside the hotkeys move the entire layout.
  They also move the single page during setup.
- While holding an individual panel, **add the other grip** and spread
  or pinch to resize about its centre. Release the second grip to resume
  moving. Start both grips together or start in empty space to move the world.
- Release near the centre of a neighbouring edge to snap into alignment.
  The panels remain independently movable. SnapRange sets the capture
  radius in metres. Zero disables snapping. PanelGap sets the spacing.
- Layouts save on release beside the plugin config as
  `local.dow4vr.xr-stereo.dashboard.json`. **Hold B/Y or press F8** to
  recenter the table. Your dashboard layout stays saved.
- To restore the default dashboard in battle, aim at **RESET UI** beside
  **VR CONTROLS** and hold the trigger until the gold bar fills (2 seconds).
  Release early or aim away to cancel. If the roster is out of reach,
  recenter to bring the button to your home position for 12 seconds.
  ResetUISeconds, ResetHomeSeconds and ResetUIWidth are under Hud.
  RememberLayout=false skips disk saves and restores. WorldHud=false keeps
  parked panels at a fixed physical size. WorldHud=true attaches them to
  the battlefield during play. Saves always use seated coordinates.

The native 16:9 HUD supplies the controls. The laser maps each panel back
to the original game pixels. With FollowTips on, construction and production
tooltips follow the command panel, including the parts that extend above it
or to its left. The mod measures the game's visible tooltip frame on each
stereo pair and keeps its position relative to the buttons as you move,
turn or resize the panel. Other detected overlay tips appear beside the laser.
If neither lookup succeeds, CardTipLeft and CardTipBottom set the limits
of a fallback strip to the left of the commands. Other popups and alerts
can still cross seams. Under Hud, tune MapRight, MapTop,
HeaderBottom, ResourceRight, StripTop, CardLeft and CardTop. Dashboard=false
restores the previous detachable page. MovableHud=false keeps one fixed page.

### Head-facing trigger selection, 18 December 2026

Hold a trigger on the ground and drag. The first corner stays on the
press point and the opposite corner follows the laser. The edges line
up across and up in the view from your head toward the laser. Enclose
a squad centre or a living member's feet to select the squad. Hold the
opposite A/X when starting to add to the current group. Attack drags
and taps keep their existing controls.

The game still recognises the drag. On release, compare its selected
IDs to visible, selectable player squads projected into the last box
shown in both eyes. Member tests use the squad's floor height. Steep
slopes within a formation can affect a close edge. An invalid view or
unavailable squad service leaves the native behaviour in place.
Set Hud.HeadFacingSelection=false to compare with the old box.

### Game props on the controllers, 18 December 2026

Joe approved this intent on 18 December. You see a power fist on your left
hand and a bolt pistol on your right, sized to your controllers and following
them. The right laser leaves the pistol's muzzle and looks like the game's
laser sight. Its colours keep their meanings. Aiming, selecting and ordering
are unchanged. The props come from your own game install at runtime and are
untextured for now. If one can't be loaded, that hand shows only its laser.
The desktop view never shows them. Settings under Hands: HandModels=Off and
LaserStyle=Flat return to plain lasers. Fit, colour and laser width are live
settings. How it works: docs/CONTROLLER_MODELS_2026-12-18.md.
Done when both eye snapshots show both props and the beam from the muzzle,
the aim checks still pass, and Joe has judged scale and grip in the headset.

### World labels and box selection

WorldLabels puts squad icons, building health and requisition and power
capture rings above their targets in both eyes. The game controls which
bars appear and how much of a ring is filled. The source is the native
camera's play area. The outer HUD and lower controls stay intact.
The game supplies one flat image, so overlapping badges can merge and
unusual icon sizes can cross the crop. Disable WorldLabels to keep the
native page intact.

### Head-facing labels under test, 13 December 2026

Set LabelCone under Hud to 60 for full detail within 30 degrees of
headset forward. Over the next LabelFadeAngle degrees (20), tags
smoothly shrink to LabelPeripheralSize (0.55) and dim to
LabelPeripheralAlpha (0.42). Selected tags stay at full size.
LabelCone zero keeps the original appearance. Both eyes share the
same directions and world anchors. This uses head orientation.

### Live squad and point labels, 17 December 2026

The player profile enables ExtendedLabels. With LiveLabels on (default),
visible squads get a team-coloured health bar even when the flat view
loses the icon. A chevron stands in for missing art. The outer ring
shows point ownership. The inner arc shows your capture progress, or
another player's progress when the game displays it. Idle points without
icons use smaller rings. Selection and active captures stay prominent.

Both eyes use the same current game positions. LabelMinDetail and
LabelMinAlpha limit fading at the edges. SquadLift and PointLift set
fallback heights. IdleRingSize, PointArtSize and RingSegments control
ring detail. The player profile uses 16 segments. LiveLabels=false restores the old ExtendedLabels fallback,
which requires a visible overhead model. All options are under Hud.

For a scripted grab, panel roll .102 .105 .302 .105 holds the minimap
ray fixed and rotates the wrist 36 degrees. Compare mapUp before and
after release. Use attackDragging, attackBox and attackCandidates in
snapshots to distinguish a held A button from the native attack preview.
Check the selected squad and target after releasing before crediting an order.

### Battle viewpoint, 13 December 2026

The game has one RTS camera for the monitor, label source, native mouse
picking and audio listener. VR has two additional eyes. In battle the mod
asks the RTS camera to centre on the ground you look at, then subtracts
that camera move from the VR offset. It leaves depth, facing and the
game's distance mix to the native audio system. This moves the area you
hear without putting the listener at your ears. Visibility, fog of war
and each bar's own display rules still apply. A target outside the
monitor's capture area can still lack a label near the edge of the VR view.

Under Motion, ViewRadius is the horizontal distance in game units before
following (10 by default, zero disables). ViewInterval limits the frequency
of adjustments. A view into the sky has no ground target. The camera does
not chase gaze while interacting with panels, dragging or placing a
structure. ViewJumpDelay gives minimap and shortcut jumps time to settle.
Following also waits while A or X is down. Orders keep the ground point you pressed
on, not its screen pixel, so a camera pan between press and release
cannot move the order (2026-12-14).
BlockEdgeScroll suspends the game's desktop screen-edge scrolling during
VR battle input. Stick, grip and minimap travel remain available.

In construction mode the preview starts with a world ray projected to
the native mouse. An amber point can be behind the desktop HUD even if
you moved that panel in VR. FollowPlacement asks the game to centre that
point while you aim. PreviewRadius controls how far you must move to
retry an unreachable position. Wait for the game preview before placing.
The white dot is the raw hit. The beam and ground ring follow the native
building preview, green if the game allows placement and red otherwise.
Amber means the target is blocked or the preview has yet to catch up.
PreviewTolerance limits the difference between the raw laser and the
game's mouse pick for showing that marker. Set it to zero to disable.
The game still checks terrain, footprint, clearance and resources.

Hold the trigger on open ground and drag. Once the game shows its
selection box, a cyan outline follows the four ground corners. Release to
select. This uses the native selection camera, so the outline can look
trapezoidal from a different angle. It does not move with a parked page.
The game still decides which units are inside. The native thin outline
is hidden during that VR drag, including on the monitor. SelectionWidth
sets the line width relative to viewing distance, SelectionBorder sets
the dark rim and SelectionFill sets the tint. Set SelectionWidth to zero
to restore the original screen rectangle.

### Optional laser approach to soldier height

Point the right laser at open ground between the troops (left with PreferLeft).
Hold both grips and spread your hands. Release and repeat to keep zooming.
The camera approaches the spot. Pinch to go back up or press
F8 to reset. One grip still lets you pull the world closer, higher or lower.
This is a seated camera. No avatar or collision protection is added.

WorldScale starts at 50 game units per metre. MinRatio=0.024 and MaxRatio=4
give 1.2 to 200 units per metre, about 42 times to one quarter of the initial
apparent size. Existing configs retain their saved limits. GroundZoom uses
the laser target at each two-hand grab. At the close limit GroundEyeHeight
defaults to 1.65 m and GroundDistance to 4 m. A floor ray at the landing spot
sets the height when possible. Faces, props and uneven ground can affect
where you land. Very close troops may fade. GroundClearFocus suspends
the overhead depth of field for all cameras for fixed-pivot play and while
approaching in the legacy mode. For the old
behaviour use MinRatio=0.25, GroundZoom=false and F8.
WorldUpright defaults on. Tracking up follows world up. The starting
position and heading come from the native camera with no added height.
Look down to see the troops. WorldUpright=false restores the native tilt.
One grip moves the world vertically too. PanelDrop only moves the screen and
HUD. RenderScale=0.6 controls resolution independently of world size.

## Laser control groups and shortcuts, 13 December 2026

Five buttons above the battle HUD use the game's own control groups 1 to 5.

- **Tap to recall**, even with a building or another squad selected. Tapping an
  empty slot does nothing. Tap A/X on terrain to order the recalled group.
- **Hold to assign** with a selection. Release on the same button after the
  yellow line turns green (0.75 seconds by default). Only a hold can replace a group.
- The press belongs to the button until release. Moving off the button,
  switching buttons or losing tracking cancels it. The button itself sends no mouse press.

The bar follows the roster when moved or resized. Settings under Motion are GroupButtons,
GroupSize, GroupGap, GroupOffset and GroupHold. Group IDs go to the game's
`AssignSelectedEntitiesToGroup` and `SelectGroup` with append and keepSelection
off. The log compares the full group membership with the selected entity IDs.

For the default 16:9 panel, the centre button's test coordinates are
`panel hover 0.5 1.077 0.5 1.077`. Use `click` to press. The Y coordinate
above 1 reaches beyond the top of the HUD. Verify the hover border on both
eye captures with `tools/check_group_button.py <left.png> <right.png>`.

The shortcuts sit below the right end of the roster while the guide is closed.
**Army** asks the game's selection manager for all units. **Base** focuses
the local HQ. **Alert** follows the orange arrow to an attack notification
with a camera target. Grey means no target. The jump clears previous stick
travel but keeps the current scale and turn. For a scripted trigger, use
`panel army 0.5 0.5 0.5 0.5`, substituting `base` or `alert` as needed.
In Motion, set ShortcutWidth to zero to hide these buttons.

The active ray is cyan over UI, green on an available world point, amber
on blocked ground and grey on a miss. A yellow ripple means the mod sent
a right-click at that location. The game decides whether the order is valid.
GroundRing and OrderPulse control the marker size and pulse duration.

## 2026-12-12 motion prototype, build 27288060

Joe chose both hand lasers, trigger selection, explicit orders and grip navigation. Keep
mouse and keyboard as the fallback. Use the existing head-tracked stereo view.
The mouse input route stays inside Unity's Input System, using the game's own
mouse device and bindings. No desktop clicks or new keyboard shortcuts.

| Context | Gesture and reason | Integration | Evidence needed in solo Skirmish |
| --- | --- | --- | --- |
| Hover | Aim either laser without pulling. One cursor owns hover. | Intersect the full HUD panel, test UGUI hits first, feed pointer position continuously. | Resource, unit and command tooltips appear, change and clear. |
| HUD, minimap, menu | Trigger presses and holds primary even with units selected. | Route to the same pixel on the original overlay. | Command activates once, minimap pans, menu opens and closes with no order. |
| Battlefield | Trigger down, drag or tap, release to select. | Physics hit projected into the RTS camera, native left mouse through UnitSelectionInputMode. | Correct squad or building in the selection panel, box includes only expected units. |
| Orders | A/X sends right mouse in battle. Selection and group recall never change trigger behaviour. | Send a right click or held drag through Unity. Observe MainSelection separately. | Squad travels to successive points or a valid building rally marker changes. |
| Navigation | One grip drags the table. Spread both grips to enlarge or twist around the ground beneath you. | Inverse tracking transform shared by both eyes and both rays. Rebase on hand count change. | A landmark stays under the grab, including on release. No mouse press or drift. |

Local interop inspection found those selection, input and HUD members, plus the
Unity mouse state and overlay renderer list. The 10 December inventory found 13
overlay canvases. Scripted Skirmish input confirmed squad movement, group
assignment and recall, minimap pan and tooltip hover. See STATUS.md for limits.
See the setup screen above for the main menu. No complete native binding dump yet.
Keep native keyboard shortcuts and mouse wheel for actions outside this table.

## Running the prototype

Use only the isolated copy for testing. The new isolated config already has
these settings. For a new config, before launch set
`MotionControls = true` under `[Motion]` in the isolated BepInEx config
`local.dow4vr.xr-stereo.cfg`. Use `StereoPath = TwoCameras`,
`EyeCameraMode = Separate`, `FlatView = true`, `HeadPath = Off` and normal head
rotation. Disable the feature live to fall back to mouse and keyboard. Action
sets attach at session creation, so enabling from a cold start needs a restart.

Both lasers are tracked. Cyan owns hover, yellow indicates a held order, white is
the other valid pointer. Grey means no surface. Amber marks terrain outside
the desktop view or behind its HUD. Move a hand to take hover.
The first trigger owns a drag through release. PreferLeft resolves simultaneous
presses. Grip takes priority. Once a world drag starts, the laser goes through
dashboard panels. A ray miss or blocked pixel holds the last world point
until the ray returns or the button releases. UI presses stay on the UI.
Focus loss, tracking loss, missing HUD frame
or context switch release output and require neutral input before another press.
F8 resets the table. FollowGrab asks the native RTS camera to focus on the new
centre when the last grip releases. On an amber press FollowPointer asks
the desktop camera to centre the target and compensates for the camera move
in VR. A press can continue on the next frame only while held on clear
ground with the same selection. If it stays amber, move the table and
try again. Neither a blocked pixel nor a miss receives a mouse press.
SurfaceHeight and SurfaceRange limit terrain picks to absolute elevations
up to 50 and distances up to 300 game units. MinDotRatio keeps the marker
visible at a distance. Native ability targeting modes,
custom UI raycasters and screen-space markers need separate checks.

The panel uses the previous completed frame of the overlay at the screen aspect.
Initial values are 1.5 m wide, 1.2 m away and 5 cm below gaze. Both eyes use
the same panel and aim coordinates. PanelWidth, PanelDistance, PanelDrop,
Press, Release, HoverMotion, MinSpan, MinRatio, MaxRatio, FollowGrab, PreferLeft,
LaserRadius and DotRadius reload live. The controller suggestions cover Touch,
Index, Vive and Microsoft motion profiles. Test physical bindings and seated
comfort in the headset after the automated checks.

## Scripted menu route

Use HeadPath=Hold in the isolated solo test. Wait for the title prompt.
Set HandProbe to `panel click x y x y` with ProbeFrames=10 and the following
normalised positions on the 16:9 layout of build 27288060. Check each result
before advancing. Switch click to hover to capture the beam.

| Target | x | y | Expected result |
| --- | --- | --- | --- |
| Press any key, off the panel | .500 | 1.35 | Home tabs with click or confirm |
| Skirmish | .208 | .939 | Map list, Cinder's Pit selected |
| Select Map | .258 | .244 | Match settings |
| Player faction | .680 | .622 | Faction list |
| Necrons | .653 | .477 | Player portrait and faction change |
| Restore Space Marines after reopening | .650 | .575 | Original player slot |
| AI slot | .828 | .558 | Difficulty choices |
| Easy AI | .848 | .458 | Slot reads Easy AI |
| Start Match | .933 | .063 | Loading art, then tabletop with no selection |

Replay the noisy AI faction click with `panel drag 0.72224 0.55009 0.6981 0.5381`.
Compare the open list against a steady click. Test recenter with
`panel reset 0.5 1.4 0.5 1.4` and enough ProbeFrames to hold beyond one second.
In battle use HeadPitch=-38 to look down. From the initial camera, select the
Infiltrators and try `world click 0.89 0.16 0.89 0.16` to exercise the desktop
HUD obstruction. Confirm the destination and selection in the game.

The menu source hud.png is a raw D3D11 copy with inverted rows. Compare
the displayed panel in each eye against the desktop. Use a near box on
the laser and a far box on the flat menu to check stereo order. The
battlefield needs the usual multi-depth checks.

## Reproducible checks

```powershell
dotnet run --project tests/MotionTests
dotnet run --project tests/HudPartsTests
dotnet build src/XrStereo/XrStereo.csproj -c Release '-p:BepInExDir=<VR game copy>/BepInEx'
```

1. Under the game lease, save the original isolated config, apply the settings
   above and launch into solo Skirmish per AGENTS.md. Keep the test window and
   OpenXR session focused. Use the normal eye checks with rejection and freshness.
2. In battle set HeadPath=Hold. Set HandProbe to a single request in the live
   Diagnostics settings. Use `panel hover 0.5 0.9 0.5 0.9` with coordinates
   replaced by a known HUD button from the current flat capture. Coordinates
   run from bottom left to top right in fractions of the client size.
   `world drag 0.4 0.4 0.6 0.6` aims through native viewport terrain points.
   `world click 0.5 0.5 0.5 0.5` taps that point. `panel grab 0.5 0.5 0.6 0.6`
   tests adding a grip, spreading and turning, then releasing each hand.
   Set FixedPivot=false for the old automatic approach. To zoom at a native viewport point use `world spread x y 0.055 0.41`.
   The last two values are initial and final half-spans in metres. Repeat
   after re-aiming with 0.054 and 0.42 to reach the closest limit.
   In snapshot.json check level=1 and unitsPerMetre=1.2. A scripted
   freshness sweep retains the zoom so it tests the same viewpoint.
   Clear the request between identical runs. Each of the four phases lasts
   ProbeFrames frames. Increase that value to capture a delayed tooltip.
   To test the default motion settings, compare motion.eye before and
   after `world sticks 0.82 0.5 0 0`, then `world sticks 0 0 0.8 0`. The first
   changes X/Z and the second lowers Y. A spread or twist should leave the
   coordinates unchanged with a stationary native camera. Move the minimap
   with `panel dock 0.102 0.105 0.355 0.255`, then aim at its original UV
   `panel click 0.114 0.081 0.114 0.081` and verify a camera pan.
3. Compare the native window with hud.png and both eye PNGs from xr-snapshot.
   Check snapshot.json for input, pointer surface, button, scale and observed
   main selection. Compare a known empty click with a squad and a building.
   Verify movement or rally marker changes after two world confirm actions,
   then make sure a trigger selects again. Test the minimap, pause,
   interrupted drag and resuming with a held trigger. Compare the same landmark
   before and after grip release. Read requests and observations separately.
4. Clear HandProbe, restore HeadPath=Off and the original config, exit the
   isolated copy, remove the detached plugin and release the game lease.

The native API candidates were checked in the local interop for build 27209568.
References for the bindings and overlay are the [Khronos OpenXR header](https://raw.githubusercontent.com/KhronosGroup/OpenXR-SDK/main/include/openxr/openxr.h)
and [Unity overlay renderer list](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Rendering.ScriptableRenderContext.CreateUIOverlayRendererList.html).
