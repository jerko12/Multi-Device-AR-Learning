# Circuit Co-op AR (UX0741 prototype)

2–4 students, each in a Meta Quest 3 with passthrough, each place **their own copy of one shared circuit board**.
They must reach a target voltage at the output (right) from the input (left). Every round the tools are dealt at random,
so nobody can solve a puzzle alone. The researcher laptop hosts the session, shows the board from above and writes the log.

Built from *Circuit Co-op AR — Design Document* (10 Nov 2026).

## Making the builds
Menu **CircuitAR → Build**:

| Item | Result |
|---|---|
| Windows (researcher laptop) | `Builds/Windows/CircuitCoopAR.exe` |
| Quest (Android APK) | `Builds/Quest/CircuitCoopAR.apk` |
| Both | Quest first, then Windows, so the Editor ends on Windows again |
| Install APK on connected Quests | installs the APK on every headset connected by USB |

Both builds contain the same scene; the app picks its role from the device (Android = student, Windows = researcher).
The first Quest build switches the Editor to Android and re-imports everything, which takes a while. Later builds are quick.

Headsets need **developer mode** (Meta Horizon phone app → your headset → Developer mode) and, on first USB connection,
"Allow USB debugging" answered inside the headset. The app then appears under *Library → Unknown sources*.

After you change code or `GameConfig`, rebuild **both**: laptop and headsets must run the same version.

## Running a session
1. Laptop: Windows **Mobile hotspot** on. The Quests join that Wi-Fi.
2. Start the researcher build (or press Play in the Editor). Allow it through Windows Firewall the first time.
   **Headsets don't find the laptop?** The laptop panel says whether any headset has reached it, and the headset's
   tool shelf shows its own address while it is not connected. Windows Firewall **blocks the Unity Editor on Public networks** (an inbound
   Block rule that Unity creates), so on a Public Wi-Fi only the Windows build can host. Either host with the build,
   or set the Wi-Fi to Private and allow the Editor there. If discovery fails, the headset tries 192.168.137.1,
   which only exists while the laptop runs Mobile Hotspot.
3. Start the app on the Quests. They find the laptop by themselves. Each student pinches the board, puts it where they like and presses **Pin**.
   **Move** unpins it again (move mode) at any time, also in the lobby.
4. Laptop panel: set the group code → *Set + new log*, then **Start session**. A short note points at the tool shelf
   at the front of each board, and the sign above the board asks **READY FOR THE DEMO?** with each player's thumbs-up
   (the TEST button reads **READY**). The demo starts when everyone gave a thumbs-up (or pressed READY); the laptop has a
   *Start demo* button if someone is stuck. The sign then reads **THE DEMO HAS STARTED: JUST WATCH** for a few seconds,
   with a chime. The board shows each tool in a short animated demo. Each explanation appears on a
   bar next to the part it is about (and on the goal panel) and stays up for its reading time
   (`GameConfig → readingSecondsBase + readingSecondsPerChar` per character). After each tool the TEST
   button reads **NEXT**: the next tool starts when everyone pressed it (or gave a thumbs-up); the laptop has a
   *Next demo* button if someone is stuck. After the last tool, a thumbs-up from everyone starts the **practice**
   (or puzzle 1 directly when `GameConfig → practiceAfterDemo` / the panel option is off).
   **Practice**: puzzle 1's tools are dealt now, and each player gets a private board (only they see it) with one
   short task per tool they hold: wire = close the loop, cell = place it and poke the flip icon, resistor = place it
   and poke it once, switch = poke it closed, voltmeter = place it across the output, ammeter = place it in the + path
   (it shows the current), diode = place it in the + path and poke its flip icon (it blocks, the lamp goes out). A ghost shows where the part
   goes, a caption says what to do, and the see-through hand shows the gesture (again after
   `practiceHandRepeatSeconds` without progress). The battery and lamp follow the private circuit. Undo works within
   a step; the setup parts cannot be removed. The sign above the board says which tool you are on and shows each
   player as busy or done. Puzzle 1 starts, with the same tools, when everyone is done; the laptop has a
   *Skip practice* button. If someone joins or leaves during the practice, puzzle 1's tools are dealt again and
   everyone starts over with their new tools.
   During the whole demo a **DEMO: JUST WATCH** sign stands above the far edge of each board, and tap badges, flip icons,
   dot rings and hover tips are hidden, so nothing invites a touch. While the demo waits for everyone, the sign shows each
   player's thumbs-up (raised and in their colour = ready, grey = waiting), and a player's own thumbs-up gets a short
   "Thumbs-up seen" note.
5. After the session: *Open log folder*, copy the CSV to your encrypted OneDrive and delete the local copy.

