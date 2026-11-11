using System;
using CircuitAR.Grid;
using CircuitAR.Grid.Tiles;
using NUnit.Framework;
using UnityEngine;

namespace CircuitAR.Tests
{
    public class GridSimulationTests
    {
        WireTile m_Wire;
        CrossingTile m_Crossing;
        BatteryTile m_Battery;
        NotTile m_Not;
        ToggleTile m_Toggle;
        LevelInputTile m_In;
        LevelOutputTile m_Out;

        [SetUp]
        public void SetUp()
        {
            m_Wire = ScriptableObject.CreateInstance<WireTile>();
            m_Crossing = ScriptableObject.CreateInstance<CrossingTile>();
            m_Battery = ScriptableObject.CreateInstance<BatteryTile>();
            m_Not = ScriptableObject.CreateInstance<NotTile>();
            m_Toggle = ScriptableObject.CreateInstance<ToggleTile>();
            m_In = ScriptableObject.CreateInstance<LevelInputTile>();
            m_Out = ScriptableObject.CreateInstance<LevelOutputTile>();
        }

        GridSimulation Sim(int w, int h, Func<int, int> inputLevelAtTick)
        {
            var sim = new GridSimulation(w, h) { InputLevel = (_, t) => inputLevelAtTick(t) };
            return sim;
        }

        static void Run(GridSimulation sim, int ticks) { for (int i = 0; i < ticks; i++) sim.Step(); }

        [Test]
        public void Wire_CarriesSignalOneCellPerTick()
        {
            var sim = Sim(5, 1, _ => 1);
            sim.SetTile(new Vector2Int(0, 0), m_In, 0, 0);
            for (int x = 1; x <= 3; x++) sim.SetTile(new Vector2Int(x, 0), m_Wire, 0, 0);
            sim.SetTile(new Vector2Int(4, 0), m_Out, 0, 0);

            Run(sim, 4);
            Assert.AreEqual(0, sim.MaxInputAt(new Vector2Int(4, 0)), "3 wires = arrives after 4 ticks, not earlier");
            sim.Step();
            Assert.AreEqual(1, sim.MaxInputAt(new Vector2Int(4, 0)));
        }

        [Test]
        public void Battery_BoostsOnlyWhenOn()
        {
            int level = 1;
            var sim = Sim(3, 1, _ => level);
            sim.SetTile(new Vector2Int(0, 0), m_In, 0, 0);
            sim.SetTile(new Vector2Int(1, 0), m_Battery, 0, 0);
            sim.SetTile(new Vector2Int(2, 0), m_Out, 0, 0);
            Run(sim, 5);
            Assert.AreEqual(2, sim.MaxInputAt(new Vector2Int(2, 0)), "1.5 V + battery = 3 V");

            level = 0;
            Run(sim, 5);
            Assert.AreEqual(0, sim.MaxInputAt(new Vector2Int(2, 0)), "a battery does not create power");
        }

        [Test]
        public void Rotation_TurnsTheTile()
        {
            // Input on the east, battery facing west (rotation 2), lamp on the west.
            var sim = Sim(3, 1, _ => 1);
            sim.SetTile(new Vector2Int(2, 0), m_In, 0, 0);
            sim.SetTile(new Vector2Int(1, 0), m_Battery, 2, 0);
            sim.SetTile(new Vector2Int(0, 0), m_Out, 0, 0);
            Run(sim, 5);
            Assert.AreEqual(2, sim.MaxInputAt(new Vector2Int(0, 0)));

            // Facing the wrong way: nothing gets through.
            sim.SetTile(new Vector2Int(1, 0), m_Battery, 0, 0);
            sim.Reset();
            Run(sim, 5);
            Assert.AreEqual(0, sim.MaxInputAt(new Vector2Int(0, 0)));
        }

        [Test]
        public void Not_Inverts()
        {
            int level = 1;
            var sim = Sim(3, 1, _ => level);
            sim.SetTile(new Vector2Int(0, 0), m_In, 0, 0);
            sim.SetTile(new Vector2Int(1, 0), m_Not, 0, 0);
            sim.SetTile(new Vector2Int(2, 0), m_Out, 0, 0);
            Run(sim, 5);
            Assert.AreEqual(0, sim.MaxInputAt(new Vector2Int(2, 0)));
            level = 0;
            Run(sim, 5);
            Assert.AreEqual(1, sim.MaxInputAt(new Vector2Int(2, 0)), "logic outputs a fixed 1.5 V");
        }

        [Test]
        public void Toggle_FlipsOnEveryRisingEdge()
        {
            // Pattern: on 3 ticks, off 3 ticks.
            var sim = Sim(3, 1, t => (t - 1) % 6 < 3 ? 1 : 0);
            sim.SetTile(new Vector2Int(0, 0), m_In, 0, 0);
            sim.SetTile(new Vector2Int(1, 0), m_Toggle, 0, 0);
            sim.SetTile(new Vector2Int(2, 0), m_Out, 0, 0);

            Run(sim, 6);
            int first = sim.MaxInputAt(new Vector2Int(2, 0));
            Run(sim, 6);
            int second = sim.MaxInputAt(new Vector2Int(2, 0));
            Run(sim, 6);
            int third = sim.MaxInputAt(new Vector2Int(2, 0));
            Assert.AreNotEqual(first, second);
            Assert.AreEqual(first, third);
        }

        [Test]
        public void Crossing_KeepsChannelsApart()
        {
            var sim = Sim(3, 3, _ => 1);
            sim.SetTile(new Vector2Int(0, 1), m_In, 0, 0);
            sim.SetTile(new Vector2Int(1, 1), m_Crossing, 0, 0);
            sim.SetTile(new Vector2Int(2, 1), m_Out, 0, 0);  // straight through: powered
            sim.SetTile(new Vector2Int(1, 2), m_Out, 0, 1);  // on the other channel: not powered
            Run(sim, 6);
            Assert.AreEqual(1, sim.MaxInputAt(new Vector2Int(2, 1)));
            Assert.AreEqual(0, sim.MaxInputAt(new Vector2Int(1, 2)));
        }

        [Test]
        public void WireLoop_DoesNotKeepPowerForever()
        {
            var sim = Sim(4, 3, t => t <= 3 ? 1 : 0);
            sim.SetTile(new Vector2Int(0, 1), m_In, 0, 0);
            // A ring of wires next to the input, with a lamp attached.
            foreach (var c in new[] { new Vector2Int(1, 0), new Vector2Int(2, 0), new Vector2Int(1, 1), new Vector2Int(2, 1), new Vector2Int(1, 2), new Vector2Int(2, 2) })
                sim.SetTile(c, m_Wire, 0, 0);
            sim.SetTile(new Vector2Int(3, 1), m_Out, 0, 0);
            Run(sim, 5);
            Assert.AreEqual(1, sim.MaxInputAt(new Vector2Int(3, 1)));
            Run(sim, 30);
            Assert.AreEqual(0, sim.MaxInputAt(new Vector2Int(3, 1)), "power must drain away once the source is off");
        }

        [Test]
        public void Wires_ShowConnectionsForVisuals()
        {
            var sim = Sim(3, 1, _ => 1);
            sim.SetTile(new Vector2Int(0, 0), m_In, 0, 0);
            sim.SetTile(new Vector2Int(1, 0), m_Wire, 0, 0);
            Assert.IsTrue(sim.ConductorConnects(new Vector2Int(1, 0), Side.West));
            Assert.IsFalse(sim.ConductorConnects(new Vector2Int(1, 0), Side.East));
        }
    }
}
