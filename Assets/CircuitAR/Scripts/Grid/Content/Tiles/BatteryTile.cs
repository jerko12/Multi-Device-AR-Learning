using UnityEngine;

namespace CircuitAR.Grid.Tiles
{
    /// <summary>Adds voltage steps to a signal that is ON. It boosts, it does not create power.</summary>
    [CreateAssetMenu(menuName = "CircuitAR/Tiles/Battery", fileName = "Battery")]
    public class BatteryTile : DirectionalTile
    {
        [Tooltip("Voltage steps added (1 step = 1.5 V by default).")]
        [SerializeField] int boostSteps = 1;

        public override void Tick(TileIO io)
        {
            int input = io.In(LocalSide.Back);
            io.Out(LocalSide.Front, input > 0 ? input + boostSteps : 0);
        }
    }
}
