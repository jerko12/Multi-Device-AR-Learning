using UnityEngine;

namespace CircuitAR.Grid.Tiles
{
    /// <summary>Two wires crossing without touching: Front-Back is one channel, Left-Right the other.</summary>
    [CreateAssetMenu(menuName = "CircuitAR/Tiles/Crossing", fileName = "Crossing")]
    public class CrossingTile : TileDefinition
    {
        public override PortRole GetPort(LocalSide side) => PortRole.None;
        public override bool IsConductor => true;
        public override int ChannelCount => 2;
        public override int ChannelOf(LocalSide side) => side == LocalSide.Front || side == LocalSide.Back ? 0 : 1;
        public override bool Rotatable => false;
        public override TileShape Shape => TileShape.Crossing;
    }
}
