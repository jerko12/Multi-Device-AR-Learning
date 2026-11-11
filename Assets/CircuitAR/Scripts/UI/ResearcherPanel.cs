using System.Globalization;
using CircuitAR.Grid;
using CircuitAR.Grid.Network;
using CircuitAR.Logging;
using CircuitAR.Networking;
using CircuitAR.Session;
using UnityEngine;

namespace CircuitAR.UI
{
    /// <summary>
    /// Researcher-only control panel on the laptop (IMGUI on purpose: it is a lab tool, never seen by participants).
    /// Level selection, time controls, design-element switches, tool assignment and the live log.
    /// </summary>
    public class ResearcherPanel : MonoBehaviour
    {
        [SerializeField] float width = 460f;

        string m_GroupInput = "G01";
        Vector2 m_Scroll;
        GUIStyle m_Box, m_Bold;

        void OnGUI()
        {
            m_Box ??= new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, richText = true, wordWrap = true, padding = new RectOffset(8, 8, 6, 6) };
            m_Bold ??= new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, richText = true };

            GUILayout.BeginArea(new Rect(10, 10, width, Screen.height - 20), GUI.skin.window);
            m_Scroll = GUILayout.BeginScrollView(m_Scroll);

            var boot = SessionBootstrap.Instance;
            var session = SessionManager.Instance;
            var board = BoardState.Instance;
            var log = InteractionLog.Instance;

            GUILayout.Label("CircuitAR · Researcher", m_Bold);
            GUILayout.Label(boot != null ? boot.Status : "No bootstrap");

            if (session == null || !session.IsSpawned || board == null || !board.IsSpawned) { End(); return; }
            var content = board.Content;

            // ---- Group & log ----
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Group code", GUILayout.Width(80));
            m_GroupInput = GUILayout.TextField(m_GroupInput, 16, GUILayout.Width(80));
            if (GUILayout.Button("Set + new log")) { session.SetGroupCode(m_GroupInput); log?.StartNewFile(); }
            GUILayout.EndHorizontal();
            if (log != null)
            {
                GUILayout.Label($"Log ({log.RowCount} rows): {log.CurrentFilePath}", m_Box);
                if (GUILayout.Button("Open log folder")) Application.OpenURL("file:///" + log.Folder.Replace('\\', '/'));
            }

            // ---- Level ----
            GUILayout.Space(6);
            var level = board.Level;
            GUILayout.Label($"Level {board.LevelIndex.Value + 1}/{content.levels.Count}: {(level != null ? level.title : "-")}", m_Bold);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("< Prev")) board.ServerLoadLevel(board.LevelIndex.Value - 1);
            if (GUILayout.Button("Restart level")) board.ServerClearBoard();
            if (GUILayout.Button("Next >")) board.ServerLoadLevel(board.LevelIndex.Value + 1);
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Show reference solution (logged)")) board.ServerPlaceSolution();

            // ---- Time ----
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(board.Run.Value == RunState.Running ? "Pause" : "Play")) board.ServerTogglePause();
            if (GUILayout.Button("Step")) board.ServerStep();
            if (GUILayout.Button("Reset time")) board.ServerRestart();
            if (GUILayout.Button("Start test")) board.ServerTest();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Speed {board.TicksPerSecond.Value:0.#} ticks/s", GUILayout.Width(140));
            float speed = GUILayout.HorizontalSlider(board.TicksPerSecond.Value, 0.5f, 12f);
            if (Mathf.Abs(speed - board.TicksPerSecond.Value) > 0.05f) board.ServerSetSpeed(Mathf.Round(speed * 2f) / 2f);
            GUILayout.EndHorizontal();

            var checker = board.ServerChecker;
            if (level != null && checker != null)
            {
                var sb = new System.Text.StringBuilder();
                sb.Append($"Tick {board.Tick} · {(board.TestActive.Value ? "<b>TEST RUNNING</b>" : board.Run.Value.ToString())} · streak {Mathf.RoundToInt(checker.Progress * 100)}%");
                if (checker.Solved) sb.Append(" · <color=#3CE07A>solved</color>");
                for (int o = 0; o < level.outputs.Count; o++)
                    sb.Append($"\n{level.outputs[o].label}: {content.Volts(checker.Actual(o))} → {checker.Status(o)}  ({level.outputs[o].rule?.Describe(level)}, needs {content.Volts(level.outputs[o].requiredLevel)})");
                GUILayout.Label(sb.ToString(), m_Box);
            }

            // ---- Design elements ----
            GUILayout.Space(6);
            GUILayout.Label("Design elements", m_Bold);
            var r = board.Rules.Value;
            r.ownerOnlyEditing = GUILayout.Toggle(r.ownerOnlyEditing, "Only the tool owner can remove / rotate / configure");
            r.inventoryLimits = GUILayout.Toggle(r.inventoryLimits, "Limited tiles per level (inventory)");
            r.requirePredictions = GUILayout.Toggle(r.requirePredictions, "Everyone predicts every output before a test");
            r.onlyTimeToolControlsTime = GUILayout.Toggle(r.onlyTimeToolControlsTime, "Only the time tool controls time and tests");
            r.showLiveCorrectness = GUILayout.Toggle(r.showLiveCorrectness, "Show live OK / WRONG outside tests");
            board.ServerSetRules(r);

            // ---- Students ----
            GUILayout.Space(6);
            GUILayout.Label($"Students ({session.Participants.Count}/{SessionBootstrap.MaxStudents})", m_Bold);
            bool auto = GUILayout.Toggle(session.AutoAssignTools, "Auto-deal tools from ToolSetup on join/leave");
            if (auto != session.AutoAssignTools) session.SetAutoAssign(auto);

            foreach (var p in session.Participants)
            {
                GUILayout.BeginHorizontal(m_Box);
                GUILayout.Label($"<color=#{ColorUtility.ToHtmlStringRGB(p.Color)}><b>{p.Code}</b></color> {(p.Calibrated ? "aligned" : "<color=#FF8040>not aligned</color>")}", m_Bold, GUILayout.Width(120));
                for (int i = 0; i < content.tools.Count; i++)
                {
                    bool has = (p.ToolMask & (1 << i)) != 0;
                    bool now = GUILayout.Toggle(has, content.tools[i].DisplayName);
                    if (now != has) session.SetToolMask(p.ClientId, now ? p.ToolMask | (1 << i) : p.ToolMask & ~(1 << i));
                }
                GUILayout.EndHorizontal();
            }

            // ---- Recent log ----
            if (log != null)
            {
                GUILayout.Space(6);
                GUILayout.Label("Recent events", m_Bold);
                GUILayout.Label(string.Join("\n", log.RecentLines), m_Box);
            }

            End();
        }

        void End()
        {
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
    }
}
