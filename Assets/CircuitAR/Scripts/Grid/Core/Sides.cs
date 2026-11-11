using UnityEngine;

namespace CircuitAR.Grid
{
    /// <summary>World directions on the board. North = +Z (away from the A-B calibration edge), East = +X.</summary>
    public enum Side { North = 0, East = 1, South = 2, West = 3 }

    /// <summary>
    /// Directions relative to a tile. At rotation 0 a tile's Front points East (+X), so signals flow left → right.
    /// Each rotation step turns the tile 90° clockwise (seen from above).
    /// </summary>
    public enum LocalSide { Front = 0, Right = 1, Back = 2, Left = 3 }

    public enum PortRole { None, Input, Output }

    public static class Sides
    {
        public static readonly Side[] All = { Side.North, Side.East, Side.South, Side.West };
        public static readonly LocalSide[] AllLocal = { LocalSide.Front, LocalSide.Right, LocalSide.Back, LocalSide.Left };

        static readonly Vector2Int[] k_Offsets = { new(0, 1), new(1, 0), new(0, -1), new(-1, 0) };

        public static Vector2Int Offset(Side s) => k_Offsets[(int)s];
        public static Side Opposite(Side s) => (Side)(((int)s + 2) & 3);
        public static Side ToWorld(LocalSide l, int rotation) => (Side)(((int)l + 1 + rotation) & 3);
        public static LocalSide ToLocal(Side s, int rotation) => (LocalSide)(((int)s - 1 - rotation) & 3);

        /// <summary>Unity rotation for a tile visual whose front is modelled along +X.</summary>
        public static Quaternion VisualRotation(int rotation) => Quaternion.Euler(0f, 90f * (rotation & 3), 0f);
    }
}