Nothing leaves the local network. No accounts, no cloud, no room scan, no anchors. Only board coordinates are synced.

## Controls
| Action | Hands | Controllers | Mouse (Editor test) |
|---|---|---|---|
| Move the board (move mode: before Pin, or after **Move**) | pinch on or near it (10 cm around the edge, the shelf included), or pinch while the finger ray points at it; a short pinch dropout does not let go | grip (touching it, or with the ray) | – (fixed) |
| Pick a part | pinch it on the tool shelf (front of your board) | grip on it, or point the ray at it and grip | click it |
| Place a part | let go near a snap point: a ghost shows where it lands, with a pulsing outline and rings on its two dots in your colour, and a thin line from the part in your hand down to it | let go | let go |
| Draw a wire | poke a dot with your fingertip, slide, lift over another dot (start dot gets a ring in your colour; line and target ring turn green when lifting would place it) | trigger on a dot, drag, let go | drag |
| Adjust (resistor value, switch) | poke the part (parts you can tap carry a small round badge; hovering shows e.g. "Poke for 220 Ω") | trigger click on it | click it |
| Turn a cell round | poke the round teal **flip icon** in front of the cell (poking the cell itself works too) | trigger on the flip icon | click it |
| Move a voltmeter probe | pinch the probe, drag to another point | grip, drag | drag |
| Remove a part or wire | pinch it anywhere along it (an outline shows what you'll grab), drop it off the board or back on the shelf (once it is off the board it says "Let go to remove it"); let go above the board and it goes back (a wire then says "Take it off the board to remove it") | grip it, drop it off | drag it off |
| Show the electricity (Flow, only for you) | poke **Flow** | trigger on **Flow** | – (laptop: panel switch) |
| Point (dot + outline for everyone) | point a finger near the board | controller ray | mouse |
| Ping ("look here": rings + marker + sound on every board, 1.5 s) | point at the spot with your index finger (the short hand ray shows), then pinch | B / Y where the ray hits | right click |
| Test circuit | thumbs-up, or poke **TEST** | A / X, or trigger on **TEST** | T, or click |
| Undo / Pin / Guide | poke the button | trigger on it | click |

The **tool shelf** runs along the front edge of your own board: "You are Blue", the tools you hold this round, and hint
cards (just left of it, only for you). During the tool demo it shows every tool greyed out as a preview. Only the
researcher can pause (laptop panel). The goal panel explains the Flow dot colours while Flow is on.
Tapping a resistor, cell or switch on its body always adjusts it, even where someone else's wire ends next to it.
The first time a player places a resistor, cell or switch, a see-through hand taps it once and a note says what a tap does
(once per part type per player; logged as `tap_tip`).

**Demo hand**: in the tutorial a see-through hand performs every step before it happens (touch a dot and draw for a wire,
pinch from the shelf and let go for a part, tap to adjust, pinch and drop off the board to remove). Players on controllers
see a controller with the trigger or grip lighting up instead. Each caption shows while the hand moves.

**Tool guide** (left of the board): each page is short, one gesture (*Do*) and its result (*Result*), plus one shared line on
placing and removing. The mini board on the page loops the tool's demo with the same see-through hand (larger there), so the
gesture is shown, not only told. The guide lights up (amber frame, note above it, `GameConfig → guidePointerText`) when a player
finishes the practice and again when puzzle 1 starts, so everyone knows it is there; the practice's last caption also points to it.

**How to use** (tool guide page → amber button): replays that tool's demo, with the hand, on your own board. Only you see it;
the shared circuit is hidden meanwhile and comes back unchanged. Thumbs-up (A / X, T) returns to the board; a new round ends it.
A ring on the board shows which dot a touch will pick; with hands, a lift uses the dot you were on 0.1 s earlier.
Touch-drawing is forgiving (after the 4 Dec test): the line survives a short loss of hand tracking (0.4 s) and small upward
wobbles; it ends only when the fingertip rises 4.5 cm for 0.08 s. Lifting a little beside a dot still snaps to it; lifting far
from every dot keeps the line for 0.6 s so you can put the finger back down. A pinch while drawing, or within 0.4 s after,
is ignored, so a misread pointing finger cannot cancel the line or grab an existing wire.
A hand pinch never draws wires: it only grabs parts and wires (to move parts or throw them away). Buttons accept one press per 0.6 s.
**Poke or pinch** (after the Quest test of 6 Dec): the hand counts as poking when the index finger is out, its tip is near the
board and the thumb is at least 1.2 cm higher than the fingertip. In that posture a thumb resting close to the index finger no
longer blocks anything: the dot ring shows, a touch starts a wire, taps and buttons work, and a "pinch" with the fingertip at a dot
(or during a tap) is ignored. A real pinch, with both fingertips level on a part or along a wire, still grabs it to move or remove
it. The input debug line shows `L poke` / `R poke` or `pinch-aim` per hand.

**Input debug line**: while `GameConfig → Show Input Debug` is on, each headset shows a line in front of its board with what the
app sees (`L ctrl(IS) trig`, `R hand pinch`, `none`...). Turn it off before the real sessions.

## What is where
| Folder | What |
|---|---|
| `Content/GameConfig.asset` | **Everything you may want to tune**: puzzles, targets, tolerance, milestones, hints, the deal, guide pages, tool demos, timing, player colours |
| `Scripts/Core` | No Unity networking: `Circuit` (parts, grid, placement rules), `Solver` (node-voltage solver, 28 nodes), `Dealer` (the five dealing rules) |
| `Scripts/Net` | `BoardState` (shared parts, requests, undo, pointer relay), `GameFlow` (tutorial → 3 puzzles, votes, test, milestones, hints, pause), `SessionManager` (seats, tools) |
| `Scripts/View` | Board, parts, readouts, goal panel, seat markers, pointer dots, tool guide. All built from code: no art to import |
| `Scripts/Interaction` | `HandInput` (hands + controllers + mouse as one input), `PlayerInteraction`, `BoardPlacement` (the tool shelf is `View/ToolShelf`) |
| `Scripts/Research` | `InteractionLog` (CSV), `ResearcherPanel` (laptop view) |
| `Editor` | `CircuitAR → Build Main Scene` regenerates scene + materials (keeps your GameConfig) |
| `Tests/EditMode` | Solver against the document's example solutions, placement rules, dealing rules, demo validity |

## The log (one CSV per group, on the laptop only)
`utc_time, t_seconds, group, puzzle, player, action, tool, position, value`. Players are `P1`–`P4` only; positions are grid cells (`B3-C3`).

| For | Rows |
|---|---|
| Actions per player per puzzle | `place`, `move`, `adjust`, `remove`, `undo` |
| Requests for help | `ask` (tried a tool they don't hold; `value` = who holds it) |
| Pointing time | `point` (`position` = last target, `value` = seconds) |
| Pings | `ping` (`position` = the part or snap point it landed on, or `board`) |
| Handover | `;handover_from=P2` in `value`: acted on a part another player pointed at or pinged in the last 10 s |
| Time to solve, failed tests | `puzzle_start`, `test_start`, `test_fail` (reason: `short`, `open_loop`, `out_of_range`, `switch_not_in_loop`, `current_not_measured`, `current_too_high`, `current_not_measured_and_too_high`), `test_pass`, `milestone`. In a puzzle with a current limit, `test_fail` and `test_pass` add `battery_ma` |
| Trial and error (RQ3) | `test_start` value: `since_change` = seconds since the last circuit change (pauses included), `changes` = changes since the previous test |
| Flow use | `flow_on`, `flow_off` per player |
| Tutorial | `tutorial_start`, `tray_intro_end` (everyone gave a thumbs-up, demos start; `value` = `everyone` or `researcher`), `vote` (NEXT pressed), `demo_next` (`everyone` or `researcher`) |
| Practice | `practice_start` and `deal` (laptop), `practice_begin` (`value` = the player's tools), `practice_step` (`tool`; `value` = place or adjust;seconds), `practice_done` (`value` = seconds in total), `practice_skip` (laptop), `puzzle_start` with `kept_practice_deal` |
| Board placement | `board_pinned` / `board_unpinned`, `board_grab` (`value` = pinch, pinch_far or grip) |
| Tool guide use | `guide_open` (`tool`, `value` = tap / drop), `guide_highlight` (`value` = practice_done or puzzle_1), `howto_start` / `howto_end` (`value` = thumbs_up or new_round; seconds), `tap_tip` (first-placement tip shown) |
| Other | `deal`, `redeal`, `vote`, `hint_shown`, `pause`, `resume`, `join`, `leave`, `board_pinned`, `denied` |

## Choices that differ from, or fill gaps in, the design document
- **XR stack**: Unity XR Interaction Toolkit rig + OpenXR + XR Hands instead of Meta's SDKs. Hands and controllers are read by `HandInput`.
- **Tutorial**: the board itself demonstrates each tool with a short animation and a see-through hand showing the gesture (same demos loop on the tool guide's mini board, and play on your own board via *How to use*). The wire demo closes the loop, points out the moving Flow dots (out of the battery's +, through the lamp, back to −), then removes a wire so the dots stop.
- **Grid labels**: letters A–F along the front edge and numbers 1–4 on both sides (just above each row's line, clear of the wires from the battery and lamp), so players can say "put it on C3". Row 1 is the far row, as in the logs.
- **Wires** may span any two points and connect to every snap point they pass over, so another wire can join a long wire in the middle. Resistor, battery, switch, ammeter and diode sit between neighbouring points. One part per stretch (a wire cannot run over a resistor); a voltmeter may sit across a part.
- **Battery**: the shelf holds a 1.5 V and a 3 V cell; poking its flip icon turns it round. **Resistor** starts at 100 Ω; tapping cycles 100 / 220 / 470 / 1 k.
- **Flow** (replaces the voltage lens): a personal button. Dots run along the wires in the direction of the current; on the way in their colour shows the voltage there against the target (black at 0 V, faint green when too low, green when right, red when too high), on the way back they are blue. The dots also run up through the battery (− to +) and down through the lamp, so a closed loop shows as one ring. Flow is **on by default** (`GameConfig → flowOnAtStart`): on at app start and again whenever a session leaves the lobby; the button still turns it off per player.
- **Input and output**: the board's input is a battery between IN+ and IN−, a round cell like the battery tool (white + end, its voltage printed on it); the output is a lamp
  between OUT+ and OUT−, with the reading, target and difference on its plate. The lamp is dark while the loop is open, starts to
  glow at `GameConfig → lampGlowStart` of the target, gets brighter towards the target range and is fully lit in range. Above the
  range it turns red, pulses and shows a "!" (with "too high" in the text). In the tool demo (no target) it glows with the output.
  The lamp replaces the old side gauge.
- **Seven tools, three puzzles for four players** (puzzles 1 and 2 need four tools, plus the switch as an extra; puzzle 3 needs five):
  1. *Power up*: 1.5 V in, 3.8 V ±0.2 out. Battery cells, wire, **diode**, voltmeter. Cells only give steps of 1.5 V, so
     the diode's 0.7 V is needed (1.5 + 3 − 0.7). A cell or the diode the wrong way round is the useful mistake.
  2. *Drop it*: 9 V in, 6 V ±0.2 out, and at most 5 mA from the battery (`PuzzleConfig → maxMilliamps`), measured by
     an **ammeter** that carries all of the battery's current. Resistors, wire, ammeter, voltmeter. The 5 mA rules out
     470 Ω over 1 kΩ (6.1 mA): 1 kΩ over 2 × 1 kΩ (3 mA) passes. A failed test on the current says so on the goal panel, one box per problem (the ammeter sees only part of the
     current; the current is over the limit), so a group that has both does not fix one and fail again on the other.
  3. *Mixed*: unchanged (3 V in, 4 V out through a closed switch; wire, resistors, cells, switch, voltmeter).
  The voltmeter is the softest of the four roles: Flow and the lamp already show when the output is in range.
- **Ammeter** sits in the loop like a piece of wire (no resistance) and shows the current through it: mA, or µA when only
  the lamp's tiny current passes. Nothing to poke.
- **Diode** lets current through one way only (the triangle on top points that way; the white band is the end where the
  current comes out) and takes 0.7 V. Poke its flip icon to turn it round. Turned round it blocks: no loop, and the
  lamp plate says "A diode blocks". The solver models it as on (0.7 V + 0.5 Ω) or off, and repeats until the states agree.
- **Voltmeter** always shows a positive reading: its + marking (light probe) moves to whichever probe touches the higher voltage, so how it was placed never makes a correct circuit read negative.
- **Output** is measured across 1 MΩ, so the divider reads 6.00 V. "Closed loop" = a path from IN+ through the output back to IN−.
- **Haptics** (controllers only): one pattern per kind of action (select, grab, place, remove, press, warning, success, notify), tunable in `GameConfig → Controller haptics`.
- **APK permissions**: microphone, Bluetooth, room scene, anchors, colocation and billing come from the template's packages and unused Meta features; `Editor/AndroidPermissionFilter.cs` removes them at build time. Check with `aapt dump permissions`.
- **Thumbs-up** is reset when the circuit changes, so a vote is always for the circuit as it is.
- **Removal** is owner-only by default; the laptop panel has a switch for "anyone can remove".
- **Font**: TextMesh Pro's default sans-serif. To use Inter, make a TMP font asset and assign it on `Circuit Board → Visual Kit`.

## Testing without headsets
- **Unit tests**: *Window → General → Test Runner → EditMode → CircuitAR.Tests.EditMode*.
- **Multiplayer**: *Window → Multiplayer → Multiplayer Play Mode*. The Editor is the researcher; virtual players are students with the mouse.
- A standalone build runs as a student with `-role student`.

## Not yet checked on a headset
Passthrough, hand-gesture thresholds (pinch, poke, thumbs-up), text sizes, the shelf's reach and the board's start position were written without a
Quest in the loop. Expect to tune numbers in `HandInput`, `PlayerInteraction` and `BoardPlacement` after the first try.
