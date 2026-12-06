using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// The tool guide: an upright panel at the board's left edge that works like a small wiki.
    /// It lists every tool, also the ones this player does not hold. Tapping a tool (or dropping a part in the slot)
    /// opens its page: one gesture, one result, and a looping demo on a mini board where a see-through hand does the gesture.
    /// Browsing is personal: nothing here is synced. After the practice and at the start of puzzle 1 the panel lights up
    /// for a moment, so players know it is there (usability test 4 Dec, #10: only one participant found it alone).
    /// </summary>
    [RequireComponent(typeof(BoardState))]
    public class GuidePanel : MonoBehaviour
    {
        // Up: room at the bottom for the "How to use" button; everything else sits this much higher.
        const float Up = 0.045f;
        const float W = 0.25f, H = 0.33f + Up, Face = -0.0065f;
        const float RowTop = 0.218f + Up, RowStep = 0.036f;
        const float MiniScale = 0.36f;
        static readonly Vector2 SlotCentre = new Vector2(0f, 0.267f + Up), SlotSize = new Vector2(W - 0.03f, 0.044f);
        static readonly Vector2 BackCentre = new Vector2(-0.085f, 0.308f + Up), BackSize = new Vector2(0.06f, 0.028f);
        static readonly Vector2 HowCentre = new Vector2(0f, 0.025f), HowSize = new Vector2(W - 0.03f, 0.036f);

        BoardState m_Board;
        GameConfig m_Config;
        Transform m_Root, m_List, m_Page;
        bool m_Folded;
        float m_Angle = 12f;
        int m_OpenTool = -1;

        TextMeshPro m_PageTitle, m_PageText, m_Caption, m_MiniOutput;
        CircuitRenderer m_MiniParts;
        DemoHand m_MiniHand;
        Transform m_Glow;
        TextMeshPro m_GlowNote;
        float m_GlowUntil;
        bool m_PointedAtPuzzle;
        readonly List<Part> m_DemoParts = new List<Part>();
        readonly DemoRunner m_Runner = new DemoRunner();
        ushort m_DemoId;
        bool m_DemoDirty;
        float m_Restart;

        public bool Folded => m_Folded;
        public bool Available => m_Root != null;

        void Awake() => m_Board = GetComponent<BoardState>();

        void Start()
        {
            if (BoardView.IsObserver) { enabled = false; return; }
            m_Config = m_Board.Config;

            m_Root = new GameObject("Tool Guide Panel").transform;
            m_Root.SetParent(transform, false);
            m_Root.localPosition = new Vector3(-(BoardLayout.Width * 0.5f + 0.13f), -BoardLayout.Thickness, 0.07f);
            m_Root.localRotation = Quaternion.Euler(m_Angle, -20f, 0f);
            Shapes.Shadow(m_Root, new Vector3(0f, -0.004f, 0.02f), W * 1.1f, 0.09f, 0.3f);
            Shapes.Upright(m_Root, "Panel", new Vector3(0f, H * 0.5f + 0.004f, 0f), W, H, 0.006f, 0.02f, Palette.Panel);

            BuildList();
            BuildPage();
            ShowList();

            m_Runner.OnClear = () => { m_DemoParts.Clear(); m_DemoDirty = true; };
            m_Runner.OnPlace = part =>
            {
                if (Tools.NeedsAdjacent(part.Type)) Grid.Order(ref part.A, ref part.B);
                part.Id = ++m_DemoId;
                m_DemoParts.Add(part);
                m_DemoDirty = true;
            };
            m_Runner.OnAdjust = (type, a, b) =>
            {
                int i = m_DemoParts.FindIndex(p => p.Type == type && p.SameSpot(a, b));
                if (i < 0) return;
                var part = m_DemoParts[i];
                m_Config.Adjust(ref part);
                m_DemoParts[i] = part;
                m_DemoDirty = true;
            };
            m_Runner.OnRemove = (type, a, b) => { m_DemoParts.RemoveAll(p => p.Type == type && p.SameSpot(a, b)); m_DemoDirty = true; };
            m_Runner.OnSay = text => m_Caption.text = text;
            m_Runner.ReadingTime = text => m_Config.ReadingTime(text);
            m_Runner.Lead = step =>
            {
                float lead = DemoHand.LeadTime(step);
                if (lead > 0f && m_MiniHand != null)
                    m_MiniHand.Play(step.op, step.type, Grid.Parse(step.a), Grid.Parse(step.b), step.value, step.flag);
                return m_MiniHand != null ? lead : 0f;
            };
            BuildGlow();
        }

        // ------------------------------------------------------------------ Build

        TextMeshPro Label(Transform parent, string name, Vector2 pos, float size, string text, Color color, TextAlignmentOptions align, float width, bool bold = false, bool wrap = false)
        {
            var label = Shapes.Text(parent, name, new Vector3(pos.x, pos.y, Face - 0.0045f), Quaternion.identity, size, text, color, align, width, bold, wrap);
            label.sortingOrder = 3;
            return label;
        }

        void BuildList()
        {
            m_List = new GameObject("List").transform;
            m_List.SetParent(m_Root, false);
            Label(m_List, "Title", new Vector2(0f, 0.308f + Up), Shapes.FontBody, "TOOL GUIDE", Palette.TextDim, TextAlignmentOptions.Left, W - 0.04f, true);

            Shapes.Upright(m_List, "Slot", new Vector3(SlotCentre.x, SlotCentre.y, Face + 0.003f), SlotSize.x, SlotSize.y, 0.003f, 0.012f, Palette.Display, 1);
            Label(m_List, "Slot Text", SlotCentre, Shapes.FontSmall, "Drop a part here to look it up", Palette.TextDim, TextAlignmentOptions.Center, SlotSize.x - 0.02f);

            for (int tool = 0; tool < Tools.Count; tool++)
            {
                float y = RowTop - tool * RowStep;
                Shapes.Upright(m_List, "Row", new Vector3(0f, y, Face + 0.003f), W - 0.03f, RowStep - 0.005f, 0.003f, 0.01f, Palette.PanelBox, 1);
                // A small model of the tool itself, tilted towards the reader, so the list looks like what is on the board.
                var type = (PartType)tool;
                var holder = new GameObject("Model").transform;
                holder.SetParent(m_List, false);
                holder.localPosition = new Vector3(-W * 0.5f + 0.045f, y + (type == PartType.Voltmeter ? 0.006f : 0f), Face - 0.006f);
                holder.localRotation = Quaternion.Euler(-65f, 0f, 0f);
                holder.localScale = Vector3.one * (type == PartType.Voltmeter ? 0.36f : 0.46f);
                var value = type == PartType.Resistor || type == PartType.Battery ? m_Config.DefaultValue(type) : 0f;
                new PartView(holder, new Part { Type = type, Value = value, Owner = -1 }, m_Config, false, true);
                Label(m_List, "Name", new Vector2(0.025f, y), Shapes.FontBody, m_Config.Page((PartType)tool).name, Palette.TextLight, TextAlignmentOptions.Left, W - 0.09f, true);
            }
        }

        void BuildPage()
        {
            m_Page = new GameObject("Page").transform;
            m_Page.SetParent(m_Root, false);

            Shapes.Upright(m_Page, "Back", new Vector3(BackCentre.x, BackCentre.y, Face + 0.003f), BackSize.x, BackSize.y, 0.003f, 0.01f, Palette.PanelBox, 1);
            Label(m_Page, "Back Text", BackCentre, Shapes.FontSmall, "Back", Palette.TextLight, TextAlignmentOptions.Center, BackSize.x, true);
            m_PageTitle = Label(m_Page, "Title", new Vector2(0.035f, 0.308f + Up), Shapes.FontBody, "", Palette.TextLight, TextAlignmentOptions.Left, 0.15f, true);

            m_PageText = Label(m_Page, "Text", new Vector2(0f, 0.288f + Up), 0.085f, "", Palette.TextLight, TextAlignmentOptions.TopLeft, W - 0.034f, false, true);
            m_PageText.rectTransform.pivot = new Vector2(0.5f, 1f);
            m_PageText.rectTransform.sizeDelta = new Vector2(W - 0.034f, 0.12f);

            m_Caption = Label(m_Page, "Caption", new Vector2(0f, 0.169f + Up), 0.074f, "", Palette.GlowBright, TextAlignmentOptions.Center, W - 0.03f, false, true);
            m_Caption.rectTransform.sizeDelta = new Vector2(W - 0.03f, 0.022f);

            // The mini board stands upright on the panel and runs the tool's demo in a loop.
            var mini = new GameObject("Mini Board").transform;
            mini.SetParent(m_Page, false);
            mini.localPosition = new Vector3(0f, 0.083f + Up, Face - 0.0085f);
            mini.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            mini.localScale = Vector3.one * MiniScale;
            BoardBuilder.Build(mini, true);
            var parts = new GameObject("Parts").transform;
            parts.SetParent(mini, false);
            m_MiniParts = new CircuitRenderer(parts, m_Config);
            // The same see-through hand as on the big board, at the mini board's scale: the gesture is shown, not only told.
            m_MiniHand = mini.gameObject.AddComponent<DemoHand>();
            m_MiniHand.Park = new Vector3(0.2f, 0.1f, 0.03f);
            m_MiniHand.PickSpot = new Vector2(0.18f, -0.17f);
            m_MiniHand.HandScale = 1.5f;

            // Replays this tool's tutorial on the player's own board, with the demo hand. Only this player sees it.
            Shapes.Upright(m_Page, "How To", new Vector3(HowCentre.x, HowCentre.y, Face + 0.003f), HowSize.x, HowSize.y, 0.003f, 0.012f, Palette.Amber, 1);
            Label(m_Page, "How To Text", HowCentre, Shapes.FontBody, "How to use: show me on my board", Palette.TextDark, TextAlignmentOptions.Center, HowSize.x - 0.01f, true);

            m_MiniOutput = Label(m_Page, "Mini Output", new Vector2(0f, 0.0025f + Up), 0.074f, "", Palette.TextDim, TextAlignmentOptions.Center, W - 0.03f);
        }

        // ------------------------------------------------------------------ Navigation

        void ShowList()
        {
            m_OpenTool = -1;
            m_Runner.Stop();
            if (m_MiniHand != null) m_MiniHand.Stop();
            m_List.gameObject.SetActive(true);
            m_Page.gameObject.SetActive(false);
        }

        /// <param name="how">"tap" or "drop", for the log.</param>
        public void Open(PartType tool, string how)
        {
            if (!Available) return;
            if (m_Folded) ToggleFold();
            var page = m_Config.Page(tool);
            m_OpenTool = (int)tool;
            m_List.gameObject.SetActive(false);
            m_Page.gameObject.SetActive(true);
            Anim.Pop(m_Page, 0.2f, 0.9f);

            m_PageTitle.text = page.name;
            // Short: one gesture and its result. Placing and removing work the same for every part, so they share one line.
            string common = tool == PartType.Wire ? RemoveLine : PlaceLine + " " + RemoveLine;
            m_PageText.text = $"<color=#EDA33A><b>Do</b></color>  {page.howTo}\n<color=#9EA3AB>Result</color>  {page.whatItDoes}\n" +
                              $"<size=85%><color=#9EA3AB>{common}</color></size>";
            m_Caption.text = "";
            m_DemoParts.Clear();
            m_DemoDirty = true;
            if (m_MiniHand != null) m_MiniHand.Stop();
            m_Runner.Start(page.demo);
            Sfx.Play(Sound.Tick, m_Root.position, 0.7f);
            InteractionLog.Record("guide_open", page.name, "", how);
        }

        const string PlaceLine = "Place: pinch it on your shelf, let go over two dots.";
        const string RemoveLine = "Remove: pinch it, drop it off the board.";

        public void ToggleFold()
        {
            if (!Available) return;
            m_Folded = !m_Folded;
            if (m_Folded) { m_Runner.Stop(); if (m_MiniHand != null) m_MiniHand.Stop(); }
            else if (m_OpenTool >= 0) { m_DemoParts.Clear(); m_DemoDirty = true; m_Runner.Start(m_Config.Page((PartType)m_OpenTool).demo); }
            float from = m_Angle, to = m_Folded ? 88f : 12f;
            Anim.Run(m_Root, 0.25f, e =>
            {
                m_Angle = Mathf.Lerp(from, to, e);
                m_Root.localRotation = Quaternion.Euler(m_Angle, -20f, 0f);
            });
            InteractionLog.Record(m_Folded ? "guide_fold" : "guide_unfold");
        }

        // ------------------------------------------------------------------ Pointing at the panel

        static bool InRect(Vector2 p, Vector2 centre, Vector2 size) => Mathf.Abs(p.x - centre.x) <= size.x * 0.5f && Mathf.Abs(p.y - centre.y) <= size.y * 0.5f;

        /// <summary>Where a ray hits the panel face, in panel coordinates (x right, y up from the bottom edge).</summary>
        public bool Raycast(Ray ray, out Vector2 local, out float distance)
        {
            local = default;
            distance = 0f;
            if (!Available || m_Folded) return false;
            var origin = m_Root.InverseTransformPoint(ray.origin);
            var dir = m_Root.InverseTransformDirection(ray.direction);
            if (dir.z < 0.05f || origin.z > Face) return false; // must come from the front
            float t = (Face - origin.z) / dir.z;
            var hit = origin + dir * t;
            local = new Vector2(hit.x, hit.y);
            distance = t;
            return Mathf.Abs(hit.x) <= W * 0.5f && hit.y >= 0f && hit.y <= H;
        }

        /// <summary>A fingertip near the panel: its position on the panel and its distance in front of the face.</summary>
        public bool Project(Vector3 world, out Vector2 local, out float height)
        {
            local = default;
            height = 0f;
            if (!Available || m_Folded) return false;
            var p = m_Root.InverseTransformPoint(world);
            local = new Vector2(p.x, p.y);
            height = Face - p.z;
            return Mathf.Abs(p.x) <= W * 0.5f && p.y >= 0f && p.y <= H && height > -0.02f && height < 0.08f;
        }

        /// <summary>Is a held part over the "look it up" slot?</summary>
        public bool InSlot(Vector3 world)
        {
            if (!Available || m_Folded) return false;
            var p = m_Root.InverseTransformPoint(world);
            return Mathf.Abs(p.x) <= W * 0.5f + 0.02f && p.y > 0.12f && p.y < H + 0.04f && Mathf.Abs(p.z) < 0.09f;
        }

        public void Click(Vector2 local)
        {
            if (!Available || m_Folded) return;
            if (m_OpenTool >= 0)
            {
                if (InRect(local, BackCentre, BackSize + new Vector2(0.02f, 0.02f)))
                {
                    Sfx.Play(Sound.Tick, m_Root.position, 0.7f);
                    ShowList();
                }
                else if (InRect(local, HowCentre, HowSize + new Vector2(0.01f, 0.012f)))
                {
                    var howTo = GetComponent<HowToDemo>();
                    if (howTo != null) howTo.Begin((PartType)m_OpenTool);
                }
                return;
            }
            for (int tool = 0; tool < Tools.Count; tool++)
                if (InRect(local, new Vector2(0f, RowTop - tool * RowStep), new Vector2(W - 0.02f, RowStep)))
                {
                    Open((PartType)tool, "tap");
                    return;
                }
        }

        // ------------------------------------------------------------------ "The guide is here"

        void BuildGlow()
        {
            m_Glow = new GameObject("Guide Highlight").transform;
            m_Glow.SetParent(m_Root, false);
            // An amber frame just behind the panel's edge, and a note above it.
            var frame = Shapes.Line(m_Glow, "Frame", 0.006f, Palette.Amber, true);
            frame.transform.localPosition = new Vector3(0f, 0f, Face - 0.001f);
            frame.positionCount = 4;
            const float m = 0.008f;
            frame.SetPosition(0, new Vector3(-W * 0.5f - m, -m + 0.004f, 0f));
            frame.SetPosition(1, new Vector3(W * 0.5f + m, -m + 0.004f, 0f));
            frame.SetPosition(2, new Vector3(W * 0.5f + m, H + m + 0.004f, 0f));
            frame.SetPosition(3, new Vector3(-W * 0.5f - m, H + m + 0.004f, 0f));
            frame.sortingOrder = 4;
            m_GlowNote = Shapes.Text(m_Glow, "Note", new Vector3(0f, H + 0.04f, Face - 0.002f), Quaternion.identity, Shapes.FontBody,
                "", Palette.GlowBright, TextAlignmentOptions.Center, W + 0.06f, true, true);
            m_GlowNote.rectTransform.sizeDelta = new Vector2(W + 0.06f, 0.05f);
            m_GlowNote.outlineWidth = 0.2f;
            m_GlowNote.outlineColor = new Color32(20, 20, 24, 255);
            m_GlowNote.sortingOrder = 5;
            m_Glow.gameObject.SetActive(false);
        }

        /// <summary>Lights the panel up for a while, with a note above it. Unfolds it if it was folded.</summary>
        public void Highlight(string note, float seconds, string why)
        {
            if (!Available || m_Glow == null) return;
            if (m_Folded) ToggleFold();
            m_GlowNote.text = note;
            m_GlowUntil = Time.unscaledTime + seconds;
            m_Glow.gameObject.SetActive(true);
            Anim.Pop(m_Glow, 0.3f, 0.7f);
            Sfx.Play(Sound.Chime, m_Root.position, 0.4f);
            InteractionLog.Record("guide_highlight", "", "", why);
        }

        void UpdateGlow()
        {
            // Puzzle 1 starts: point at the guide once more (also when the practice was skipped).
            var flow = GameFlow.Instance;
            if (!m_PointedAtPuzzle && flow != null && flow.IsSpawned && flow.State.Value.Phase == Phase.Building && flow.State.Value.Puzzle == 0 &&
                SessionManager.Instance != null && SessionManager.Instance.LocalSeat >= 0)
            {
                m_PointedAtPuzzle = true;
                Highlight(m_Config.guidePointerText, 8f, "puzzle_1");
            }
            if (m_Glow == null || !m_Glow.gameObject.activeSelf) return;
            float left = m_GlowUntil - Time.unscaledTime;
            if (left <= 0f || m_Folded) { m_Glow.gameObject.SetActive(false); return; }
            float k = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 4f);
            var c = Palette.Amber;
            c.a = Mathf.Lerp(0.45f, 1f, k) * Mathf.Clamp01(left / 0.5f);
            foreach (var line in m_Glow.GetComponentsInChildren<LineRenderer>()) Shapes.Tint(line, c);
        }

        // ------------------------------------------------------------------ Demo loop

        void Update()
        {
            UpdateGlow();
            if (m_OpenTool < 0 || m_Folded) return;

            if (!m_Runner.Tick(Time.deltaTime))
            {
                m_Restart += Time.deltaTime;
                if (m_Restart > 2f)
                {
                    m_Restart = 0f;
                    m_Runner.Start(m_Config.Page((PartType)m_OpenTool).demo);
                }
            }
            else m_Restart = 0f;

            if (!m_DemoDirty) return;
            m_DemoDirty = false;
            var page = m_Config.Page((PartType)m_OpenTool);
            var solution = Solver.Solve(m_DemoParts, page.demoInputVoltage, m_Config.loadOhms);
            m_MiniParts.Sync(m_DemoParts, solution);
            m_MiniOutput.text = $"in {GameConfig.Volts(page.demoInputVoltage, "0.0#")}     out {(solution.LoopClosed ? GameConfig.Volts(solution.Output) : "- - -")}";
        }
    }
}
