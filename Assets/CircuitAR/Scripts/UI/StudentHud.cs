using System.Text;
using CircuitAR.Alignment;
using CircuitAR.Grid.Interaction;
using CircuitAR.Grid.Network;
using CircuitAR.Networking;
using CircuitAR.Session;
using TMPro;
using UnityEngine;

namespace CircuitAR.UI
{
    /// <summary>
    /// Small head-locked text for the student: connection status, calibration steps, own code/colour/tools
    /// and short feedback such as "That's a Logic tile. Ask P3."
    /// </summary>
    public class StudentHud : MonoBehaviour
    {
        [SerializeField] TMP_Text text;
        [SerializeField] float feedbackSeconds = 4f;

        string m_Feedback;
        float m_FeedbackUntil;
        BoardState m_Board;
        ToolController m_Tool;

        void Update()
        {
            if (m_Board == null && BoardState.Instance != null)
            {
                m_Board = BoardState.Instance;
                m_Board.LocalFeedback += ShowFeedback;
            }
            if (m_Tool == null)
            {
                m_Tool = FindAnyObjectByType<ToolController>();
                if (m_Tool != null) m_Tool.LocalMessage += ShowFeedback;
            }
            if (text) text.text = BuildText();
        }

        void OnDestroy()
        {
            if (m_Board != null) m_Board.LocalFeedback -= ShowFeedback;
            if (m_Tool != null) m_Tool.LocalMessage -= ShowFeedback;
        }

        void ShowFeedback(string message)
        {
            m_Feedback = message;
            m_FeedbackUntil = Time.unscaledTime + feedbackSeconds;
        }

        string BuildText()
        {
            var sb = new StringBuilder();
            var boot = SessionBootstrap.Instance;
            var session = SessionManager.Instance;

            if (boot != null && !boot.IsConnected) sb.AppendLine(boot.Status);
            else if (session != null && session.TryGetLocal(out var me))
                sb.AppendLine($"You are <color=#{ColorUtility.ToHtmlStringRGB(me.Color)}><b>{me.Code}</b></color> · {session.ToolNames(me.ToolMask)}");

            var cal = TableCalibration.Instance;
            if (cal != null && cal.Current != TableCalibration.State.Calibrated) sb.AppendLine(cal.Instruction);

            if (m_Feedback != null && Time.unscaledTime < m_FeedbackUntil) sb.AppendLine($"<color=#FFD040>{m_Feedback}</color>");
            return sb.ToString();
        }
    }
}
