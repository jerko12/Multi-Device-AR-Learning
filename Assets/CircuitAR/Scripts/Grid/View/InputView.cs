using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace CircuitAR.Grid.View
{
    /// <summary>A level input: a source block with its name/voltage, and a timeline of its on/off pattern beside the board.</summary>
    public class InputView : MonoBehaviour
    {
        const int TimelineLength = 24;

        BoardView m_Board;
        LevelInput m_Input;
        Renderer m_Led;
        readonly List<Renderer> m_Timeline = new();

        public void Build(BoardView board, LevelInput input, float timelineStartX)
        {
            m_Board = board;
            m_Input = input;
            float s = board.CellSize;

            Viz.Box(transform, "Body", new Vector3(0, s * 0.18f, 0), new Vector3(s * 0.8f, s * 0.36f, s * 0.8f), board.LitMaterial, new Color(0.25f, 0.27f, 0.32f));
            m_Led = Viz.Box(transform, "Led", new Vector3(0, s * 0.38f, 0), new Vector3(s * 0.5f, s * 0.06f, s * 0.5f), board.UnlitMaterial, board.LevelColor(0)).GetComponent<Renderer>();
            Viz.FlatText(transform, "Name", new Vector3(0, s * 0.42f, 0), board.LabelFont * 1.2f, input.label, TextAlignmentOptions.Center, s)
               .color = new Color(0.08f, 0.08f, 0.1f);
            Viz.FlatText(transform, "Volts", new Vector3(0, s * 0.08f, -s * 0.62f), board.SmallFont,
                         $"{input.label}: {board.Board.Content.Volts(input.level)}", TextAlignmentOptions.Center, s * 2f);

            // Timeline outside the board on the west side: newest tick nearest the board.
            float w = s * 0.18f;
            for (int i = 0; i < TimelineLength; i++)
            {
                var q = Viz.Box(transform, $"T{i}", new Vector3(timelineStartX - (i + 0.5f) * w, s * 0.02f, 0), new Vector3(w * 0.8f, s * 0.02f, s * 0.3f), board.UnlitMaterial, board.LevelColor(0));
                m_Timeline.Add(q.GetComponent<Renderer>());
            }
            Viz.FlatText(transform, "TimelineLabel", new Vector3(timelineStartX - TimelineLength * w * 0.5f, s * 0.03f, -s * 0.35f),
                         board.SmallFont, "input pattern (now >)", TextAlignmentOptions.Center, TimelineLength * w);
        }

        public void Refresh(int tick)
        {
            if (m_Input == null) return;
            Viz.Tint(m_Led, m_Board.LevelColor(m_Input.LevelAt(tick)));
            for (int i = 0; i < m_Timeline.Count; i++)
            {
                int t = tick - i;
                Viz.Tint(m_Timeline[i], t < 1 ? m_Board.LevelColor(0) * 0.6f : m_Board.LevelColor(m_Input.LevelAt(t)));
            }
        }
    }
}
