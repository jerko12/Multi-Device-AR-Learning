using UnityEngine;

namespace CircuitAR.Grid.Tiles
{
    /// <summary>ON when its input is OFF, and the other way round. Logic always outputs a fixed level.</summary>
    [CreateAssetMenu(menuName = "CircuitAR/Tiles/NOT", fileName = "NOT")]
    public class NotTile : DirectionalTile
    {
        [Tooltip("Level emitted when on (1 = 1.5 V). Logic tiles deliberately output a low, fixed level.")]
        [SerializeField] int onLevel = 1;

        public override void Tick(TileIO io) => io.Out(LocalSide.Front, io.IsOn(LocalSide.Back) ? 0 : onLevel);
    }
}
