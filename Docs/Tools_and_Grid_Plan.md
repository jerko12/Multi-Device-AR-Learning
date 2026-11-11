# CircuitAR: tools, grid and level system (plan)

Status: **built** (10 Nov 2026). The open questions below were answered with the recommended defaults; all of them can be switched in the researcher panel or the content assets. See `Assets/CircuitAR/README.md` for how to use and extend it.

---

## 1. The idea in one paragraph

A small grid (for example 8 × 6 cells of 5 cm, about 40 × 30 cm, which matches the 40 cm calibration marks) lies on the real table.
**Inputs** sit on the left edge and **outputs** on the right edge. Every output has an **expectation**: a voltage (e.g. 3 V) and
a behaviour over time (e.g. "follows input A", "always the opposite of A", "toggles every time A turns on").
Each student has **one tool** that can place only certain tiles. Power flows through the grid **tick by tick**, like redstone:
every tick a signal moves one cell further. The level is solved when all outputs meet their expectation for a few full cycles in a row.

## 2. Is the tick-based (redstone-like) approach smart? Yes, with three safeguards

**Why it is a good fit for the research**
- **You can see power travel.** Students can point and say "it reaches here, then the NOT flips it", which is exactly the explaining you want for RQ2.
- **Memory and timing come for free.** Toggles, delays and clocks only make sense when the simulation has time in it.
- **It's deterministic.** The same board always behaves the same, so it's easy to sync over the network, log and replay.

**Risks, and how the design handles them**
| Risk | Safeguard |
|---|---|
| Short glitches while signals are still on their way (e.g. a NOT outputs for 2 ticks before its input arrives) feel unfair | Outputs are **only checked at the end of each input phase** (a "settle window"), never during the transition |
| Too fast to follow | Slow default tick (4 per second), plus **Pause / Step one tick / Speed** controls |
| Building a toggle out of loose gates is very hard (even in Minecraft) | A ready-made **Toggle** tile in the Logic tool; students combine it, they don't have to invent it |

**How I read "the input is on, on a tick basis"**: every input has a **pattern** that the level defines,
for example *on for 8 ticks, off for 8 ticks, repeat* (a clock). Nobody flips inputs by hand. The pattern makes the circuit "move",
so a toggle output can be tested. (See open question 1.)

## 3. The signal model (simple steps)

- A signal is a **voltage level in 1.5 V steps**: 0, 1.5, 3, 4.5, 6 V. Stored as an integer `level` (0–4); 1.5 V per step is a setting.
- **On/off** for logic: level > 0 is *on*.
- Signals move **one cell per tick** along connected tiles. Every tile reads its neighbours' values from the *previous* tick
  (double buffered), so the order tiles are processed in never matters.
- **Outputs need an exact voltage.** If it's too low, the lamp stays dim. If it's too high, the lamp shows "overloaded" (it is shown, not destroyed).
  That is where voltage knowledge matters.

## 4. The tools

Each tool is held by one student. **Only the owner of a tool can place, rotate or remove its tiles** (a design element that can be switched off).
Every placed tile shows the colour of the student who placed it.

### 4.1 Wiring tool: *"connects things"*
| Tile | Behaviour |
|---|---|
| **Wire** | Carries the level unchanged to connected neighbours, 1 tick per cell. Drawn by **dragging** over cells; it connects to neighbours automatically |
| **Crossing** | Two wires cross without connecting (horizontal and vertical stay separate) |
| **Splitter** *(optional)* | One in, two or three out, so one signal can feed several places |

Actions: drag to draw, point and press to remove a segment.

