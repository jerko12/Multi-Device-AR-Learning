using System.Collections.Generic;
using CircuitAR.Grid.Network;
using TMPro;
using UnityEngine;

namespace CircuitAR.Grid.View
{
    /// <summary>
    /// The multimeter reading, visible to everyone: a marker on the measured cell and a small upright panel with the
    /// voltage and a bar graph of the last ticks. Shared on purpose so the group looks at the same thing.
    /// </summary>
    public class ProbeView : MonoBehaviour
    {
        const int Bars = 16;

        BoardView m_Board;
        Transform m_Panel;
        TextMeshPro m_Text;
        readonly List<Renderer> m_Marker = new();
        readonly List<Renderer> m_Bars = new();

        public void Build(BoardView board)
        {
            m_Board = board;
            float s = board.CellSize;
            // Outline frame around the measured cell (does not hide the tile).
            for (int i = 0; i < 4; i++)
            {
                var off = Sides.Offset((Side)i);
                var dir = new Vector3(off.x, 0, off.y);
                var size = new Vector3(Mathf.Abs(dir.z) > 0 ? s * 1.08f : s * 0.06f, s * 0.08f, Mathf.Abs(dir.x) > 0 ? s * 1.08f : s * 0.06f);
                m_Marker.Add(Viz.Box(transform, $"Frame{i}", dir * s * 0.51f + new Vector3(0, s * 0.1f, 0), size, board.UnlitMaterial, Color.white).GetComponent<Renderer>());
            }

            m_Panel = new GameObject("Panel").transform;
            m_Panel.SetParent(transform, false);
            m_Panel.localPosition = new Vector3(0, s * 2.4f, 0);
            Viz.Box(m_Panel, "Background", new Vector3(0, 0, s * 0.01f), new Vector3(s * 2.0f, s * 1.3f, s * 0.02f), board.UnlitMaterial, new Color(0.08f, 0.09f, 0.11f));

            var go = new GameObject("Reading");
            go.transform.SetParent(m_Panel, false);
            go.transform.localPosition = new Vector3(0, s * 0.3f, -s * 0.06f);
            m_Text = go.AddComponent<TextMeshPro>();
            m_Text.fontSize = board.LabelFont * 1.4f;
            m_Text.alignment = TextAlignmentOptions.Center;
            m_Text.textWrappingMode = TextWrappingModes.NoWrap;
            m_Text.rectTransform.sizeDelta = new Vector2(s * 2.5f, s * 0.6f);

            float w = s * 1.8f / Bars;
            for (int i = 0; i < Bars; i++)
            {
                var bar = Viz.Box(m_Panel, $"Bar{i}", new Vector3(s * 0.9f - (i + 0.5f) * w, -s * 0.35f, -s * 0.03f), new Vector3(w * 0.75f, s * 0.05f, s * 0.02f), board.UnlitMaterial, board.LevelColor(0));
                m_Bars.Add(bar.GetComponent<Renderer>());
            }
            gameObject.SetActive(false);
        }

        public void Refresh(BoardState board)
        {
            if (board.ProbeCell.Value < 0) { gameObject.SetActive(false); return; }
            var cell = BoardState.UnpackCell(board.ProbeCell.Value);
            gameObject.SetActive(true);
            transform.localPosition = m_Board.CellToLocal(cell);

            int now = board.CellLevelAgo(cell, 0);
            m_Text.text = board.Content.Volts(now);
            m_Text.color = m_Board.LevelColor(Mathf.Max(now, 1));

            float s = m_Board.CellSize;
            for (int i = 0; i < m_Bars.Count; i++)
            {
                int lvl = board.CellLevelAgo(cell, i);
                float h = s * (0.05f + 0.15f * lvl);
                var t = m_Bars[i].transform;
                t.localScale = new Vector3(t.localScale.x, h, t.localScale.z);
                t.localPosition = new Vector3(t.localPosition.x, -s * 0.6f + h * 0.5f, -s * 0.03f);
                Viz.Tint(m_Bars[i], m_Board.LevelColor(lvl));
            }
        }

        void LateUpdate()
        {
            var cam = Camera.main;
            if (!cam || m_Panel == null) return;
            var dir = m_Panel.position - cam.transform.position;
            dir.y = 0;
            if (dir.sqrMagnitude > 1e-6f) m_Panel.rotation = Quaternion.LookRotation(dir);
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 6f);
            foreach (var r in m_Marker) Viz.Tint(r, Color.Lerp(new Color(1, 1, 1), new Color(0.4f, 0.9f, 1f), pulse));
        }
    }
}
