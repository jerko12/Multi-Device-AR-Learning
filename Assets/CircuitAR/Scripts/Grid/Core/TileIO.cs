using UnityEngine;

namespace CircuitAR.Grid
{
    /// <summary>
    /// What a tile sees and writes during one tick. All sides are LOCAL (Front/Right/Back/Left), so tile code never
    /// has to care about rotation. Levels are voltage steps: 0 = off, 1 = 1.5 V, 2 = 3 V, ...
    /// </summary>
    public sealed class TileIO
    {
        internal readonly int[] Inputs = new int[4];
        internal readonly int[] Outputs = new int[4];

        /// <summary>Current tick number (starts at 1 after a reset).</summary>
        public int Tick { get; internal set; }
        /// <summary>The tile's setting (e.g. the delay length). Changed by the owner with the configure button.</summary>
        public int Config { get; internal set; }
        /// <summary>Persistent memory for this placed tile (size = <see cref="TileDefinition.MemorySize"/>). Cleared on reset.</summary>
        public int[] Memory { get; internal set; }
        /// <summary>Highest voltage step allowed on the board.</summary>
        public int MaxLevel { get; internal set; }
        /// <summary>Value provided by the level (used by level input tiles: the input's level this tick, or 0).</summary>
        public int External { get; internal set; }

        public int In(LocalSide side) => Inputs[(int)side];
        public bool IsOn(LocalSide side) => Inputs[(int)side] > 0;

        public int MaxInput()
        {
            int m = 0;
            for (int i = 0; i < 4; i++) if (Inputs[i] > m) m = Inputs[i];
            return m;
        }

        public void Out(LocalSide side, int level) => Outputs[(int)side] = Mathf.Clamp(level, 0, MaxLevel);

        public void OutAll(int level)
        {
            for (int i = 0; i < 4; i++) Outputs[i] = Mathf.Clamp(level, 0, MaxLevel);
        }

        internal void ClearOutputs()
        {
            for (int i = 0; i < 4; i++) Outputs[i] = 0;
        }
    }
}
