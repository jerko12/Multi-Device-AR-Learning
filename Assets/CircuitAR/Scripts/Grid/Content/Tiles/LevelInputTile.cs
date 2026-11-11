using UnityEngine;

namespace CircuitAR.Grid.Tiles
{
    /// <summary>A level input (power source). Placed by the level; Config = input index. Emits on all sides.</summary>
    [CreateAssetMenu(menuName = "CircuitAR/Tiles/Level Input", fileName = "LevelInput")]
    public class LevelInputTile : TileDefinition
    {
        public override PortRole GetPort(LocalSide side) => PortRole.Output;
        public override bool Rotatable => false;
        public override bool IsLevelTile => true;
        public override TileShape Shape => TileShape.Source;
        public override void Tick(TileIO io) => io.OutAll(io.External);
    }
}
