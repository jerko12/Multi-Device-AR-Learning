using UnityEngine;

namespace CircuitAR.Grid.Tiles
{
    /// <summary>Takes voltage steps off a signal (never below 0).</summary>
    [CreateAssetMenu(menuName = "CircuitAR/Tiles/Resistor", fileName = "Resistor")]
    public class ResistorTile : DirectionalTile
    {
        [SerializeField] int dropSteps = 1;

        public override void Tick(TileIO io) => io.Out(LocalSide.Front, io.In(LocalSide.Back) - dropSteps);
    }
}
