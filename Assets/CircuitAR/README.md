# CircuitAR: cooperative multi-headset AR circuit puzzle (UX0741 prototype)

2–4 students, each with a Meta Quest 3 and a different **tool**, build a circuit together on a **grid** that lies on a real table.
Power flows **tick by tick** (like redstone). Every output lamp needs the right **voltage** and the right **behaviour over time**.
The researcher laptop hosts the session, shows everything, and writes the logs.

Design rationale and the full plan: `Docs/Tools_and_Grid_Plan.md` (repository root).

## Architecture

```
Researcher laptop (Windows Mobile Hotspot, 192.168.137.1) = Netcode SERVER
   SessionBootstrap   role + LAN discovery          SessionManager  seats P1..P4, tools from ToolSetup
   BoardState         grid, rules, validation,      InteractionLog  anonymous CSV ("who did what")
                      simulation, tests, ticks →    ResearcherPanel levels, time, design-element switches
Quests = CLIENTS
   TableCalibration   two tape marks → shared frame
   ToolController     ray → cell, ghost, place/drag, wrist palette, haptics
   BoardView          tiles, signal glow, lamps + should/did timelines, multimeter, status
```

| Folder | What |
|---|---|
| `Scripts/Grid/Core` | `GridSimulation` (pure tick simulation), `TileDefinition` + `TileIO` (tile API), sides/rotation |
| `Scripts/Grid/Content` | `ToolDefinition`, `ToolSetup`, `SessionRules`, `CircuitARContent` (root asset), `Tiles/*` |
| `Scripts/Grid/Levels` | `LevelDefinition`, `ExpectationRules` (Follow, Invert, Toggle, Constant, And, Or, Xor), `LevelChecker`, `LevelRunner` |
| `Scripts/Grid/Network` | `BoardState`: server-authoritative board, permissions, inventory, predictions, tests, tick streaming |
| `Scripts/Grid/View` | `BoardView`, `TileView`, `InputView`, `OutputView`, `ProbeView` (all procedural, no art needed) |
| `Scripts/Grid/Interaction` | `ToolController` (controllers + mouse fallback) |
| `Content/` | Your assets: tiles, tools, `ToolSetup`, levels, `CircuitARContent` |
| `Editor/` | Scene builder, content builder, level grid painter, rule dropdown |
| `Tests/EditMode` | Simulation tests + "every level is solvable and not trivially solved" |

## The four tools (default)
| Tool | Tiles / abilities |
|---|---|
| **Wiring** | Wire (drag to draw), Crossing |
| **Power** | Battery (+1.5 V, only boosts a signal that is on), Resistor (−1.5 V) |
| **Logic** | NOT, AND, OR, Toggle, Delay. Logic always outputs 1.5 V, so Power has to boost it |
| **Multimeter** | Measure (shared readout), Play/Pause/Step/Reset, Test |

Everyone can **Predict** (point at a lamp: works, fails, none). The split per group size is in `Content/ToolSetup`.

## Controls (Quest controllers)
- **Right trigger**: place the selected tile, or use the selected action. **Hold + drag** to draw wires. Trigger on your own tile rotates it.
- **Right grip + trigger**: remove (your tool's tiles).  **A**: configure (e.g. delay length).
- **Right stick up/down**: palette entry.  **Right stick left/right**: rotate the preview.
- **Left wrist**: palette with counts.  **Y (left)**: recalibrate the table.

Desktop fallback (no headset; Editor, Multiplayer Play Mode, `CircuitAR.exe -role student`):
mouse to point, left click = trigger, right click = remove, R = rotate, Tab/Q = next/previous entry, F = configure.

## Extending it (no other code changes needed)
| You want to… | Do this |
|---|---|
| **New tile** | Write `class MyTile : TileDefinition` (override `GetPort` + `Tick`), then *Create → CircuitAR → Tiles*. **Append** it to `CircuitARContent.tiles` and add it to a tool |
| **New tool** | *Create → CircuitAR → Tool*, pick tiles + abilities, append to `CircuitARContent.tools`, put it in `ToolSetup` |
| **New level** | *Create → CircuitAR → Level*, append to `CircuitARContent.levels`. Use the **grid painter** in the inspector, then press **Test reference solution** |
| **New output rule** | Write `[Serializable] class MyRule : ExpectationRule`. It appears in the rule dropdown |
| **Custom look for a tile** | Put a prefab in the tile's *Visual Prefab* (front along +X, 1×1 size) |
| **Switch a design element** | Researcher panel (live), or the defaults in `CircuitARContent → Default Rules` |
| **Text size in the headset** | `Circuit Board → BoardView → Label Font / Small Font` |

Rebuild helpers (safe to re-run; they never overwrite your edited assets): **CircuitAR → Create Default Content**, **CircuitAR → Build Main Scene**.
Note: *Build Main Scene* regenerates the scene. Keep manual scene changes in prefabs/assets, or stop using the builder once you start editing the scene by hand.

## Running a session
1. Laptop: Windows **Mobile hotspot** on. Quests join that Wi-Fi.
2. Start the researcher build (or Play in the Editor). Allow it through Windows Firewall the first time.
3. Start the app on the Quests: they find the laptop by themselves. Each student calibrates on the two tape marks (40 cm apart, A left, B right).
4. Researcher panel: set the group code → *Set + new log*, choose a level, set the design elements.
5. Logs: `%USERPROFILE%\AppData\LocalLow\<company>\<product>\Logs\*.csv`.

Logged events include `place, remove, rotate, configure, denied` (with the reason), `measure, predict, play, pause, step, reset`,
`test_start, test_pass/test_fail` (per-output result), `prediction_result` (right/wrong), `level_load, level_solved, rules, join, leave, calibrated`.

## Testing
- **Unit tests**: *Window → General → Test Runner → EditMode → CircuitAR.Tests.EditMode*.
- **Multiplayer without headsets**: *Window → Multiplayer → Multiplayer Play Mode*. The Editor is the researcher; virtual players are students (desktop mode).
