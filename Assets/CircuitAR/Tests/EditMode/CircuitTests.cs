using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace CircuitAR.Tests
{
    public class CircuitTests
    {
        static ushort s_Id;

        static Part P(PartType type, string a, string b, float value = 0f, bool flag = false) =>
            new Part { Id = ++s_Id, Type = type, A = (byte)Grid.Parse(a), B = (byte)Grid.Parse(b), Value = value, Flag = flag };

        const PartType W = PartType.Wire, R = PartType.Resistor, B = PartType.Battery, S = PartType.Switch,
            A = PartType.Ammeter, D = PartType.Diode;

        // ------------------------------------------------------------------ Solver: the example solutions from the design document

        [Test]
        public void EmptyBoard_HasNoClosedLoop()
        {
            var s = Solver.Solve(new List<Part>(), 1.5);
            Assert.IsFalse(s.LoopClosed);
            Assert.IsFalse(s.Short);
        }

        [Test]
        public void Cell_ThreeVoltCellInSeries_Gives4Point5()
        {
            var parts = new List<Part> { P(W, "IN+", "C1"), P(B, "C1", "D1", 3f), P(W, "D1", "OUT+"), P(W, "OUT-", "IN-") };
            var s = Solver.Solve(parts, 1.5);
            Assert.IsTrue(s.LoopClosed);
            Assert.AreEqual(4.5, s.Output, 0.01);
            Assert.IsTrue(Goals.Solved(s, parts, 4.5, 0.2, false));
        }

        [Test]
        public void Puzzle1_CellPlusDiode_Gives3Point8()
        {
            // Cells only make steps of 1.5 V: 3.8 needs the diode's 0.7 V.
            var parts = new List<Part> { P(W, "IN+", "C1"), P(B, "C1", "D1", 3f), P(D, "D1", "E1"), P(W, "E1", "OUT+"), P(W, "OUT-", "IN-") };
            var s = Solver.Solve(parts, 1.5);
            Assert.IsTrue(s.LoopClosed);
            Assert.IsFalse(s.Blocked);
            Assert.AreEqual(3.8, s.Output, 0.01);
            Assert.IsTrue(Goals.Solved(s, parts, 3.8, 0.2, false));
        }

        [Test]
        public void Puzzle1_CellsAlone_CannotReach3Point8()
        {
            foreach (float volts in new[] { 1.5f, 3f })
                foreach (bool flip in new[] { false, true })
                {
                    var parts = new List<Part> { P(W, "IN+", "C1"), P(B, "C1", "D1", volts, flip), P(W, "D1", "OUT+"), P(W, "OUT-", "IN-") };
                    Assert.IsFalse(Goals.Solved(Solver.Solve(parts, 1.5), parts, 3.8, 0.2, false));
                }
        }

        [Test]
        public void Diode_TurnedRound_Blocks()
        {
            var parts = new List<Part> { P(W, "IN+", "C1"), P(B, "C1", "D1", 3f), P(D, "D1", "E1", 0f, true), P(W, "E1", "OUT+"), P(W, "OUT-", "IN-") };
            var s = Solver.Solve(parts, 1.5);
            Assert.IsFalse(s.LoopClosed);
            Assert.IsTrue(s.Blocked, "The loop is there; only the diode stops it.");
            Assert.AreEqual(0.0, s.Output, 0.01);
            Assert.IsFalse(Goals.Solved(s, parts, 3.8, 0.2, false));
        }

        [Test]
        public void Diode_BelowItsDrop_StaysOff()
        {
            // 0.5 V cannot push current through a diode that needs 0.7 V.
            var parts = new List<Part> { P(W, "IN+", "C1"), P(D, "C1", "D1"), P(W, "D1", "OUT+"), P(W, "OUT-", "IN-") };
            var s = Solver.Solve(parts, 0.5);
            Assert.IsFalse(s.LoopClosed);
            Assert.IsTrue(s.Blocked);
            Assert.AreEqual(0.0, s.CurrentOf(parts[1].Id), 1e-9);
        }

        [Test]
        public void Diode_OnlyOneWayInAParallelPair()
        {
            // Two diodes side by side, opposite ways: only the forward one carries current, so the loop is closed.
            var parts = new List<Part>
            {
                P(W, "IN+", "C1"), P(D, "C1", "D1"), P(W, "C1", "C2"), P(D, "C2", "D2", 0f, true), P(W, "D2", "D1"),
                P(W, "D1", "OUT+"), P(W, "OUT-", "IN-"),
            };
            var s = Solver.Solve(parts, 3);
            Assert.IsTrue(s.LoopClosed);
            Assert.AreEqual(2.3, s.Output, 0.01);
            Assert.AreEqual(0.0, s.CurrentOf(parts[3].Id), 1e-9);
        }

        [Test]
        public void Cell_TwoSmallCells_AlsoWork()
        {
            var parts = new List<Part> { P(W, "IN+", "B1"), P(B, "B1", "C1", 1.5f), P(B, "C1", "D1", 1.5f), P(W, "D1", "OUT+"), P(W, "OUT-", "IN-") };
            Assert.AreEqual(4.5, Solver.Solve(parts, 1.5).Output, 0.01);
        }

        [Test]
        public void Cell_Flipped_IsTheUsefulMistake()
        {
            var parts = new List<Part> { P(W, "IN+", "C1"), P(B, "C1", "D1", 3f, true), P(W, "D1", "OUT+"), P(W, "OUT-", "IN-") };
            var s = Solver.Solve(parts, 1.5);
            Assert.AreEqual(1.5, Math.Abs(s.Output), 0.01);
            Assert.IsFalse(Goals.Solved(s, parts, 4.5, 0.2, false));
        }

        [Test]
        public void OutputWiredBackwards_ReadsNegativeAndFails()
        {
            // The board's OUT reading and the test use the same signed value: a negative reading can never pass.
            var parts = new List<Part> { P(W, "IN+", "C1"), P(B, "C1", "D1", 3f), P(W, "D1", "OUT-"), P(W, "OUT+", "IN-") };
            var s = Solver.Solve(parts, 1.5);
            Assert.IsTrue(s.LoopClosed);
            Assert.AreEqual(-4.5, s.Output, 0.01);
            Assert.IsFalse(Goals.Solved(s, parts, 4.5, 0.2, false));
        }

        [Test]
        public void MissingReturnPath_IsNotAClosedLoop()
        {
            var parts = new List<Part> { P(W, "IN+", "C1"), P(B, "C1", "D1", 3f), P(W, "D1", "OUT+") };
            var s = Solver.Solve(parts, 1.5);
            Assert.IsFalse(s.LoopClosed);
            Assert.IsFalse(Goals.Solved(s, parts, 4.5, 0.2, false));
        }

        [Test]
        public void DividerWithoutOutputReturnWire_IsNotAClosedLoop()
        {
            // The resistors alone connect IN+ to IN-, but OUT- hangs loose: nothing to measure.
            var parts = new List<Part> { P(W, "IN+", "C1"), P(R, "C1", "D1", 1000f), P(W, "D1", "OUT+"), P(R, "D1", "D2", 1000f), P(W, "D2", "IN-") };
            Assert.IsFalse(Solver.Solve(parts, 9).LoopClosed);
        }

        [Test]
        public void Puzzle2_Divider_1kOver2k_Gives6()
        {
            var parts = new List<Part>
            {
                P(W, "IN+", "C1"), P(R, "C1", "D1", 1000f), P(W, "D1", "OUT+"),
                P(R, "D1", "D2", 1000f), P(R, "D2", "D3", 1000f), P(W, "D3", "IN-"), P(W, "OUT-", "IN-"),
            };
            Assert.AreEqual(6.0, Solver.Solve(parts, 9).Output, 0.01);
        }

        [Test]
        public void Puzzle2_Divider_470Over1k_Gives6Point12()
        {
            var parts = new List<Part>
            {
                P(W, "IN+", "C1"), P(R, "C1", "D1", 470f), P(W, "D1", "OUT+"),
                P(R, "D1", "D2", 1000f), P(W, "D2", "IN-"), P(W, "OUT-", "IN-"),
            };
            var s = Solver.Solve(parts, 9);
            Assert.AreEqual(6.12, s.Output, 0.01);
            Assert.IsTrue(Goals.InRange(s, 6, 0.2));
        }

        static List<Part> DividerWithAmmeter(float top, float bottom1, float bottom2)
        {
            // IN+ -> ammeter -> top resistor -> E1 (output) -> bottom resistors -> back to IN-.
            var parts = new List<Part>
            {
                P(W, "IN+", "C1"), P(A, "C1", "D1"), P(R, "D1", "E1", top), P(W, "E1", "OUT+"),
                P(R, "E1", "E2", bottom1), P(W, "E3", "IN-"), P(W, "OUT-", "IN-"),
            };
            if (bottom2 > 0) parts.Add(P(R, "E2", "E3", bottom2));
            else parts.Add(P(W, "E2", "E3"));
            return parts;
        }

        [Test]
        public void Puzzle2_Ammeter_ReadsTheBatteryCurrent_1kOver2kPasses()
        {
            var parts = DividerWithAmmeter(1000f, 1000f, 1000f);
            var s = Solver.Solve(parts, 9);
            Assert.AreEqual(6.0, s.Output, 0.01);
            Assert.AreEqual(0.003, Math.Abs(s.CurrentOf(parts[1].Id)), 0.0001);
            Assert.AreEqual(0.003, Math.Abs(s.SourceAmps), 0.0001);
            Assert.IsTrue(Goals.AmmeterMeasuresBattery(s, parts));
            Assert.IsTrue(Goals.Reached(MilestoneKind.AmmeterInLoop, s, parts, 6, 0.2));
            Assert.IsTrue(Goals.Solved(s, parts, 6, 0.2, false, 5));
            Assert.AreEqual("3.0 mA", GameConfig.Amps(s.CurrentOf(parts[1].Id)));
        }

        [Test]
        public void Puzzle2_SmallResistors_InRangeButTooMuchCurrent()
        {
            var parts = DividerWithAmmeter(470f, 1000f, 0f);
            var s = Solver.Solve(parts, 9);
            Assert.IsTrue(Goals.InRange(s, 6, 0.2));
            Assert.Greater(Math.Abs(s.SourceAmps) * 1000, 5);
            Assert.IsFalse(Goals.Solved(s, parts, 6, 0.2, false, 5));
            Assert.IsTrue(Goals.Solved(s, parts, 6, 0.2, false), "Without a current limit it would pass.");
        }

        [Test]
        public void Puzzle2_AmmeterOnTheOutputOnly_DoesNotMeasureTheBattery()
        {
            // The ammeter in the lamp's lead carries only the tiny output current.
            var parts = new List<Part>
            {
                P(W, "IN+", "C1"), P(R, "C1", "D1", 1000f), P(A, "D1", "E1"), P(W, "E1", "OUT+"),
                P(R, "D1", "D2", 1000f), P(R, "D2", "D3", 1000f), P(W, "D3", "IN-"), P(W, "OUT-", "IN-"),
            };
            var s = Solver.Solve(parts, 9);
            Assert.AreEqual(6.0, s.Output, 0.01);
            Assert.IsFalse(Goals.AmmeterMeasuresBattery(s, parts));
            Assert.IsFalse(Goals.Solved(s, parts, 6, 0.2, false, 5));
            Assert.IsTrue(GameConfig.Amps(s.CurrentOf(parts[2].Id)).EndsWith("µA"));
        }

        [Test]
        public void Puzzle2_ResistorInSeriesOnly_DoesNotDropTheVoltage()
        {
            var parts = new List<Part> { P(R, "IN+", "A1", 1000f), P(W, "A1", "OUT+"), P(W, "OUT-", "IN-") };
            Assert.Greater(Solver.Solve(parts, 9).Output, 8.9);
        }

        [Test]
        public void Puzzle3_CellPlusDividerThroughClosedSwitch_Gives4()
        {
            var parts = new List<Part>
            {
                P(W, "IN+", "A1"), P(B, "A1", "B1", 3f), P(S, "B1", "C1", 0f, true), P(R, "C1", "D1", 1000f), P(W, "D1", "OUT+"),
                P(R, "D1", "D2", 1000f), P(R, "D2", "D3", 1000f), P(W, "D3", "IN-"), P(W, "OUT-", "IN-"),
            };
            var s = Solver.Solve(parts, 3);
            Assert.AreEqual(4.0, s.Output, 0.01);
            Assert.IsTrue(Goals.Solved(s, parts, 4, 0.2, true));

            // Same circuit, switch open: no loop.
            var open = parts[2];
            open.Flag = false;
            parts[2] = open;
            Assert.IsFalse(Solver.Solve(parts, 3).LoopClosed);
        }

        [Test]
        public void SwitchBesideTheLoop_DoesNotCount()
        {
            var parts = new List<Part>
            {
                P(W, "IN+", "OUT+"), P(W, "OUT-", "IN-"),
                P(S, "C3", "D3", 0f, true), // closed, but connected to nothing
            };
            var s = Solver.Solve(parts, 4);
            Assert.IsTrue(Goals.InRange(s, 4, 0.2));
            Assert.IsFalse(Goals.Solved(s, parts, 4, 0.2, true));
        }

        [Test]
        public void LongWire_ConnectsAtEveryPointItPasses()
        {
            // One long wire along the top row; the divider taps it in the middle at C1.
            var parts = new List<Part>
            {
                P(W, "IN+", "D1"), P(R, "C1", "C2", 1000f), P(W, "C2", "OUT+"),
                P(R, "C2", "C3", 1000f), P(W, "C3", "IN-"), P(W, "OUT-", "IN-"),
            };
            var s = Solver.Solve(parts, 9);
            Assert.IsTrue(s.LoopClosed);
            Assert.AreEqual(4.5, s.Output, 0.01);
            Assert.AreEqual(9.0, s.V[Grid.Parse("B1")], 0.01, "A point under the wire has the voltage of the wire.");
        }

        [Test]
        public void WireEndingUnderALongWire_IsConnected_AndGetsAJunctionDot()
        {
            // The case from the Quest test: long wire A2-F2, second wire C2-C4 starts on a dot under it.
            var parts = new List<Part> { P(W, "A2", "F2"), P(W, "C2", "C4") };
            var s = Solver.Solve(parts, 3);
            Assert.IsTrue(s.Connected(Grid.Parse("A2"), Grid.Parse("C4")));
            Assert.IsTrue(s.Connected(Grid.Parse("F2"), Grid.Parse("C4")));

            var count = new int[Grid.NodeCount];
            JunctionDots.Count(parts, count, new List<int>());
            Assert.AreEqual(3, count[Grid.Parse("C2")], "Junction where the second wire meets the long one.");
            Assert.AreEqual(2, count[Grid.Parse("D2")], "No junction where the long wire just passes.");
            Assert.AreEqual(1, count[Grid.Parse("A2")]);
        }

        [Test]
        public void Flow_SolvedDivider_RedBeforeTheResistor_GreenAtTheOutput_BlueOnTheWayBack()
        {
            var parts = new List<Part>
            {
                P(W, "IN+", "C1"), P(R, "C1", "D1", 1000f), P(W, "D1", "OUT+"),
                P(R, "D1", "D2", 1000f), P(R, "D2", "D3", 1000f), P(W, "D3", "IN-"), P(W, "OUT-", "IN-"),
            };
            var s = Solver.Solve(parts, 9);
            var wayIn = FlowView.WayIn(parts);
            Color At(string node) => FlowView.NodeColour(Grid.Parse(node), s, wayIn, 6f, 0.2f);

            Assert.AreEqual(FlowView.Red, At("C1"), "9 V before the resistor is too high.");
            Assert.AreEqual(FlowView.Green, At("D1"), "6 V at the output is good.");
            Assert.AreEqual(FlowView.Green, At("OUT+"));
            Assert.AreEqual(FlowView.Blue, At("D2"), "After the output, on the way back.");
            Assert.AreEqual(FlowView.Blue, At("IN-"));
            Assert.AreEqual(FlowView.Blue, At("OUT-"));
        }

        [Test]
        public void Flow_TooLow_IsAFaintGreen()
        {
            var parts = new List<Part> { P(W, "IN+", "OUT+"), P(W, "OUT-", "IN-") };
            var s = Solver.Solve(parts, 1.5);
            var c = FlowView.NodeColour(Grid.InPlus, s, FlowView.WayIn(parts), 4.5f, 0.2f);
            Assert.Greater(c.g, FlowView.Black.g + 0.1f, "Some green: going the right way.");
            Assert.Less(c.g, FlowView.Green.g - 0.2f, "But clearly not full green.");
        }

        [Test]
        public void LongWire_PathListsThePointsInOrder()
        {
            var path = new List<int>();
            Grid.Path(Grid.InPlus, Grid.OutPlus, path);
            Assert.AreEqual(8, path.Count);
            Assert.AreEqual(Grid.Parse("A1"), path[1]);
            Grid.Path(Grid.Parse("A1"), Grid.Parse("C3"), path); // diagonal through B2
            CollectionAssert.AreEqual(new[] { Grid.Parse("A1"), Grid.Parse("B2"), Grid.Parse("C3") }, path);
            Grid.Path(Grid.Parse("A1"), Grid.Parse("C2"), path); // passes between points: ends only
            Assert.AreEqual(2, path.Count);
        }

        [Test]
        public void LongWire_MayNotRunOverAnotherPart()
        {
            var parts = new List<Part> { P(R, "C1", "D1", 470f) };
            Assert.AreEqual(PlaceError.SpotTaken, CircuitRules.CanPlace(parts, W, Grid.Parse("A1"), Grid.Parse("F1")));
            Assert.AreEqual(PlaceError.None, CircuitRules.CanPlace(parts, W, Grid.Parse("A1"), Grid.Parse("C1")));
            var wire = new List<Part> { P(W, "A2", "F2") };
            Assert.AreEqual(PlaceError.SpotTaken, CircuitRules.CanPlace(wire, R, Grid.Parse("C2"), Grid.Parse("D2")));
            Assert.AreEqual(PlaceError.None, CircuitRules.CanPlace(wire, W, Grid.Parse("C2"), Grid.Parse("C4")), "A wire may branch off in the middle.");
        }

        [Test]
        public void WireAcrossTheInput_IsAShort()
        {
            var s = Solver.Solve(new List<Part> { P(W, "IN+", "IN-") }, 1.5);
            Assert.IsTrue(s.Short);
        }

        [Test]
        public void Voltmeter_ReadsDifferenceBetweenProbes_AndKnowsWhenThereIsNoPath()
        {
            var parts = new List<Part>
            {
                P(W, "IN+", "C1"), P(R, "C1", "D1", 1000f), P(W, "D1", "OUT+"),
                P(R, "D1", "D2", 1000f), P(W, "D2", "IN-"), P(W, "OUT-", "IN-"),
            };
            var s = Solver.Solve(parts, 9);
            Assert.AreEqual(4.5, s.Between(Grid.Parse("C1"), Grid.Parse("D1")), 0.01);
            Assert.IsTrue(s.Connected(Grid.Parse("C1"), Grid.Parse("D2")));
            Assert.IsFalse(s.Connected(Grid.Parse("C1"), Grid.Parse("F3")));
            Assert.IsTrue(s.Connected(Grid.Parse("C1"), Grid.Parse("F4")), "F4 lies under the long return wire, so it is connected.");
        }

        [Test]
        public void CurrentDirection_FollowsTheLoop()
        {
            var parts = new List<Part> { P(W, "IN+", "OUT+"), P(W, "OUT-", "IN-") };
            var s = Solver.Solve(parts, 3);
            Assert.Greater(s.CurrentOf(parts[0].Id), Solver.FlowAmps);
            Assert.Greater(s.CurrentOf(parts[1].Id), Solver.FlowAmps);
        }

        // ------------------------------------------------------------------ Placement rules

        [Test]
        public void Rules_PartsNeedNeighbouringPoints_WiresDoNot()
        {
            var none = new List<Part>();
            Assert.AreEqual(PlaceError.None, CircuitRules.CanPlace(none, R, Grid.Parse("B3"), Grid.Parse("C3")));
            Assert.AreEqual(PlaceError.NotNeighbours, CircuitRules.CanPlace(none, R, Grid.Parse("B3"), Grid.Parse("D3")));
            Assert.AreEqual(PlaceError.None, CircuitRules.CanPlace(none, W, Grid.Parse("A1"), Grid.Parse("F4")));
            Assert.AreEqual(PlaceError.None, CircuitRules.CanPlace(none, B, Grid.InPlus, Grid.Parse("A1")));
            Assert.AreEqual(PlaceError.NeedsTwoPoints, CircuitRules.CanPlace(none, W, 3, 3));
        }

        [Test]
        public void Rules_OnePartPerSpot_ButAVoltmeterMayMeasureAcrossIt()
        {
            var parts = new List<Part> { P(R, "B3", "C3", 470f) };
            Assert.AreEqual(PlaceError.SpotTaken, CircuitRules.CanPlace(parts, W, Grid.Parse("C3"), Grid.Parse("B3")));
            Assert.AreEqual(PlaceError.None, CircuitRules.CanPlace(parts, PartType.Voltmeter, Grid.Parse("B3"), Grid.Parse("C3")));
        }

        [Test]
        public void Grid_NamesRoundTrip()
        {
            for (int n = 0; n < Grid.NodeCount; n++) Assert.AreEqual(n, Grid.Parse(Grid.Name(n)));
            Assert.AreEqual(-1, Grid.Parse("G9"));
            Assert.Less(Grid.NodeCount, 30, "The design asks for a matrix of under 30 nodes.");
        }

        // ------------------------------------------------------------------ Dealing

        [Test]
        public void Deal_FollowsTheFiveRules([Values(2, 3, 4)] int players)
        {
            var config = ScriptableObject.CreateInstance<GameConfig>();
            config.ResetToDefaults();
            var rng = new System.Random(players * 7919);

            for (int session = 0; session < 40; session++)
            {
                int[] previous = null;
                var history = new int[players, Tools.Count];
                foreach (var puzzle in config.puzzles)
                {
                    int needed = Tools.Mask(puzzle.toolsNeeded), extra = Tools.Mask(puzzle.extraTools);
                    var deal = Dealer.Deal(players, needed, extra, rng, previous, history);
                    Assert.AreEqual(players, deal.Length);

                    int union = 0;
                    for (int p = 0; p < players; p++)
                    {
                        Assert.AreNotEqual(0, deal[p], "Rule 3: every player gets at least one tool.");
                        Assert.AreEqual(0, union & deal[p], "Rule 2: each tool goes to exactly one player.");
                        Assert.AreNotEqual(needed, deal[p] & needed, "Rule 4: nobody holds every tool the puzzle needs.");
                        union |= deal[p];
                        for (int t = 0; t < Tools.Count; t++) if ((deal[p] & (1 << t)) != 0) history[p, t]++;
                    }
                    Assert.AreEqual(needed, union & needed, "Every needed tool is dealt.");
                    int extras = Tools.CountBits(union & ~needed);
                    Assert.LessOrEqual(extras, Math.Max(1, players - Tools.CountBits(needed)), "Rule 1: at most one extra (more only if there are fewer tools than players).");
                    previous = deal;
                }
            }
            UnityEngine.Object.DestroyImmediate(config);
        }

        // ------------------------------------------------------------------ Config

        [Test]
        public void DefaultConfig_ToolDemosOnlyUseValidPlacements()
        {
            var config = ScriptableObject.CreateInstance<GameConfig>();
            config.ResetToDefaults();
            Assert.AreEqual(Tools.Count, config.tools.Count);
            Assert.AreEqual(3, config.puzzles.Count);

            foreach (var page in config.tools)
            {
                var parts = new List<Part>();
                ushort id = 0;
                var runner = new DemoRunner
                {
                    OnClear = () => parts.Clear(),
                    OnPlace = part =>
                    {
                        if (Tools.NeedsAdjacent(part.Type)) Grid.Order(ref part.A, ref part.B);
                        Assert.AreEqual(PlaceError.None, CircuitRules.CanPlace(parts, part.Type, part.A, part.B), $"{page.name}: {part.Type} at {part.Position}");
                        part.Id = ++id;
                        parts.Add(part);
                    },
                    OnAdjust = (type, a, b) => Assert.IsTrue(parts.Exists(p => p.Type == type && p.SameSpot(a, b)), $"{page.name}: nothing to adjust"),
                    OnRemove = (type, a, b) => Assert.Greater(parts.RemoveAll(p => p.Type == type && p.SameSpot(a, b)), 0, $"{page.name}: nothing to remove"),
                };
                runner.Start(page.demo);
                for (int i = 0; i < 2000 && runner.Tick(0.1f); i++) { }
                Assert.IsFalse(Solver.Solve(parts, page.demoInputVoltage).Short, $"{page.name}: the demo ends in a short circuit");
            }
            UnityEngine.Object.DestroyImmediate(config);
        }

        [Test]
        public void DefaultConfig_AdjustCyclesResistorValuesAndFlipsCells()
        {
            var config = ScriptableObject.CreateInstance<GameConfig>();
            config.ResetToDefaults();
            var resistor = new Part { Type = R, Value = 100f };
            var seen = new List<float>();
            for (int i = 0; i < 4; i++) { config.Adjust(ref resistor); seen.Add(resistor.Value); }
            CollectionAssert.AreEqual(new[] { 220f, 470f, 1000f, 100f }, seen);

            var cell = new Part { Type = B, Value = 1.5f };
            config.Adjust(ref cell);
            Assert.IsTrue(cell.Flag);
            var diode = new Part { Type = D };
            Assert.IsTrue(config.Adjust(ref diode));
            Assert.IsTrue(diode.Flag);
            var ammeter = new Part { Type = A };
            Assert.IsFalse(config.Adjust(ref ammeter));
            Assert.AreEqual("470 Ω", GameConfig.Ohms(470f));
            Assert.AreEqual("1 kΩ", GameConfig.Ohms(1000f));
            UnityEngine.Object.DestroyImmediate(config);
        }

        // ------------------------------------------------------------------ Animation

        [Test]
        public void PopAndPunch_KeepTheObjectsOwnSize()
        {
            // A junction dot is 2 cm wide through its scale. Popping it used to set the scale to 1: a 1 m cylinder over the board.
            var dot = new GameObject("Dot");
            dot.transform.localScale = new Vector3(0.02f, 0.0045f, 0.02f);
            Anim.Pop(dot.transform, 0.18f, 0.5f);
            Assert.AreEqual(0.02f, dot.transform.localScale.x, 1e-6f);
            Anim.Punch(dot.transform);
            Assert.AreEqual(0.0045f, dot.transform.localScale.y, 1e-6f);
            UnityEngine.Object.DestroyImmediate(dot);
        }

        [Test]
        public void Practice_EveryTaskStartsUndone_AndTheShownActionsFinishIt()
        {
            var config = ScriptableObject.CreateInstance<GameConfig>();
            config.ResetToDefaults();
            float ohms = config.DefaultValue(PartType.Resistor);
            for (int t = 0; t < Tools.Count; t++)
            {
                var tool = (PartType)t;
                var task = Practice.Task(tool, 0, ohms);
                var parts = new List<Part>();
                ushort id = 0;
                foreach (var setup in task.Setup)
                {
                    Assert.AreEqual(PlaceError.None, CircuitRules.CanPlace(parts, setup.Type, setup.A, setup.B), $"{tool}: setup {setup.Position}");
                    var p = setup; p.Id = ++id; parts.Add(p);
                }

                foreach (var step in task.Steps)
                {
                    var before = Solver.Solve(parts, config.practiceInputVoltage, config.loadOhms);
                    Assert.IsFalse(Practice.StepDone(task, step, parts, before, ohms), $"{tool} {step}: done before doing anything");
                    if (step == PracticeStep.Place)
                    {
                        Assert.IsTrue(task.HasGhost, $"{tool}: a place step needs a ghost");
                        var g = task.Ghost;
                        Assert.AreEqual(PlaceError.None, CircuitRules.CanPlace(parts, g.Type, g.A, g.B), $"{tool}: ghost spot");
                        if (g.Type != PartType.Wire)
                        {
                            // A part from the shelf lands on the neighbouring pair nearest the hand: the ghost must be such a pair.
                            Assert.IsTrue(BoardLayout.NearestEdge((BoardLayout.NodePos(g.A) + BoardLayout.NodePos(g.B)) * 0.5f, out int a, out int b, out _));
                            Assert.IsTrue(g.SameSpot(a, b), $"{tool}: ghost is not a droppable spot");
                        }
                        g.Owner = 0; g.Id = ++id; parts.Add(g);
                    }
                    else
                    {
                        Assert.IsTrue(Practice.AdjustTarget(task, parts, out var target), $"{tool}: nothing to poke");
                        int i = parts.FindIndex(p => p.Id == target.Id);
                        var changed = parts[i];
                        Assert.IsTrue(config.Adjust(ref changed));
                        parts[i] = changed;
                    }
                    var after = Solver.Solve(parts, config.practiceInputVoltage, config.loadOhms);
                    Assert.IsTrue(Practice.StepDone(task, step, parts, after, ohms), $"{tool} {step}: not done after the shown action");
                }
            }
            Assert.AreEqual(2, Practice.For(Tools.Mask(new List<PartType> { PartType.Battery, PartType.Wire }), 1, ohms).Count);
            UnityEngine.Object.DestroyImmediate(config);
        }
    }
}
