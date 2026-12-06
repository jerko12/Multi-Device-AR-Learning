using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// "How to use" (from the tool guide): replays one tool's tutorial demo, with the demo hand, on this player's own
    /// board. Only this player sees it: the shared circuit is hidden meanwhile and comes back unchanged.
    /// A thumbs-up (A / X, or T) returns to the board. While it runs, this player cannot change the shared circuit.
    /// </summary>
    [RequireComponent(typeof(BoardState))]
    public class HowToDemo : MonoBehaviour
    {
        /// <summary>A replay is showing on this device.</summary>
        public static bool Showing { get; private set; }

        BoardState m_Board;
        BoardView m_View;
        BoardHud m_Hud;
        DemoHand m_Hand;
        GameConfig m_Config;
        Transform m_Root, m_Panel;
        TextMeshPro m_Title, m_Note;
        CircuitRenderer m_Parts;
        readonly List<Part> m_DemoParts = new List<Part>();
        readonly DemoRunner m_Runner = new DemoRunner();
        ushort m_Id;
        bool m_Dirty;
        float m_Restart, m_StartedAt;
        int m_Round = -1;
        PartType m_Tool;

        public bool Active => m_Root != null && m_Root.gameObject.activeSelf;

        void Awake() => m_Board = GetComponent<BoardState>();

        void Start()
        {
            if (BoardView.IsObserver) { enabled = false; return; }
            m_View = GetComponent<BoardView>();
            m_Hud = GetComponent<BoardHud>();
            m_Hand = GetComponent<DemoHand>();
            m_Config = m_Board.Config;

            m_Root = new GameObject("How To Demo").transform;
            m_Root.SetParent(transform, false);
            var parts = new GameObject("Parts").transform;
            parts.SetParent(m_Root, false);
            m_Parts = new CircuitRenderer(parts, m_Config);

            // A clear sign above the far edge: this is a replay, only for you, and how to get back.
            m_Panel = new GameObject("How To Sign").transform;
            m_Panel.SetParent(m_Root, false);
            m_Panel.localPosition = new Vector3(0f, 0.21f, BoardLayout.Depth * 0.5f + 0.06f); // above the caption bar
            m_Panel.localRotation = Quaternion.Euler(10f, 0f, 0f);
            Shapes.Upright(m_Panel, "Panel", Vector3.zero, 0.42f, 0.09f, 0.005f, 0.02f, Palette.Panel, 3);
            Shapes.Upright(m_Panel, "Stripe", new Vector3(0f, 0.041f, -0.0052f), 0.4f, 0.004f, 0.001f, 0.002f, Palette.Amber, 4);
            m_Title = Shapes.Text(m_Panel, "Title", new Vector3(0f, 0.018f, -0.0066f), Quaternion.identity, Shapes.FontLabel, "",
                Palette.GlowBright, TextAlignmentOptions.Center, 0.4f, true);
            m_Title.sortingOrder = 5;
            m_Note = Shapes.Text(m_Panel, "Note", new Vector3(0f, -0.014f, -0.0066f), Quaternion.identity, Shapes.FontBody,
                "Only you see this. Your team's board is safe.\nThumbs-up (A / X) to go back to the board.",
                Palette.TextLight, TextAlignmentOptions.Center, 0.4f, false, true);
            m_Note.rectTransform.sizeDelta = new Vector2(0.4f, 0.04f);
            m_Note.sortingOrder = 5;

            m_Runner.OnClear = () => { m_DemoParts.Clear(); m_Dirty = true; };
            m_Runner.OnPlace = part =>
            {
                if (Tools.NeedsAdjacent(part.Type)) Grid.Order(ref part.A, ref part.B);
                part.Id = ++m_Id;
                m_DemoParts.Add(part);
                m_Dirty = true;
            };
            m_Runner.OnAdjust = (type, a, b) =>
            {
                int i = m_DemoParts.FindIndex(p => p.Type == type && p.SameSpot(a, b));
                if (i < 0) return;
                var part = m_DemoParts[i];
                m_Config.Adjust(ref part);
                m_DemoParts[i] = part;
                m_Dirty = true;
            };
            m_Runner.OnRemove = (type, a, b) => { m_DemoParts.RemoveAll(p => p.Type == type && p.SameSpot(a, b)); m_Dirty = true; };
            m_Runner.OnCaption = (text, a, b) =>
            {
                m_Hud.LocalCaption = text;
                m_Hud.LocalCaptionAt = a >= 0 ? (b >= 0 ? (BoardLayout.NodePos(a) + BoardLayout.NodePos(b)) * 0.5f : BoardLayout.NodePos(a)) : Vector2.zero;
            };
            m_Runner.ReadingTime = text => m_Config.ReadingTime(text);
            m_Runner.Lead = step =>
            {
                float lead = DemoHand.LeadTime(step);
                if (lead > 0f && m_Hand != null)
                    m_Hand.Play(step.op, step.type, Grid.Parse(step.a), Grid.Parse(step.b), step.value, step.flag);
                return m_Hand != null ? lead : 0f;
            };

            m_Root.gameObject.SetActive(false);
        }

        void OnDestroy() => Showing = false;

        public void Begin(PartType tool)
        {
            if (!enabled || m_Root == null) return;
            m_Tool = tool;
            var page = m_Config.Page(tool);
            m_Root.gameObject.SetActive(true);
            Showing = true;
            if (m_View.PartsRoot != null) m_View.PartsRoot.gameObject.SetActive(false);
            m_Title.text = "HOW TO USE: " + page.name.ToUpperInvariant();
            Anim.Pop(m_Panel, 0.25f, 0.6f);
            m_DemoParts.Clear();
            m_Dirty = true;
            m_Restart = 0f;
            m_StartedAt = Time.unscaledTime;
            var flow = GameFlow.Instance;
            m_Round = flow != null && flow.IsSpawned ? flow.State.Value.Round : -1;
            m_Runner.Start(page.demo);
            Sfx.Play(Sound.Tick, m_Panel.position, 0.8f);
            InteractionLog.Record("howto_start", page.name);
        }

        /// <param name="how">For the log: thumbs_up, new_round.</param>
        public void End(string how)
        {
            if (!Active) return;
            m_Runner.Stop();
            if (m_Hand != null) m_Hand.Stop();
            m_Hud.LocalCaption = null;
            m_DemoParts.Clear();
            m_Parts.Sync(m_DemoParts, Solver.Solve(m_DemoParts, 0f, m_Config.loadOhms), false);
            m_Root.gameObject.SetActive(false);
            Showing = false;
            if (m_View.PartsRoot != null) m_View.PartsRoot.gameObject.SetActive(true);
            Sfx.Play(Sound.Tick, transform.position, 0.8f);
            float seconds = Time.unscaledTime - m_StartedAt;
            InteractionLog.Record("howto_end", m_Config.Page(m_Tool).name, "", $"{how};seconds={seconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture)}");
        }

        void Update()
        {
            if (!Active) return;

            // A new round or puzzle ends the replay: the player is needed on the real board.
            var flow = GameFlow.Instance;
            if (flow != null && flow.IsSpawned && flow.State.Value.Round != m_Round) { End("new_round"); return; }

            if (!m_Runner.Tick(Time.deltaTime))
            {
                m_Restart += Time.deltaTime;
                if (m_Restart > 2.5f)
                {
                    m_Restart = 0f;
                    m_Runner.Start(m_Config.Page(m_Tool).demo);
                }
            }
            else m_Restart = 0f;

            if (!m_Dirty) return;
            m_Dirty = false;
            var solution = Solver.Solve(m_DemoParts, m_Config.Page(m_Tool).demoInputVoltage, m_Config.loadOhms);
            m_Parts.Sync(m_DemoParts, solution);
        }
    }
}
