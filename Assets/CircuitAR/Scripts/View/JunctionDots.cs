using System.Collections.Generic;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// A solder dot on every snap point where three or more connections meet, as on a circuit diagram.
    /// A long wire is connected to every point it passes over, so this shows a wire joining it mid-way,
    /// and also a long wire that runs over a part's end without the player meaning it to.
    /// </summary>
    public class JunctionDots
    {
        readonly Transform m_Root;
        readonly GameObject[] m_Dots = new GameObject[Grid.NodeCount];
        readonly int[] m_Count = new int[Grid.NodeCount];
        readonly List<int> m_Path = new List<int>();

        public JunctionDots(Transform root) => m_Root = root;

        /// <summary>For each node, how many wire stretches and part ends meet there.</summary>
        public static void Count(IReadOnlyList<Part> parts, int[] count, List<int> path)
        {
            System.Array.Clear(count, 0, count.Length);
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (!Tools.IsElectrical(p.Type) || p.A == p.B) continue;
                if (p.Type == PartType.Wire) Grid.Path(p.A, p.B, path);
                else { path.Clear(); path.Add(p.A); path.Add(p.B); }
                for (int k = 0; k + 1 < path.Count; k++)
                {
                    count[path[k]]++;
                    count[path[k + 1]]++;
                }
            }
        }

        public void Sync(IReadOnlyList<Part> parts, bool animate)
        {
            if (m_Root == null) return;
            Count(parts, m_Count, m_Path);
            for (int n = 0; n < Grid.NodeCount; n++)
            {
                bool show = m_Count[n] >= 3 && !Grid.IsTerminal(n); // terminals are big enough to show their own joins
                var dot = m_Dots[n];
                if (show && dot == null)
                {
                    dot = Shapes.Disc(m_Root, "Junction " + Grid.Name(n), BoardLayout.Local(BoardLayout.NodePos(n), 0.0006f), 0.02f, 0.009f, Palette.Graphite);
                    m_Dots[n] = dot;
                    if (animate) Anim.Pop(dot.transform, 0.18f, 0.5f);
                }
                else if (!show && dot != null)
                {
                    m_Dots[n] = null;
                    if (animate) Anim.Shrink(dot); else Object.Destroy(dot);
                }
            }
        }
    }
}
