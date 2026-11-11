using UnityEngine;

namespace CircuitAR.Grid.Tiles
{
    [CreateAssetMenu(menuName = "CircuitAR/Tiles/AND", fileName = "AND")]
    public class AndTile : TwoInputGateTile
    {
        protected override bool Evaluate(bool a, bool b) => a && b;
    }
}
