using System.Collections.Generic;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// Sizes and positions on the board, in board coordinates: x to the right, y towards the far side, origin in the centre.
    /// In the board's local space that is (x, height, y). These 2D coordinates are what the pointer sync sends.
    /// </summary>
    public static class BoardLayout
    {
        public const float Width = 0.60f, Depth = 0.40f, Thickness = 0.018f;
        public const float Spacing = 0.075f;
        /// <summary>The grid sits a little towards the far side, leaving a strip for the buttons at the front.</summary>
        public const float GridCentreY = 0.03f;
        public const float FrontStripY = -0.158f;
        public const float FarStripY = 0.178f;

        public enum Button { Test, Undo, Pin, Guide, Flow }
        public const int ButtonCount = 5;

        public static readonly Vector2[] ButtonPos =
        {
            // Test, Undo, Pin, Guide, Flow. (The pause lives on the researcher's laptop only.)
            new Vector2(0f, FrontStripY), new Vector2(-0.165f, FrontStripY),
            new Vector2(0.235f, FrontStripY), new Vector2(-0.245f, FrontStripY), new Vector2(-0.085f, FrontStripY),
        };
        public const float ButtonRadius = 0.03f;

        static readonly List<(int a, int b)> s_Edges = BuildEdges();

        public static Vector2 NodePos(int node) =>
            new Vector2((Grid.Col(node) - (Grid.Cols - 1) * 0.5f) * Spacing, GridCentreY + ((Grid.Rows - 1) * 0.5f - Grid.Row(node)) * Spacing);

        public static Vector3 Local(Vector2 p, float height = 0f) => new Vector3(p.x, height, p.y);
        public static Vector2 Flat(Vector3 local) => new Vector2(local.x, local.z);

        public static Vector2 SeatMarker(int seat) => new Vector2(-0.21f + 0.14f * seat, FarStripY);

        public static bool Inside(Vector2 p, float margin = 0f) =>
            Mathf.Abs(p.x) <= Width * 0.5f + margin && Mathf.Abs(p.y) <= Depth * 0.5f + margin;

        public static int NearestNode(Vector2 p, out float distance)
        {
            int best = -1;
            distance = float.MaxValue;
            for (int n = 0; n < Grid.NodeCount; n++)
            {
                float d = Vector2.Distance(p, NodePos(n));
                if (d < distance) { distance = d; best = n; }
            }
            return best;
        }

        /// <summary>The pair of neighbouring points whose middle is closest: where a resistor, battery or switch lands.</summary>
        public static bool NearestEdge(Vector2 p, out int a, out int b, out float distance)
        {
            a = b = -1;
            distance = float.MaxValue;
            foreach (var edge in s_Edges)
            {
                float d = Vector2.Distance(p, (NodePos(edge.a) + NodePos(edge.b)) * 0.5f);
                if (d < distance) { distance = d; a = edge.a; b = edge.b; }
            }
            return a >= 0;
        }

        public static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float len2 = ab.sqrMagnitude;
            float t = len2 < 1e-9f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
            return Vector2.Distance(p, a + ab * t);
        }

        /// <summary>Where the voltmeter's display sits: beside the span it measures, so it does not cover the part.</summary>
        public static Vector2 MeterBodyPos(int a, int b)
        {
            Vector2 pa = NodePos(a), pb = NodePos(b), mid = (pa + pb) * 0.5f;
            var dir = (pb - pa).normalized;
            bool mostlyHorizontal = Mathf.Abs(dir.x) >= Mathf.Abs(dir.y);
            var pos = mid + (mostlyHorizontal ? new Vector2(0f, -0.047f) : new Vector2(0.06f, 0f));
            pos.x = Mathf.Clamp(pos.x, -Width * 0.5f + 0.04f, Width * 0.5f - 0.04f);
            pos.y = Mathf.Clamp(pos.y, -0.11f, Depth * 0.5f - 0.03f);
            return pos;
        }

        static List<(int, int)> BuildEdges()
        {
            var edges = new List<(int, int)>();
            for (int a = 0; a < Grid.NodeCount; a++)
                for (int b = a + 1; b < Grid.NodeCount; b++)
                    if (Grid.Adjacent(a, b))
                    {
                        byte x = (byte)a, y = (byte)b;
                        Grid.Order(ref x, ref y);
                        edges.Add((x, y));
                    }
            return edges;
        }
    }
}
