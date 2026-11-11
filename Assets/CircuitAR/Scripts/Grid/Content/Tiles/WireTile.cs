using UnityEngine;

namespace CircuitAR.Grid.Tiles
{
    /// <summary>Carries a signal to every connected neighbour, one cell per tick. Connects automatically.</summary>
    [CreateAssetMenu(menuName = "CircuitAR/Tiles/Wire", fileName = "Wire")]
    public class WireTile : TileDefinition
    {
        public override PortRole GetPort(LocalSide side) => PortRole.None;
        public override bool IsConductor => true;
        public override int ChannelCount => 1;
        public override int ChannelOf(LocalSide side) => 0;
        public override bool Rotatable => false;
        public override TileShape Shape => TileShape.Wire;
    }
}
