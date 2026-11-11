using System.Collections.Generic;
using CircuitAR.Session;
using TMPro;
using UnityEngine;

namespace CircuitAR.Grid.View
{
    /// <summary>
    /// Visual for one placed tile. Built in "cell units" (a cell is 1×1) under a root scaled to the cell size.
    /// Uses the tile's prefab if it has one, otherwise a clean default look per <see cref="TileShape"/>.
    /// Signal parts glow in the colour of their voltage level and pulse when the level rises.
    /// </summary>
    public class TileView : MonoBehaviour
    {
        struct SignalPart
        {
            public Renderer Renderer;
            public int Channel; // 0/1 for wires, 0 = output LED for components
            public Vector3 BaseScale;
            public bool ScaleWidth;
        }

        BoardView m_Board;
        public TileDefinition Definition { get; private set; }
        public Vector2Int Cell { get; private set; }
        public int Rotation { get; private set; }
        public int Config { get; private set; }
        public int Seat { get; private set; }

        readonly List<SignalPart> m_Signal = new();
        Transform m_Oriented;
        Transform m_ArmsRoot;
        TextMeshPro m_Label;
        bool m_Ghost;
        readonly int[] m_LastLevel = new int[2];
        readonly float[] m_Pulse = new float[2];

        public void Build(BoardView board, TileDefinition def, Vector2Int cell, int rotation, int config, int seat, bool ghost = false)
        {
            m_Board = board;
            Definition = def;
            Cell = cell;
            Rotation = rotation;
            Config = config;
            Seat = seat;
            m_Ghost = ghost;

            foreach (Transform c in transform) Destroy(c.gameObject);
            m_Signal.Clear();

            transform.localScale = Vector3.one * board.CellSize;
            m_Oriented = new GameObject("Oriented").transform;
            m_Oriented.SetParent(transform, false);
            m_Oriented.localRotation = Sides.VisualRotation(rotation);

            var lit = ghost ? board.GhostMaterial : board.LitMaterial;
            var unlit = ghost ? board.GhostMaterial : board.UnlitMaterial;

            // Owner plate: the colour of the student who placed it ("colours that show who did what").
            var seatColor = seat >= 0 ? SessionManager.SeatColor(seat) : new Color(0.5f, 0.5f, 0.55f);
            if (!def.IsConductor)
                Viz.Box(transform, "Owner", new Vector3(0, 0.02f, 0), new Vector3(0.94f, 0.04f, 0.94f), unlit, Color.Lerp(seatColor, Color.black, 0.15f));

            if (def.VisualPrefab != null)
            {
                var v = Instantiate(def.VisualPrefab, m_Oriented, false);
                v.name = "Visual";
                if (ghost) foreach (var r in v.GetComponentsInChildren<Renderer>()) r.sharedMaterial = board.GhostMaterial;
            }
            else
            {
                switch (def.Shape)
                {
                    case TileShape.Wire: m_ArmsRoot = new GameObject("Arms").transform; m_ArmsRoot.SetParent(transform, false); RefreshArms(); break;
                    case TileShape.Crossing: BuildCrossing(unlit, seatColor); break;
                    default: BuildBlock(def, lit, unlit); break;
                }
            }

            if (ghost) foreach (var r in GetComponentsInChildren<Renderer>()) Viz.Tint(r, board.GhostColor);
        }

        void BuildBlock(TileDefinition def, Material lit, Material unlit)
        {
            Viz.Box(m_Oriented, "Body", new Vector3(-0.04f, 0.2f, 0), new Vector3(0.66f, 0.32f, 0.7f), lit, def.BodyColor);

            // Port markers: dark notches on input sides, a glowing LED on output sides.
            foreach (var side in Sides.AllLocal)
            {
                var role = def.GetPort(side);
                if (role == PortRole.None) continue;
                var dir = LocalDir(side);
                if (role == PortRole.Input)
                    Viz.Box(m_Oriented, $"In {side}", dir * 0.4f + new Vector3(0, 0.12f, 0), Abs(dir) * 0.12f + Perp(dir) * 0.3f + Vector3.up * 0.12f, unlit, new Color(0.12f, 0.12f, 0.14f));
                else
                {
                    var led = Viz.Box(m_Oriented, $"Out {side}", dir * 0.4f + new Vector3(0, 0.14f, 0), Abs(dir) * 0.16f + Perp(dir) * 0.34f + Vector3.up * 0.16f, unlit, m_Board.LevelColor(0));
                    m_Signal.Add(new SignalPart { Renderer = led.GetComponent<Renderer>(), Channel = 0, BaseScale = led.transform.localScale });
                }
            }

            // Label stays unrotated so it is always readable.
            float font = m_Board.LabelFont / m_Board.CellSize;
            m_Label = Viz.FlatText(transform, "Label", new Vector3(-0.02f, 0.37f, 0), font, LabelText(def, Config),
                                   TextAlignmentOptions.Center, 0.62f);
            m_Label.rectTransform.sizeDelta = new Vector2(0.62f, 0.5f);
            m_Label.enableAutoSizing = true;
            m_Label.fontSizeMax = font;
            m_Label.fontSizeMin = font * 0.3f;
            m_Label.color = new Color(0.1f, 0.1f, 0.12f);
        }

