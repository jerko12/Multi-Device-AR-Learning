using UnityEngine;

namespace CircuitAR.Grid.Tiles
{
    /// <summary>Memory: flips its output every time its input goes from OFF to ON (rising edge).</summary>
    [CreateAssetMenu(menuName = "CircuitAR/Tiles/Toggle", fileName = "Toggle")]
    public class ToggleTile : DirectionalTile
    {
        [SerializeField] int onLevel = 1;

        const int State = 0, LastInput = 1;
        public override int MemorySize => 2;

        public override void Tick(TileIO io)
        {
            bool on = io.IsOn(LocalSide.Back);
            if (on && io.Memory[LastInput] == 0) io.Memory[State] ^= 1;
            io.Memory[LastInput] = on ? 1 : 0;
            io.Out(LocalSide.Front, io.Memory[State] == 1 ? onLevel : 0);
        }
    }
}
