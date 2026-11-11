using UnityEngine;

namespace CircuitAR.Grid.Tiles
{
    /// <summary>Passes its input on 1-4 extra ticks later (the configure button changes the delay).</summary>
    [CreateAssetMenu(menuName = "CircuitAR/Tiles/Delay", fileName = "Delay")]
    public class DelayTile : DirectionalTile
    {
        const int MaxExtra = 4;
        public override int ConfigOptions => MaxExtra;
        public override string ConfigLabel(int config) => "+" + (config + 1);
        public override int MemorySize => MaxExtra + 1;

        public override void Tick(TileIO io)
        {
            int extra = io.Config + 1;
            int len = MaxExtra + 1;
            io.Memory[io.Tick % len] = io.In(LocalSide.Back);
            int past = io.Tick - extra;
            io.Out(LocalSide.Front, past < 1 ? 0 : io.Memory[past % len]);
        }
    }
}
