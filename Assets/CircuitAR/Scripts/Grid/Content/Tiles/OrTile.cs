using UnityEngine;

namespace CircuitAR.Grid.Tiles
{
    [CreateAssetMenu(menuName = "CircuitAR/Tiles/OR", fileName = "OR")]
    public class OrTile : TwoInputGateTile
    {
        protected override bool Evaluate(bool a, bool b) => a || b;
    }
}
