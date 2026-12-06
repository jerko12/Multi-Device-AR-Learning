using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using CircuitAR.Networking;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// The researcher's laptop view: the board from straight above with every part, reading and pointer dot,
    /// plus a control panel for the session. No headset and no casting needed.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class ResearcherPanel : MonoBehaviour
    {
        const float PanelFraction = 0.27f;

        Camera m_Camera;
        string m_Group = "G01";
        string m_Addresses = "";
        Vector2 m_Scroll;
        GUIStyle m_Title, m_Small, m_Wrap;

        void Start()
        {
            m_Camera = GetComponent<Camera>();
            m_Camera.orthographic = true;

            var found = new List<string>();
            try
            {
                foreach (var address in Dns.GetHostAddresses(Dns.GetHostName()))
                    if (address.AddressFamily == AddressFamily.InterNetwork) found.Add(address.ToString());
            }
            catch (SocketException) { }
            m_Addresses = string.Join("  ", found);
        }

        /// <summary>Look straight down, with the board and the goal panel filling the area right of the control panel.</summary>
        void LateUpdate()
        {
            var board = BoardState.Instance;
            if (board == null) return;
            const float left = -0.33f, right = 0.60f, halfDepth = 0.24f;
            float aspect = Mathf.Max(0.5f, m_Camera.aspect);
            float free = 1f - PanelFraction;
            float size = Mathf.Max(halfDepth, (right - left) / (2f * aspect * free));
            m_Camera.orthographicSize = size;
            // Screen x = 0 is the left edge of the control panel; the board area starts at PanelFraction.
            float centreX = left + size * aspect * (1f - 2f * PanelFraction);
            var t = board.transform;
            transform.position = t.TransformPoint(new Vector3(centreX, 1f, 0f));
            transform.rotation = t.rotation * Quaternion.Euler(90f, 0f, 0f);
        }

        void OnGUI()
        {
            float scale = Mathf.Max(0.75f, Screen.height / 900f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float width = Screen.width * PanelFraction / scale, height = Screen.height / scale;

            if (m_Title == null)
            {
                m_Title = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 15 };
                m_Small = new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = true };
                m_Wrap = new GUIStyle(GUI.skin.label) { wordWrap = true };
            }

            GUI.Box(new Rect(0, 0, width, height), GUIContent.none);
            GUILayout.BeginArea(new Rect(8, 6, width - 16, height - 12));
            m_Scroll = GUILayout.BeginScrollView(m_Scroll);

            var boot = SessionBootstrap.Instance;
            var session = SessionManager.Instance;
            var flow = GameFlow.Instance;
            var board = BoardState.Instance;
            var log = InteractionLog.Instance;

            GUILayout.Label("Circuit Co-op AR: researcher", m_Title);
            GUILayout.Label(boot != null ? boot.Status : "No network", m_Wrap);
            if (m_Addresses.Length > 0) GUILayout.Label("This laptop: " + m_Addresses, m_Small);
            var discovery = boot != null ? boot.GetComponent<LanDiscovery>() : null;
            if (discovery != null && discovery.IsAdvertising)
            {
                if (discovery.RequestsReceived > 0)
                    GUILayout.Label($"Headsets searching: {discovery.RequestsReceived} requests, last from {discovery.LastRequestFrom}", m_Small);
                else
                    GUILayout.Label("No headset has reached this laptop yet. If a headset is searching, check that both are on the same " +
                                    "Wi-Fi and that Windows Firewall allows " + (Application.isEditor ? "the Unity Editor" : "this app") +
                                    " on this network (Public networks block the Editor by default).", m_Small);
            }

            if (session == null || flow == null || board == null || !session.IsSpawned || !session.IsServer)
            {
                GUILayout.Space(8);
                GUILayout.Label("Waiting for the host to start...", m_Wrap);
                GUILayout.EndScrollView();
                GUILayout.EndArea();
                return;
            }

            var config = board.Config;
            var state = flow.State.Value;

            // ---- Group and log
            GUILayout.Space(8);
            GUILayout.Label("Group", m_Title);
            GUILayout.BeginHorizontal();
            m_Group = GUILayout.TextField(m_Group, 20, GUILayout.Width(90));
            if (GUILayout.Button("Set + new log"))
            {
                session.SetGroupCode(m_Group);
                if (log != null) log.StartNewFile();
            }
            GUILayout.EndHorizontal();
            GUILayout.Label($"Current: {session.GroupCode.Value}", m_Small);

            // ---- Players
            GUILayout.Space(8);
            GUILayout.Label($"Players ({session.Participants.Count}/4)", m_Title);
            if (session.Participants.Count == 0) GUILayout.Label("Nobody yet. Headsets join by themselves on this network.", m_Small);
            for (int seat = 0; seat < 4; seat++)
            {
                if (!session.TryGetSeat(seat, out var p)) continue;
                var old = GUI.color;
                GUI.color = config.SeatColor(seat);
                GUILayout.Label($"{p.Code}  {config.SeatName(seat)}", m_Title);
                GUI.color = old;
                bool bit = (state.Votes & (1 << seat)) != 0;
                string voted = state.Phase == Phase.Practice ? (bit ? "  |  practice done" : "  |  practising")
                    : bit ? (state.AwaitingNext || state.TrayIntro ? "  |  pressed NEXT / READY" : "  |  thumbs-up") : "";
                GUILayout.Label($"   {(p.Pinned ? "board pinned" : "placing board")}{voted}\n   {config.ToolList(p.ToolMask)}", m_Small);
            }

            // ---- Session flow
            GUILayout.Space(8);
            GUILayout.Label("Session", m_Title);
            string where = state.Phase.ToString() + (state.TrayIntro ? ": tool shelf intro, waiting for thumbs-up" : state.AwaitingNext ? ": waiting for NEXT" : "") + (state.Paused ? " (paused)" : "");
            if (state.Puzzle >= 0 && flow.Puzzle != null) where += $"  |  puzzle {state.Puzzle + 1}: {flow.Puzzle.name}";
            GUILayout.Label(where, m_Wrap);
            if (state.Phase != Phase.Lobby && state.Phase != Phase.Finished)
            {
                var solution = board.Solution;
                string reading = solution.Short ? "short circuit" : solution.LoopClosed ? GameConfig.Volts(solution.Output) : "no closed loop";
                string target = state.HasTarget ? $"  |  target {GameConfig.Num(state.Target)} V ±{GameConfig.Num(state.Tolerance)}" : "";
                GUILayout.Label($"in {GameConfig.Num(state.Input)} V  |  out {reading}{target}\nfailed tests: {state.FailedTests}", m_Small);
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(config.tutorialFirst ? "Start session (tool demo)" : "Start session")) flow.ServerStartSession();
            if (GUILayout.Button(state.Paused ? "Resume" : "Pause")) flow.ServerTogglePause();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            for (int i = 0; i < config.puzzles.Count; i++)
                if (GUILayout.Button($"Puzzle {i + 1}")) flow.ServerStartPuzzle(i);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Tool demo")) flow.ServerStartTutorial();
            if (state.Phase == Phase.Tutorial && state.TrayIntro && GUILayout.Button("Start demo")) flow.ServerBeginDemos();
            if (state.Phase == Phase.Tutorial && state.AwaitingNext && GUILayout.Button("Next demo")) flow.ServerNextDemo();
            if (state.Phase == Phase.Practice && GUILayout.Button("Skip practice")) flow.ServerSkipPractice();
            GUI.enabled = flow.Puzzle != null;
            if (GUILayout.Button("New deal")) flow.ServerRedeal();
            GUI.enabled = true;
            if (GUILayout.Button("Back to lobby")) flow.ServerBackToLobby();
            GUILayout.EndHorizontal();

            // ---- Design choices that can change during a session
            GUILayout.Space(8);
            GUILayout.Label("Options", m_Title);
            config.tutorialFirst = GUILayout.Toggle(config.tutorialFirst, " Tool demo before puzzle 1");
            config.practiceAfterDemo = GUILayout.Toggle(config.practiceAfterDemo, " Private practice after the demo (own tools)");
            config.hintsEnabled = GUILayout.Toggle(config.hintsEnabled, $" Hint cards (after {config.hintAfterSeconds:0} s without progress)");
            config.anyoneCanRemove = GUILayout.Toggle(config.anyoneCanRemove, " Anyone can remove any part");
            bool showFlow = GUILayout.Toggle(FlowView.On, " Show the flow on this laptop");
            if (showFlow != FlowView.On) FlowView.Toggle();
            GUILayout.Label("Puzzle values, texts and timing: Assets/CircuitAR/Content/GameConfig", m_Small);

            // ---- Log
            GUILayout.Space(8);
            GUILayout.Label("Event log", m_Title);
            if (log != null)
            {
                GUILayout.Label($"{log.RowCount} rows\n{log.CurrentFilePath}", m_Small);
                if (GUILayout.Button("Open log folder")) Application.OpenURL("file:///" + log.Folder.Replace('\\', '/'));
                foreach (var line in log.RecentLines) GUILayout.Label(line, m_Small);
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
    }
}