### 4.2 Power tool: *"decides how strong"*
| Tile | Behaviour |
|---|---|
| **Battery cell** | Directional. Output = input + 1 step (+1.5 V). Two in a row give +3 V. A battery only adds to a signal that is **on** (it boosts, it doesn't create power), so logic still decides *when* |
| **Resistor** | Directional. Output = input − 1 step (never below 0) |
| **Fuse / limiter** *(optional, later)* | Caps a signal at N steps |

Actions: place, rotate (sets the direction).

### 4.3 Logic tool: *"decides when"*
All logic tiles output a **fixed 1 step (1.5 V)** when on, whatever the input voltage. A deliberate interdependence:
logic makes the behaviour right, and the Power student has to bring it back up to the voltage the output needs.

| Tile | Behaviour |
|---|---|
| **NOT** | Output on when input is off (and the other way round) |
| **AND** / **OR** | Two inputs (sides), one output |
| **Toggle** (memory) | Flips its output every time its input goes **off → on** (rising edge) |
| **Delay** | Passes the signal on N ticks later (1–4, set by tapping it). Useful for timing |

Actions: place, rotate, configure (e.g. the delay length).

### 4.4 Probe tool: *"knows what is happening"* (multimeter + clock)
| Function | Behaviour |
|---|---|
| **Measure** | Point at any cell: shows its voltage and a short history graph |
| **Predict** | Before a run, everyone enters their prediction for each output (for example "O3: 3 V, flips"). Keeps the predict-before-measure design element |
| **Run control** | Play / Pause / Step one tick / Reset. *Optional design element:* only the Probe student controls time, so the others have to ask for "run it" |
| **Test** | Starts an official check run. The result goes in the log |

### 4.5 Who gets which tool
Set per group size in a `ToolSetup` asset (no code changes needed):

| Students | Seat 1 | Seat 2 | Seat 3 | Seat 4 |
|---|---|---|---|---|
| 4 | Wiring | Power | Logic | Probe |
| 3 | Wiring | Power + Probe | Logic | — |
| 2 | Wiring + Power | Logic + Probe | — | — |

## 5. Interaction (controllers)

- **Pointing:** a short ray from the controller tip snaps to the cell it points at. A **ghost tile** in your colour shows what will happen.
- **Trigger:** place or apply. **Hold the trigger and drag** to draw wires.
- **Grip + trigger** (or the B button): remove your own tile.
- **Thumbstick left/right:** rotate the ghost tile before placing.
- **Tile palette:** a small menu on the **left wrist** with only *your* tool's tiles, each with a count ("NOT ×1").
- **Feedback:** a short haptic pulse on success. On refusal, a short buzz plus text, e.g. *"That's Logic's tile. Ask P3."*

## 6. On the board (design)

- **Signals glow:** brightness and thickness scale with the voltage level, and pulses travel along wires every tick.
  You can read voltage without a number.
- **Output lamps** show *target vs actual*: a ring for the target voltage, the fill for the actual.
  Below each output, a small **timeline** shows the expected pattern next to the actual pattern for the last cycles. This is the main tool for reasoning about mismatches (RQ3).
- **Input markers** show their pattern as a small timeline, with the current tick highlighted.
- **Inventory scarcity:** each level gives a limited number of each tile, which pushes students to plan together instead of spamming.
- **Run status bar:** tick counter, *Running / Paused*, and "Cycle 2/3 correct".

## 7. Your example as a level

**Level 4: "Flip it"**
- Input **A**: 1.5 V, pattern *on 8 ticks, off 8 ticks*.
- Output **O1**: 3 V, rule *Follow A*.
- Output **O2**: 3 V, rule *Invert A* (always the opposite).
- Output **O3**: 3 V, rule *Toggle on rising edge of A* (changes every time A/O1 turns on).
- Inventory: Wire ×30, Battery ×3, NOT ×1, Toggle ×1.
- Solved when all three outputs are correct for **2 full cycles in a row**.

Intended solution: **Wiring** splits A into three paths. **Logic** puts a NOT on path 2 and a Toggle on path 3.
Those output 1.5 V, so **Power** adds a battery to each path to reach 3 V. **Probe** checks timing and voltages and decides when to test.
Every tool is needed, which is the point of jigsaw.

**Possible level sequence** (each level adds one idea):
1. *Connect*: one wire from A to O1 (learn the controls).
2. *Stronger*: O1 needs 3 V, so you need batteries.
3. *Opposite*: NOT gate.
4. *Flip it*: your example.
5. *Both*: AND/OR with two inputs.
6. *Timing*: two outputs that have to change at different times (Delay).

## 8. Making it easy for you to extend

Everything is **data first**. You add content by creating assets, and only new behaviour needs code.

| You want to… | You do |
|---|---|
| Add a new tile | Write one small class `MyTile : TileDefinition` with a `Tick()` method (about 10–20 lines), create the asset, drag it into a tool's list |
| Change what a tool can do | Edit the `ToolDefinition` asset: tiles list, abilities (place / remove / rotate / configure / probe / run control), colour, icon |
| Change who holds which tool | Edit the `ToolSetup` asset |
| Make a level | Create a `LevelDefinition` asset. A **custom inspector with a clickable grid** lets you paint blocked cells and drag inputs and outputs onto the edges; set inventory, patterns and output rules |
| Add a new output rule | Write one small class `MyRule : ExpectationRule` with `Expected(tick, history)`, which then appears in a dropdown in the level inspector |
| Turn a design element on/off | Toggles on a `SessionRules` asset (and in the researcher panel): owner-only removal, predict before run, only Probe controls time, inventory limits |

### Code structure

```
Assets/CircuitAR/
  Scripts/Grid/Simulation/   Pure C#, no Unity objects: GridSimulation, CellState, tick logic   ← unit tested
  Scripts/Grid/Content/      TileDefinition (+ Wire, Battery, Not, Toggle, …), ToolDefinition, ToolSetup
  Scripts/Grid/Levels/       LevelDefinition, InputPattern, ExpectationRule (+ Follow, Invert, Toggle, Constant, And, Or), LevelChecker
  Scripts/Grid/Network/      BoardState (NetworkList of placed tiles, place/remove/rotate RPCs, permission checks), SimulationRunner (server ticks, syncs values)
  Scripts/Grid/View/         BoardView, TileView, SignalView (glow/pulses), OutputView (lamp + timeline), InputView
  Scripts/Grid/Interaction/  ToolController (ray → cell, ghost, place/drag), ToolPalette (wrist menu), ProbeController
  Editor/                    LevelDefinitionEditor (grid painter), tile/tool creation helpers
  Content/Tiles, Content/Tools, Content/Levels    ← your assets
```

### Networking (built on what's already there)
- **The server owns the board and runs the simulation.** Clients send requests ("place NOT at 3,2, rotation 90"),
  and the server checks the tool, inventory and the cell, applies the change and logs it, or refuses and tells the student why.
- Placed tiles sync as a `NetworkList<PlacedTile>` (x, y, tileId, rotation, config, placedBySeat).
- Each tick the server sends one byte per cell with the signal level: 48 cells × 4 ticks/s, which is negligible traffic.
- Tile visuals and glow are built locally from the synced data, so every headset shows the same thing.
- This **replaces the placeholder `SharedCircuit`** and the hard-coded `StudentTool` enum (tools become assets).

### Logging (RQ1 / RQ3)
Every place, remove, rotate, refusal ("tried another tool's tile"), prediction, run/pause/step, test run and its result,
plus "level solved", all with P-code and tool, in the existing CSV. That gives participation per student, and a trace of
*think → predict → test* versus *try → try → try*.

## 9. Build order (proposal, fits weeks 1–2)

1. Simulation core plus unit tests (wire, battery, NOT, toggle, your example level solved in a test).
2. Content assets: TileDefinition, ToolDefinition, ToolSetup, LevelDefinition plus the grid-painter inspector.
3. Networked board: place/remove/rotate with permissions, inventory and logging; the server ticks and syncs.
4. Board visuals: tiles, signal glow, output lamps and timelines.
5. Controller interaction: ray to cell, ghost, drag-wiring, wrist palette, haptics.
6. Probe tool: measure, predict, run control, test.
7. Levels 1–4 as assets, researcher panel: level select, tick speed, design-element toggles.

## 10. Open questions for you

1. **Inputs:** is "each input follows a level-defined pattern (e.g. on 8, off 8)" what you meant? Or should a student/tool be able to switch an input too?
2. **Toggle:** is a ready-made Toggle tile OK? Or do you want students to *build* the toggle from smaller gates (much harder, very redstone)?
3. **Removing tiles:** should only the owner be able to remove their tiles (forces asking), or anyone?
4. **Logic output at 1.5 V** (so Power must boost after logic): do you like that dependency, or should logic pass on the input voltage?
