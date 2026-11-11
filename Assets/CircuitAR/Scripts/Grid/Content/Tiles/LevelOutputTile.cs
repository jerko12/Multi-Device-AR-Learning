using UnityEngine;

namespace CircuitAR.Grid.Tiles
{
    /// <summary>A level output (lamp). Placed by the level; Config = output index. Accepts power from all sides.</summary>
    [CreateAssetMenu(menuName = "CircuitAR/Tiles/Level Output", fileName = "LevelOutput")]
    public class LevelOutputTile : TileDefinition
    {
        public override PortRole GetPort(LocalSide side) => PortRole.Input;
        public override bool Rotatable => false;
        public override bool IsLevelTile => true;
        public override TileShape Shape => TileShape.Lamp;
    }
}