        void BuildCrossing(Material unlit, Color seatColor)
        {
            Viz.Box(transform, "Owner", new Vector3(0, 0.01f, 0), new Vector3(0.3f, 0.02f, 0.3f), unlit, seatColor);
            var a = Viz.Box(transform, "Channel A", new Vector3(0, 0.06f, 0), new Vector3(1f, 0.08f, 0.14f), unlit, m_Board.LevelColor(0));
            var b = Viz.Box(transform, "Channel B", new Vector3(0, 0.2f, 0), new Vector3(0.14f, 0.08f, 1f), unlit, m_Board.LevelColor(0));
            Viz.Box(transform, "Bridge L", new Vector3(0, 0.12f, 0.36f), new Vector3(0.14f, 0.16f, 0.06f), unlit, m_Board.LevelColor(0) * 0.8f);
            Viz.Box(transform, "Bridge R", new Vector3(0, 0.12f, -0.36f), new Vector3(0.14f, 0.16f, 0.06f), unlit, m_Board.LevelColor(0) * 0.8f);
            m_Signal.Add(new SignalPart { Renderer = a.GetComponent<Renderer>(), Channel = 0, BaseScale = a.transform.localScale });
            m_Signal.Add(new SignalPart { Renderer = b.GetComponent<Renderer>(), Channel = 1, BaseScale = b.transform.localScale });
        }

        /// <summary>Wires: rebuild the arms towards connected neighbours (call when the layout changes).</summary>
        public void RefreshArms()
        {
            if (m_ArmsRoot == null) return;
            foreach (Transform c in m_ArmsRoot) Destroy(c.gameObject);
            m_Signal.RemoveAll(s => s.Renderer == null || s.Renderer.transform.parent == m_ArmsRoot);

            var mat = m_Ghost ? m_Board.GhostMaterial : m_Board.UnlitMaterial;
            var color = m_Ghost ? m_Board.GhostColor : m_Board.LevelColor(0);
            var hub = Viz.Box(m_ArmsRoot, "Hub", new Vector3(0, 0.06f, 0), new Vector3(0.24f, 0.1f, 0.24f), mat, color);
            m_Signal.Add(new SignalPart { Renderer = hub.GetComponent<Renderer>(), Channel = 0, BaseScale = hub.transform.localScale });

            var layout = m_Board.Board != null ? m_Board.Board.Layout : null;
            foreach (var side in Sides.All)
            {
                bool connected = !m_Ghost && layout != null && layout.ConductorConnects(Cell, side);
                if (!connected) continue;
                var off = Sides.Offset(side);
                var dir = new Vector3(off.x, 0, off.y);
                var size = Abs(dir) * 0.5f + Perp(dir) * 0.14f + Vector3.up * 0.08f;
                var arm = Viz.Box(m_ArmsRoot, $"Arm {side}", dir * 0.25f + new Vector3(0, 0.06f, 0), size, mat, color);
                m_Signal.Add(new SignalPart { Renderer = arm.GetComponent<Renderer>(), Channel = 0, BaseScale = arm.transform.localScale, ScaleWidth = true });
            }
        }

        public void SetConfig(int config)
        {
            Config = config;
            if (m_Label) m_Label.text = LabelText(Definition, config);
        }

        /// <summary>a/b as sent by the server: wires = channel levels, components = (max out, max in).</summary>
        public void SetSignal(int a, int b)
        {
            int[] levels = { a, Definition.IsConductor ? b : 0 };
            for (int ch = 0; ch < 2; ch++)
            {
                if (levels[ch] > m_LastLevel[ch]) m_Pulse[ch] = 1f;
                m_LastLevel[ch] = levels[ch];
            }
            foreach (var s in m_Signal)
                if (s.Renderer) Viz.Tint(s.Renderer, m_Board.LevelColor(levels[s.Channel]));
        }

        void Update()
        {
            if (m_Ghost) return;
            for (int ch = 0; ch < 2; ch++) m_Pulse[ch] = Mathf.MoveTowards(m_Pulse[ch], 0f, Time.deltaTime * 5f);
            foreach (var s in m_Signal)
            {
                if (!s.Renderer) continue;
                // Thicker with higher voltage, plus a short pulse when power arrives.
                float k = 1f + 0.18f * m_LastLevel[s.Channel] + 0.35f * m_Pulse[s.Channel];
                var scale = s.BaseScale;
                if (s.ScaleWidth)
                {
                    bool alongX = scale.x > scale.z;
                    if (alongX) scale.z *= k; else scale.x *= k;
                    scale.y *= Mathf.Lerp(1f, k, 0.5f);
                }
                else scale.y *= Mathf.Lerp(1f, k, 0.5f);
                s.Renderer.transform.localScale = scale;
            }
        }

        static string LabelText(TileDefinition def, int config)
        {
            var extra = def.ConfigLabel(config);
            return string.IsNullOrEmpty(extra) ? def.ShortLabel : $"{def.ShortLabel} {extra}";
        }

        static Vector3 LocalDir(LocalSide s) => s switch
        {
            LocalSide.Front => Vector3.right,
            LocalSide.Back => Vector3.left,
            LocalSide.Left => Vector3.forward,
            _ => Vector3.back,
        };

        static Vector3 Abs(Vector3 v) => new(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
        static Vector3 Perp(Vector3 dir) => Mathf.Abs(dir.x) > 0.5f ? Vector3.forward : Vector3.right;
    }
}
