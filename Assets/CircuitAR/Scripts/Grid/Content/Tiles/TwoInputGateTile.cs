using UnityEngine;

namespace CircuitAR.Grid.Tiles
{
    /// <summary>Helper base for gates with inputs on the Left and Right side and the output at the Front.</summary>
    public abstract class TwoInputGateTile : TileDefinition
    {
        [Tooltip("Level emitted when on (1 = 1.5 V).")]
        [SerializeField] int onLevel = 1;

        public override PortRole GetPort(LocalSide side)
        {
            if (side == LocalSide.Left || side == LocalSide.Right) return PortRole.Input;
            if (side == LocalSide.Front) return PortRole.Output;
            return PortRole.None;
        }

        protected abstract bool Evaluate(bool a, bool b);

        public override void Tick(TileIO io) =>
            io.Out(LocalSide.Front, Evaluate(io.IsOn(LocalSide.Left), io.IsOn(LocalSide.Right)) ? onLevel : 0);
    }
}
