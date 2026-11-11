using System;
using System.Collections.Generic;
using UnityEngine;

namespace CircuitAR.Grid
{
    /// <summary>A power source on the board edge that switches on/off in a fixed pattern (ticks start at 1).</summary>
    [Serializable]
    public class LevelInput
    {
        public string label = "A";
        public Vector2Int cell;
        [Tooltip("Voltage steps when on (1 = 1.5 V).")]
        [Min(1)] public int level = 1;
        public bool alwaysOn;
        [Min(1)] public int onTicks = 16;
        [Min(1)] public int offTicks = 16;
        [Tooltip("Shifts the pattern: the input starts this many ticks into its cycle.")]
        [Min(0)] public int phase;

        public int Period => alwaysOn ? 1 : onTicks + offTicks;

        public bool IsOn(int tick)
        {
            if (tick < 1) return false;
            if (alwaysOn) return true;
            int t = (tick - 1 + phase) % Period;
            return t < onTicks;
        }

        public int LevelAt(int tick) => IsOn(tick) ? level : 0;
    }

    /// <summary>A lamp on the board edge with a required voltage and a behaviour rule.</summary>
    [Serializable]
    public class LevelOutput
    {
        public string label = "O1";
        public Vector2Int cell;
        [Tooltip("Voltage steps needed when the lamp should be on (2 = 3 V).")]
        [Min(1)] public int requiredLevel = 2;
        [SerializeReference] public ExpectationRule rule = new FollowRule();
    }

    [Serializable]
    public struct PlacedTileData
    {
        public TileDefinition tile;
        public Vector2Int cell;
        [Range(0, 3)] public int rotation;
        public int config;

        public PlacedTileData(TileDefinition tile, int x, int y, int rotation = 0, int config = 0)
        {
            this.tile = tile;
            cell = new Vector2Int(x, y);
            this.rotation = rotation;
            this.config = config;
        }
    }

    [Serializable]
    public struct InventoryEntry
    {
        public TileDefinition tile;
        [Tooltip("-1 = unlimited")] public int count;

        public InventoryEntry(TileDefinition tile, int count)
        {
            this.tile = tile;
            this.count = count;
        }
    }

    /// <summary>
    /// One puzzle. Create via Assets → Create → CircuitAR → Level and add it to CircuitARContent.levels.
    /// The inspector has a clickable grid to place inputs, outputs, blocked cells and a reference solution.
    /// </summary>
    [CreateAssetMenu(menuName = "CircuitAR/Level", fileName = "Level")]
    public class LevelDefinition : ScriptableObject
    {
        public string title = "New level";
        [TextArea(2, 4)] public string goal = "Connect the inputs to the outputs.";
        public Vector2Int size = new(8, 6);
        public List<Vector2Int> blocked = new();
        public List<LevelInput> inputs = new();
        public List<LevelOutput> outputs = new();

        [Tooltip("Tiles students may place. Tiles NOT listed are not available in this level. Count -1 = unlimited.")]
        public List<InventoryEntry> inventory = new();
        [Tooltip("Fixed tiles that are part of the level and cannot be removed.")]
        public List<PlacedTileData> prefilled = new();
        [Tooltip("A known solution, used by the 'Test solution' button and the automated tests. Never shown to students.")]
        public List<PlacedTileData> referenceSolution = new();

        [Header("Checking")]
        [Tooltip("Outputs are only checked once all inputs have been stable this many ticks (lets signals arrive). Must be longer than the slowest path.")]
        [Min(1)] public int settleTicks = 12;
        [Tooltip("How many full input cycles in a row must be correct.")]
        [Min(1)] public int requiredCycles = 2;
        [Tooltip("0 = automatic (least common multiple of the input periods).")]
        [Min(0)] public int cycleTicksOverride;

        public int CycleTicks
        {
            get
            {
                if (cycleTicksOverride > 0) return cycleTicksOverride;
                int lcm = 1;
                foreach (var i in inputs) lcm = Lcm(lcm, i.Period);
                return Mathf.Max(lcm, 1);
            }
        }

        /// <summary>-1 unlimited, 0 not available, n = limit.</summary>
        public int InventoryCount(TileDefinition tile)
        {
            foreach (var e in inventory) if (e.tile == tile) return e.count;
            return 0;
        }

        public bool InBounds(Vector2Int c) => c.x >= 0 && c.y >= 0 && c.x < size.x && c.y < size.y;
        public bool IsBlocked(Vector2Int c) => blocked.Contains(c);
        public int InputAt(Vector2Int c) => inputs.FindIndex(i => i.cell == c);
        public int OutputAt(Vector2Int c) => outputs.FindIndex(o => o.cell == c);

        /// <summary>Inputs, outputs and prefilled tiles, i.e. everything that is on the board before students start.</summary>
        public IEnumerable<PlacedTileData> FixedTiles(CircuitARContent content)
        {
            for (int i = 0; i < inputs.Count; i++) yield return new PlacedTileData(content.inputTile, inputs[i].cell.x, inputs[i].cell.y, 0, i);
            for (int i = 0; i < outputs.Count; i++) yield return new PlacedTileData(content.outputTile, outputs[i].cell.x, outputs[i].cell.y, 0, i);
            foreach (var p in prefilled) yield return p;
        }

        public bool IsFixedCell(Vector2Int c) =>
            InputAt(c) >= 0 || OutputAt(c) >= 0 || prefilled.Exists(p => p.cell == c);

        /// <summary>Problems a designer should fix (shown in the inspector).</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            var used = new HashSet<Vector2Int>();
            void Check(Vector2Int c, string what)
            {
                if (!InBounds(c)) problems.Add($"{what} at {c} is outside the grid.");
                else if (!used.Add(c)) problems.Add($"{what} at {c} overlaps something else.");
                if (IsBlocked(c)) problems.Add($"{what} at {c} is on a blocked cell.");
            }
            if (size.x * size.y > 225) problems.Add("Grid is too big (max 225 cells).");
            if (inputs.Count == 0) problems.Add("No inputs.");
            if (outputs.Count == 0) problems.Add("No outputs.");
            foreach (var i in inputs) Check(i.cell, $"Input {i.label}");
            foreach (var o in outputs)
            {
                Check(o.cell, $"Output {o.label}");
                if (o.rule == null) problems.Add($"Output {o.label} has no rule.");
            }
            foreach (var p in prefilled) { if (p.tile == null) problems.Add("Prefilled entry without tile."); else Check(p.cell, $"Prefilled {p.tile.name}"); }
            foreach (var p in referenceSolution)
            {
                if (p.tile == null) { problems.Add("Solution entry without tile."); continue; }
                if (!InBounds(p.cell) || used.Contains(p.cell) || IsBlocked(p.cell)) problems.Add($"Solution tile {p.tile.name} at {p.cell} is not on a free cell.");
            }
            return problems;
        }

        static int Gcd(int a, int b) { while (b != 0) (a, b) = (b, a % b); return Mathf.Abs(a); }
        static int Lcm(int a, int b) => a / Gcd(a, b) * b;
    }
}
