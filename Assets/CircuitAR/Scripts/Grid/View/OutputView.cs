using System.Collections.Generic;
using CircuitAR.Grid.Network;
using CircuitAR.Session;
using TMPro;
using UnityEngine;

namespace CircuitAR.Grid.View
{
    /// <summary>
    /// A level output (lamp): a ring showing the TARGET voltage, a fill showing the ACTUAL voltage, a label with the
    /// rule ("opposite of A"), a status word, everyone's predictions, and a two-row timeline beside the board
    /// (top row = what it should do, bottom row = what it did) to reason about mismatches.
    /// </summary>
    public class OutputView : MonoBehaviour
    {
        const int TimelineLength = 24;

        BoardView m_Board;
        int m_Index;
        Renderer m_Fill;
        TextMeshPro m_Status;
        readonly List<Renderer> m_Expected = new();
        readonly List<Renderer> m_Actual = new();
        readonly List<Renderer> m_PredictionDots = new();
        readonly List<TextMeshPro> m_PredictionMarks = new();

        public void Build(BoardView board, LevelDefinition level, int index, float timelineStartX)
        {
            m_Board = board;
            m_Index = index;
            var o = level.outputs[index];
            float s = board.CellSize;

            // Target ring in the colour of the required voltage, actual fill inside.
            Viz.Primitive(PrimitiveType.Cylinder, transform, "Target", new Vector3(0, s * 0.1f, 0), new Vector3(s * 0.86f, s * 0.1f, s * 0.86f), board.UnlitMaterial, board.LevelColor(o.requiredLevel));
            Viz.Primitive(PrimitiveType.Cylinder, transform, "Gap", new Vector3(0, s * 0.11f, 0), new Vector3(s * 0.7f, s * 0.1f, s * 0.7f), board.UnlitMaterial, new Color(0.08f, 0.08f, 0.1f));
            m_Fill = Viz.Primitive(PrimitiveType.Cylinder, transform, "Fill", new Vector3(0, s * 0.2f, 0), new Vector3(s * 0.58f, s * 0.2f, s * 0.58f), board.UnlitMaterial, board.LevelColor(0)).GetComponent<Renderer>();

            // Everything else sits OUTSIDE the board, east of the lamp, so it never covers tiles:
            //   [status OK/WRONG] [predictions]
            //   [should ▮▮▮▮▮▮▮▮] should
            //   [did    ▮▮▮▮▮▮▮▮] did
            //   O2: 3 V, opposite of A
            var content = board.Board.Content;
            float w = s * 0.18f;
            float end = timelineStartX + TimelineLength * w;
            for (int i = 0; i < TimelineLength; i++)
            {
                float x = timelineStartX + (i + 0.5f) * w;
                m_Expected.Add(Viz.Box(transform, $"E{i}", new Vector3(x, s * 0.02f, s * 0.13f), new Vector3(w * 0.8f, s * 0.02f, s * 0.2f), board.UnlitMaterial, board.LevelColor(0)).GetComponent<Renderer>());
                m_Actual.Add(Viz.Box(transform, $"A{i}", new Vector3(x, s * 0.02f, -s * 0.13f), new Vector3(w * 0.8f, s * 0.02f, s * 0.2f), board.UnlitMaterial, board.LevelColor(0)).GetComponent<Renderer>());
            }
            Viz.FlatText(transform, "ShouldLabel", new Vector3(end + s * 0.55f, s * 0.03f, s * 0.13f), board.SmallFont, "should", TextAlignmentOptions.Left, s);
            Viz.FlatText(transform, "DidLabel", new Vector3(end + s * 0.55f, s * 0.03f, -s * 0.13f), board.SmallFont, "did", TextAlignmentOptions.Left, s);
            Viz.FlatText(transform, "Label", new Vector3(timelineStartX + s * 2f, s * 0.02f, -s * 0.42f), board.SmallFont,
                         $"<b>{o.label}</b>: {content.Volts(o.requiredLevel)}, {o.rule?.Describe(level) ?? "?"}", TextAlignmentOptions.Left, s * 4f);
            m_Status = Viz.FlatText(transform, "Status", new Vector3(timelineStartX + s * 0.75f, s * 0.02f, s * 0.4f), board.SmallFont, "", TextAlignmentOptions.Left, s * 1.5f);

            // Up to 4 prediction markers (one per seat colour) after the status word.
            for (int seat = 0; seat < 4; seat++)
            {
                var pos = new Vector3(timelineStartX + s * (1.7f + seat * 0.65f), s * 0.05f, s * 0.4f);
                var dot = Viz.Primitive(PrimitiveType.Sphere, transform, $"Prediction P{seat + 1}", pos, Vector3.one * s * 0.16f, board.UnlitMaterial, SessionManager.SeatColor(seat));
                m_PredictionDots.Add(dot.GetComponent<Renderer>());
                m_PredictionMarks.Add(Viz.FlatText(transform, $"PredictionMark P{seat + 1}", pos + new Vector3(s * 0.32f, 0, 0), board.SmallFont * 0.8f, "", TextAlignmentOptions.Center, s * 0.5f));
                dot.SetActive(false);
            }
        }

        public void Refresh(BoardState board, LevelDefinition level)
        {
            var o = level.outputs[m_Index];
            int actual = board.OutputActual(m_Index);
            Viz.Tint(m_Fill, m_Board.LevelColor(actual));

            var status = board.OutputStatusOf(m_Index);
            m_Status.text = status switch
            {
                OutputStatus.Correct => "<color=#3CE07A>OK</color>",
                OutputStatus.Wrong => "<color=#FF5A5A>WRONG</color>",
                OutputStatus.TooLow => "<color=#FFB040>TOO LOW</color>",
                OutputStatus.TooHigh => "<color=#FF5A5A>TOO HIGH</color>",
                _ => "",
            };

            for (int i = 0; i < m_Actual.Count; i++)
            {
                bool has = board.OutputAgo(m_Index, i, out int a, out bool e);
                Viz.Tint(m_Actual[i], has ? m_Board.LevelColor(a) : m_Board.LevelColor(0) * 0.6f);
                Viz.Tint(m_Expected[i], has ? m_Board.LevelColor(e ? o.requiredLevel : 0) : m_Board.LevelColor(0) * 0.6f);
            }

            for (int seat = 0; seat < m_PredictionDots.Count; seat++)
            {
                bool has = board.TryGetPrediction(seat, m_Index, out byte v);
                m_PredictionDots[seat].gameObject.SetActive(has);
                m_PredictionMarks[seat].text = has ? (v == 1 ? "<color=#3CE07A>works</color>" : "<color=#FF5A5A>fails</color>") : "";
            }
        }
    }
}
