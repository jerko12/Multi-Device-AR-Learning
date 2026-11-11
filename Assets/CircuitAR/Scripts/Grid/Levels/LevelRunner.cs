using System.Collections.Generic;

namespace CircuitAR.Grid
{
    /// <summary>A level + its simulation + its checker. Used by the server, the level editor and the tests.</summary>
    public sealed class LevelRunner
    {
        public LevelDefinition Level { get; }
        public GridSimulation Sim { get; }
        public LevelChecker Checker { get; } = new();

        public LevelRunner(CircuitARContent content, LevelDefinition level)
        {
            Level = level;
            Sim = new GridSimulation(level.size.x, level.size.y, content.maxLevel);
            Sim.InputLevel = (i, t) => i >= 0 && i < level.inputs.Count ? level.inputs[i].LevelAt(t) : 0;
            foreach (var p in level.FixedTiles(content)) Place(p);
            Checker.Reset(level);
        }

        public void Place(PlacedTileData p) => Sim.SetTile(p.cell, p.tile, p.rotation, p.config);

        public int OutputLevel(int output) => Sim.MaxInputAt(Level.outputs[output].cell);

        public void Step()
        {
            Sim.Step();
            Checker.Step(Sim.Tick, OutputLevel);
        }

        /// <summary>Back to tick 0 with clean memory; tiles stay.</summary>
        public void Restart()
        {
            Sim.Reset();
            Checker.Reset(Level);
        }

        /// <summary>Ticks after which a test run gives up.</summary>
        public int MaxTestTicks => Level.CycleTicks * (Level.requiredCycles + 2) + Level.settleTicks;

        /// <summary>Runs a fresh simulation with the given extra tiles; true if the level gets solved.</summary>
        public static bool Solves(CircuitARContent content, LevelDefinition level, IEnumerable<PlacedTileData> tiles, out int solvedAtTick)
        {
            var runner = new LevelRunner(content, level);
            foreach (var t in tiles) runner.Place(t);
            int max = runner.MaxTestTicks;
            for (int i = 0; i < max && !runner.Checker.Solved; i++) runner.Step();
            solvedAtTick = runner.Checker.SolvedAtTick;
            return runner.Checker.Solved;
        }
    }
}
