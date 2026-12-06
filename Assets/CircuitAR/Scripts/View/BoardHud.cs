using System;
using System.Collections.Generic;
using CircuitAR.Networking;
using TMPro;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// Everything on and around the board that is not a part: input and output readouts, the Test / Undo / Flow / Pin / Guide buttons,
    /// seat markers with role cards, the goal panel on the right, and short messages. The same for everyone.
    /// </summary>
    [RequireComponent(typeof(BoardState))]
    public class BoardHud : MonoBehaviour
    {
        const float PanelWidth = 0.25f, PanelHeight = 0.33f;

        class ButtonVisual { public Transform Root; public TextMeshPro Label; public GameObject Face; }

        class SeatVisual
        {
            public GameObject Root;
            public TextMeshPro Name, ToolText;
            public int ShownMask = -1;
            public bool ShownLocal;
        }

        BoardState m_Board;
        GameFlow m_Flow;
        GameConfig m_Config;

        TextMeshPro m_InValue, m_OutValue, m_OutTarget, m_OutDiff, m_OutStatus, m_LampMark;
        GameObject m_LampGlass, m_LampHalo;
        float m_LampLevel, m_LampShown = -1f;
        LineRenderer m_OpenIcon;

        readonly ButtonVisual[] m_Buttons = new ButtonVisual[BoardLayout.ButtonCount];
        readonly GameObject[] m_VoteLights = new GameObject[4];
        readonly SeatVisual[] m_Seats = new SeatVisual[4];

        Transform m_GoalRoot, m_GoalContent;
        readonly List<string> m_ShownBoxes = new List<string>();
        readonly List<GameObject> m_BoxObjects = new List<GameObject>();
        readonly List<string> m_Wanted = new List<string>();
        float m_BoxCursor;

        GameObject m_Banner;
        TextMeshPro m_BannerText;
        GameObject m_CaptionBar;
        TextMeshPro m_CaptionText;
        string m_CaptionShown = "";
        int m_LastRound = -1;
        bool m_Pinned = true;

        // Tutorial: "Demo: just watch" sign above the far edge, with each player's thumbs-up while it waits for everyone.
        Transform m_DemoSign;
        TextMeshPro m_DemoNote, m_DemoTitle;
        Phase m_SignPhase;
        bool m_SignTrayIntro;
        float m_DemoStartedUntil;
        readonly ThumbChip[] m_Thumbs = new ThumbChip[4];
        int m_ThumbVotes = -1, m_ThumbSeats = -1;

        class ThumbChip
        {
            public Transform Root;
            public GameObject Fist, Thumb;
            public TextMeshPro Text;
        }

        /// <summary>Set by the placement script while the local board is not pinned yet.</summary>
        public string LocalBanner { get; set; } = "";

        /// <summary>Input debug line in front of the board (this headset only). Empty hides it.</summary>
        public string LocalDebug { get; set; } = "";
        GameObject m_DebugRoot;
        TMPro.TextMeshPro m_DebugText;

        void Awake()
        {
            m_Board = GetComponent<BoardState>();
            m_Flow = GetComponent<GameFlow>();
        }

        void Start()
        {
            m_Config = m_Board.Config;
            BuildReadouts();
            BuildButtons();
            BuildSeats();
            BuildGoalPanel();
            BuildBanner();
            BuildCaptionBar();
            if (!BoardView.IsObserver) BuildDemoSign();
        }

        // ------------------------------------------------------------------ Build

        TextMeshPro Flat(string name, float x, float y, float size, string text, Color color, bool bold = false, float width = 0.07f, bool wrap = false) =>
            Shapes.Text(transform, name, new Vector3(x, 0.0008f, y), Shapes.Flat, size, text, color, TextAlignmentOptions.Center, width, bold, wrap);

        void BuildReadouts()
        {
            // The input voltage is printed on the battery, the output readings on the lamp's plate.
            float batteryTop = BoardBuilder.BatteryHeight + 0.0012f, plateTop = BoardBuilder.LampPlateHeight + 0.0008f;
            float centre = (BoardBuilder.ColumnTop + BoardBuilder.ColumnBottom) * 0.5f, x = BoardBuilder.LampX;
            // Small enough to stay on the round top of the cell (light text would vanish against the board beside it).
            m_InValue = Shapes.Text(transform, "In Value", BoardLayout.Local(new Vector2(BoardBuilder.BatteryX, centre + 0.004f), batteryTop), Shapes.Flat,
                Shapes.FontLabel * 0.75f, "", Palette.TextLight, TextAlignmentOptions.Center, 0.034f, true);

            m_OutValue = Shapes.Text(transform, "Out Value", BoardLayout.Local(new Vector2(x, 0.05f), plateTop), Shapes.Flat,
                Shapes.FontLabel, "", Palette.TextLight, TextAlignmentOptions.Center, 0.064f, true);
            m_OutTarget = Shapes.Text(transform, "Out Target", BoardLayout.Local(new Vector2(x - 0.003f, 0.022f), plateTop), Shapes.Flat,
                Shapes.FontSmall * 0.85f, "", Palette.TextDim, TextAlignmentOptions.Center, 0.05f, false, true);
            m_OutDiff = Shapes.Text(transform, "Out Difference", BoardLayout.Local(new Vector2(x - 0.003f, -0.01f), plateTop), Shapes.Flat,
                Shapes.FontSmall * 0.85f, "", Palette.TextLight, TextAlignmentOptions.Center, 0.05f, true, true);
            m_OutStatus = Shapes.Text(transform, "Out Status", BoardLayout.Local(new Vector2(x - 0.003f, -0.038f), plateTop), Shapes.Flat,
                Shapes.FontSmall * 0.85f, "", Palette.TextDim, TextAlignmentOptions.Center, 0.05f);

            // The lamp: dark when the loop is open, glowing brighter as the output nears the target, fully lit in range,
            // red with a "!" when too high. Brightness and the mark, not colour alone.
            var bulb = BoardLayout.Local(new Vector2(x, BoardBuilder.LampY), BoardBuilder.LampPlateHeight + 0.024f);
            m_LampGlass = Shapes.Primitive(PrimitiveType.Sphere, transform, "Lamp Glass", bulb, Vector3.one * 0.028f, Palette.Glass, VisualKit.Instance.unlit);
            m_LampHalo = Shapes.Primitive(PrimitiveType.Sphere, transform, "Lamp Halo", bulb, Vector3.one * 0.05f,
                new Color(1f, 0.9f, 0.6f, 0.3f), VisualKit.Instance.soft);
            m_LampHalo.SetActive(false);
            m_LampMark = Shapes.Text(transform, "Lamp Warning", bulb + new Vector3(0f, 0.03f, 0f), Quaternion.identity, Shapes.FontBig, "!",
                Palette.Warn, TextAlignmentOptions.Center, 0.03f, true);
            m_LampMark.gameObject.SetActive(false);

            // Open-loop icon (where the reading would be): a ring with a gap. An error is never colour only.
            m_OpenIcon = Shapes.Line(transform, "Open Loop Icon", 0.0022f, Palette.TextLight);
            m_OpenIcon.transform.localRotation = Shapes.OnSurface;
            m_OpenIcon.transform.localPosition = new Vector3(x, plateTop, 0.05f);
            m_OpenIcon.positionCount = 20;
            for (int i = 0; i < 20; i++)
            {
                float angle = Mathf.Lerp(0.55f, Mathf.PI * 2f - 0.55f, i / 19f) + Mathf.PI * 0.5f; // gap at the top
                m_OpenIcon.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * 0.009f);
            }
        }

        void BuildButtons()
        {
            for (int i = 0; i < m_Buttons.Length; i++)
            {
                var id = (BoardLayout.Button)i;
                var root = new GameObject("Button " + id).transform;
                root.SetParent(transform, false);
                root.localPosition = BoardLayout.Local(BoardLayout.ButtonPos[i]);
                var visual = new ButtonVisual { Root = root };

                if (id == BoardLayout.Button.Test)
                {
                    Shapes.Shadow(root, new Vector3(0f, 0.0005f, 0f), 0.085f, 0.085f);
                    Shapes.Disc(root, "Ring", new Vector3(0f, 0.0002f, 0f), 0.062f, 0.004f, Palette.Rim);
                    Shapes.Disc(root, "Face", new Vector3(0f, 0.0002f, 0f), 0.052f, 0.012f, Palette.White);
                    visual.Label = Shapes.Text(root, "Label", new Vector3(0f, 0.0132f, 0f), Shapes.Flat, 0.1f, "TEST", Palette.TextDark, TextAlignmentOptions.Center, 0.05f, true);

                    // One light per player on the far side of the button.
                    for (int seat = 0; seat < 4; seat++)
                    {
                        float angle = Mathf.Deg2Rad * (132f - seat * 28f);
                        var pos = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 0.043f;
                        m_VoteLights[seat] = Shapes.Disc(transform, "Vote Light " + GameConfig.SeatCode(seat),
                            root.localPosition + pos + new Vector3(0f, 0.0002f, 0f), 0.011f, 0.004f, Palette.Off, VisualKit.Instance.unlit);
                        m_VoteLights[seat].SetActive(false);
                    }
                }
                else
                {
                    Shapes.Shadow(root, new Vector3(0f, 0.0005f, 0f), 0.085f, 0.05f);
                    visual.Face = Shapes.Slab(root, "Face", new Vector3(0f, 0.0002f, 0f), 0.064f, 0.03f, 0.008f, 0.012f, Palette.Slate);
                    visual.Label = Shapes.Text(root, "Label", new Vector3(0f, 0.0092f, 0f), Shapes.Flat, Shapes.FontSmall, id.ToString(), Palette.TextLight, TextAlignmentOptions.Center, 0.06f, true);
                }
                m_Buttons[i] = visual;
            }

            // Guide, Pin and Flow are personal: the laptop has its own Flow switch in the researcher panel.
            if (BoardView.IsObserver)
            {
                m_Buttons[(int)BoardLayout.Button.Guide].Root.gameObject.SetActive(false);
                m_Buttons[(int)BoardLayout.Button.Pin].Root.gameObject.SetActive(false);
                m_Buttons[(int)BoardLayout.Button.Flow].Root.gameObject.SetActive(false);
            }
        }

        void BuildSeats()
        {
            for (int seat = 0; seat < 4; seat++)
            {
                var root = new GameObject("Seat Marker " + GameConfig.SeatCode(seat));
                root.transform.SetParent(transform, false);
                root.transform.localPosition = BoardLayout.Local(BoardLayout.SeatMarker(seat));
                Shapes.Slab(root.transform, "Plate", new Vector3(0f, 0.0002f, 0f), 0.13f, 0.042f, 0.004f, 0.008f, Palette.Display);
                Shapes.Slab(root.transform, "Colour", new Vector3(0f, 0.0044f, -0.0175f), 0.118f, 0.004f, 0.0008f, 0.002f, m_Config.SeatColor(seat), VisualKit.Instance.unlit);
                var visual = new SeatVisual { Root = root };
                visual.Name = Shapes.Text(root.transform, "Name", new Vector3(0f, 0.0048f, 0.011f), Shapes.Flat, 0.08f, "", Palette.TextLight, TextAlignmentOptions.Center, 0.12f, true);
                visual.ToolText = Shapes.Text(root.transform, "Tools", new Vector3(0f, 0.0048f, -0.004f), Shapes.Flat, 0.066f, "", Palette.TextLight, TextAlignmentOptions.Center, 0.122f, false, true);
                root.SetActive(false);
                m_Seats[seat] = visual;
            }
        }

        void BuildGoalPanel()
        {
            m_GoalRoot = new GameObject("Goal Panel").transform;
            m_GoalRoot.SetParent(transform, false);
            if (BoardView.IsObserver)
            {
                // Seen from straight above on the laptop: lay the panel flat next to the board.
                m_GoalRoot.localPosition = new Vector3(BoardLayout.Width * 0.5f + 0.145f, 0f, -0.14f);
                m_GoalRoot.localRotation = Quaternion.Euler(90f, 0f, 0f);
            }
            else
            {
                m_GoalRoot.localPosition = new Vector3(BoardLayout.Width * 0.5f + 0.13f, -BoardLayout.Thickness, 0.07f);
                m_GoalRoot.localRotation = Quaternion.Euler(12f, 20f, 0f);
                Shapes.Shadow(m_GoalRoot, new Vector3(0f, -0.004f, 0.02f), PanelWidth * 1.1f, 0.09f, 0.3f);
            }

            Shapes.Upright(m_GoalRoot, "Panel", new Vector3(0f, PanelHeight * 0.5f + 0.004f, 0f), PanelWidth, PanelHeight, 0.006f, 0.02f, Palette.Panel);
            Shapes.Text(m_GoalRoot, "Title", new Vector3(0f, PanelHeight - 0.02f, -0.0075f), Quaternion.identity, Shapes.FontBody, "GOAL",
                Palette.TextDim, TextAlignmentOptions.Left, PanelWidth - 0.04f, true);
            m_GoalContent = new GameObject("Boxes").transform;
            m_GoalContent.SetParent(m_GoalRoot, false);
        }

        void UpdateDebug()
        {
            bool show = !string.IsNullOrEmpty(LocalDebug);
            if (show && m_DebugRoot == null)
            {
                m_DebugRoot = new GameObject("Input Debug");
                m_DebugRoot.transform.SetParent(transform, false);
                m_DebugRoot.transform.localPosition = new Vector3(0f, -BoardLayout.Thickness, -BoardLayout.Depth * 0.5f - 0.15f); // in front of the tool shelf
                Shapes.Slab(m_DebugRoot.transform, "Plate", Vector3.zero, 0.5f, 0.032f, 0.003f, 0.008f, Palette.Display);
                m_DebugText = Shapes.Text(m_DebugRoot.transform, "Text", new Vector3(0f, 0.0035f, 0f), Shapes.Flat, 0.075f, "",
                    Palette.TextLight, TMPro.TextAlignmentOptions.Center, 0.48f);
            }
            if (m_DebugRoot == null) return;
            if (m_DebugRoot.activeSelf != show) m_DebugRoot.SetActive(show);
            if (show) Set(m_DebugText, LocalDebug);
        }

        /// <summary>
        /// Tutorial: the explanation on a bar that hovers just behind the part being shown, so players can read it
        /// without looking away from the action. The same text also stays on the goal panel.
        /// </summary>
        void BuildCaptionBar()
        {
            m_CaptionBar = new GameObject("Caption Bar");
            m_CaptionBar.transform.SetParent(transform, false);
            m_CaptionBar.transform.localRotation = Quaternion.Euler(32f, 0f, 0f);
            Shapes.Upright(m_CaptionBar.transform, "Panel", Vector3.zero, 0.31f, 0.064f, 0.004f, 0.016f, Palette.Panel, 3);
            m_CaptionText = Shapes.Text(m_CaptionBar.transform, "Text", new Vector3(0f, 0f, -0.0052f), Quaternion.identity, Shapes.FontBody, "",
                Palette.TextLight, TextAlignmentOptions.Center, 0.29f, false, true);
            m_CaptionText.rectTransform.sizeDelta = new Vector2(0.29f, 0.056f);
            m_CaptionText.enableAutoSizing = true;
            m_CaptionText.fontSizeMin = Shapes.FontSmall;
            m_CaptionText.fontSizeMax = Shapes.FontBody;
            m_CaptionText.sortingOrder = 4;
            m_CaptionBar.SetActive(false);
        }

        /// <summary>
        /// Tutorial: a clear sign that the demo is for watching only (players tried to grab parts during it), and, while
        /// the tutorial waits for everyone, each player's thumbs-up: grey and "waiting", or their colour and "ready".
        /// </summary>
        void BuildDemoSign()
        {
            m_DemoSign = new GameObject("Demo Sign").transform;
            m_DemoSign.SetParent(transform, false);
            m_DemoSign.localPosition = new Vector3(0f, 0.2f, BoardLayout.Depth * 0.5f + 0.06f);
            m_DemoSign.localRotation = Quaternion.Euler(10f, 0f, 0f);
            Shapes.Upright(m_DemoSign, "Panel", Vector3.zero, 0.42f, 0.115f, 0.005f, 0.02f, Palette.Panel, 3);
            Shapes.Upright(m_DemoSign, "Stripe", new Vector3(0f, 0.0535f, -0.0052f), 0.4f, 0.004f, 0.001f, 0.002f, Palette.Amber, 4);
            m_DemoTitle = Shapes.Text(m_DemoSign, "Title", new Vector3(0f, 0.033f, -0.0066f), Quaternion.identity, Shapes.FontLabel,
                "DEMO: JUST WATCH", Palette.GlowBright, TextAlignmentOptions.Center, 0.4f, true);
            m_DemoTitle.sortingOrder = 5;
            m_DemoNote = Shapes.Text(m_DemoSign, "Note", new Vector3(0f, 0.004f, -0.0066f), Quaternion.identity, Shapes.FontBody, "",
                Palette.TextLight, TextAlignmentOptions.Center, 0.4f, false, true);
            m_DemoNote.rectTransform.sizeDelta = new Vector2(0.4f, 0.034f);
            m_DemoNote.sortingOrder = 5;

            for (int seat = 0; seat < 4; seat++)
            {
                var chip = new ThumbChip { Root = new GameObject("Thumbs-up " + GameConfig.SeatCode(seat)).transform };
                chip.Root.SetParent(m_DemoSign, false);
                Shapes.Upright(chip.Root, "Chip", Vector3.zero, 0.094f, 0.03f, 0.002f, 0.008f, Palette.PanelBox, 4);
                Shapes.Upright(chip.Root, "Colour", new Vector3(-0.043f, 0f, -0.0022f), 0.004f, 0.022f, 0.001f, 0.0015f, m_Config.SeatColor(seat), 5);
                // A simple thumbs-up: a rounded fist with the thumb standing up from it.
                chip.Fist = Shapes.Upright(chip.Root, "Fist", new Vector3(-0.026f, -0.004f, -0.0024f), 0.014f, 0.012f, 0.001f, 0.004f, Palette.Off, 5);
                chip.Thumb = Shapes.Upright(chip.Root, "Thumb", new Vector3(-0.0305f, 0.0065f, -0.0024f), 0.005f, 0.012f, 0.001f, 0.0025f, Palette.Off, 5);
                chip.Text = Shapes.Text(chip.Root, "Text", new Vector3(0.012f, 0f, -0.0034f), Quaternion.identity, Shapes.FontSmall, "",
                    Palette.TextLight, TextAlignmentOptions.Center, 0.06f, true);
                chip.Text.sortingOrder = 6;
                chip.Root.gameObject.SetActive(false);
                m_Thumbs[seat] = chip;
            }
            m_DemoSign.gameObject.SetActive(false);
        }

        void UpdateDemoSign(bool connected, RoundState state)
        {
            if (m_DemoSign == null) return;
            // The same sign serves the practice after the demo: what to do, and who is done.
            bool practice = connected && state.Phase == Phase.Practice;
            bool show = connected && (state.Phase == Phase.Tutorial || practice) && !HowToDemo.Showing;
            if (show && state.Phase != m_SignPhase) { m_SignPhase = state.Phase; m_ThumbVotes = m_ThumbSeats = -1; }
            if (m_DemoSign.gameObject.activeSelf != show)
            {
                m_DemoSign.gameObject.SetActive(show);
                if (show) Anim.Pop(m_DemoSign, 0.25f, 0.6f);
                m_ThumbVotes = m_ThumbSeats = -1;
            }
            // Everyone gave a thumbs-up for the demo: make it obvious that it has started (sound, pop, a few seconds of "STARTED").
            bool trayIntro = show && state.Phase == Phase.Tutorial && state.TrayIntro;
            if (show && m_SignTrayIntro && !trayIntro && state.Phase == Phase.Tutorial)
            {
                m_DemoStartedUntil = Time.unscaledTime + 4f;
                Anim.Pop(m_DemoSign, 0.3f, 0.5f);
                Sfx.Play(Sound.Chime, m_DemoSign.position, 0.8f);
            }
            m_SignTrayIntro = trayIntro;
            if (!show) return;

            var practiceBoard = PracticeBoard.Instance;
            bool started = state.Phase == Phase.Tutorial && Time.unscaledTime < m_DemoStartedUntil;
            bool waiting = state.TrayIntro || state.AwaitingNext || state.AwaitingReady || practice;
            Set(m_DemoTitle, practice ? "PRACTICE: ONLY YOU SEE THIS BOARD"
                : state.TrayIntro ? "READY FOR THE DEMO?"
                : started ? "THE DEMO HAS STARTED: JUST WATCH"
                : "DEMO: JUST WATCH");
            Set(m_DemoNote, state.Paused ? "Paused by the researcher."
                : practice ? (practiceBoard != null && practiceBoard.Active ? practiceBoard.Progress : "")
                : state.TrayIntro ? "Thumbs-up (A / X) when you are ready. The demo starts when everyone is."
                : state.AwaitingNext ? "Thumbs-up (A / X) when you are ready for the next tool."
                : state.AwaitingReady ? "Thumbs-up (A / X) when you are ready to go on."
                : "Hands off for now: the board shows how each tool works.");

            var session = SessionManager.Instance;
            int seats = waiting && session != null ? session.SeatMask : 0;
            int votes = state.Votes & seats;
            if (seats == m_ThumbSeats && votes == m_ThumbVotes) return;
            int newVotes = m_ThumbVotes < 0 ? 0 : votes & ~m_ThumbVotes;
            m_ThumbSeats = seats;
            m_ThumbVotes = votes;

            int count = 0;
            for (int seat = 0; seat < 4; seat++) if ((seats & (1 << seat)) != 0) count++;
            int index = 0;
            for (int seat = 0; seat < 4; seat++)
            {
                var chip = m_Thumbs[seat];
                bool present = (seats & (1 << seat)) != 0;
                if (chip.Root.gameObject.activeSelf != present) chip.Root.gameObject.SetActive(present);
                if (!present) continue;
                chip.Root.localPosition = new Vector3((index - (count - 1) * 0.5f) * 0.1f, -0.034f, -0.0052f);
                index++;
                bool up = (votes & (1 << seat)) != 0;
                var colour = up ? m_Config.SeatColor(seat) : Palette.Off;
                Shapes.Tint(chip.Fist, colour);
                Shapes.Tint(chip.Thumb, colour);
                // Raised thumb and a word too: not colour alone.
                chip.Thumb.transform.localPosition = new Vector3(-0.0305f, up ? 0.0075f : 0.0035f, -0.0024f);
                Set(chip.Text, GameConfig.SeatCode(seat) + (up ? (practice ? " done" : " ready") : (practice ? " busy" : " waiting")));
                chip.Text.color = up ? Palette.TextLight : Palette.TextDim;
                if ((newVotes & (1 << seat)) != 0)
                {
                    Anim.Pop(chip.Root, 0.25f, 0.7f);
                    Sfx.Play(Sound.Tick, chip.Root.position, 0.6f);
                }
            }
        }

        /// <summary>A caption only this device shows (the personal "How to use" replay). Wins over the tutorial caption.</summary>
        [System.NonSerialized] public string LocalCaption;
        [System.NonSerialized] public Vector2 LocalCaptionAt;

        void UpdateCaptionBar(bool connected, RoundState state)
        {
            if (m_CaptionBar == null) return;
            bool local = !string.IsNullOrEmpty(LocalCaption);
            string text = local ? LocalCaption
                : connected && state.Phase == Phase.Tutorial && !state.Paused && !HowToDemo.Showing ? m_Flow.Caption.Value.ToString() : "";
            bool show = text.Length > 0;
            if (m_CaptionBar.activeSelf != show) m_CaptionBar.SetActive(show);
            if (!show) { m_CaptionShown = ""; return; }

            // Just behind the action and raised, so it does not hide the part itself. Kept over the board.
            var at = local ? LocalCaptionAt : m_Flow.CaptionAt.Value;
            at.x = Mathf.Clamp(at.x, -0.14f, 0.14f);
            at.y = Mathf.Clamp(at.y + 0.035f, -0.09f, 0.12f);
            var target = BoardLayout.Local(at, 0.085f);
            if (text != m_CaptionShown)
            {
                bool first = m_CaptionShown.Length == 0;
                m_CaptionShown = text;
                m_CaptionText.text = text;
                if (first) m_CaptionBar.transform.localPosition = target;
                Anim.Pop(m_CaptionBar.transform, 0.2f, 0.85f);
            }
            // Glide to a new spot instead of jumping.
            var t = m_CaptionBar.transform;
            t.localPosition = Vector3.Lerp(t.localPosition, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 8f));
        }

        void BuildBanner()
        {
            m_Banner = new GameObject("Banner");
            m_Banner.transform.SetParent(transform, false);
            m_Banner.transform.localPosition = new Vector3(0f, 0.11f, 0.05f);
            m_Banner.transform.localRotation = Quaternion.Euler(28f, 0f, 0f);
            Shapes.Upright(m_Banner.transform, "Panel", Vector3.zero, 0.36f, 0.075f, 0.005f, 0.02f, Palette.Panel);
            m_BannerText = Shapes.Text(m_Banner.transform, "Text", new Vector3(0f, 0f, -0.0065f), Quaternion.identity, Shapes.FontLabel, "",
                Palette.TextLight, TextAlignmentOptions.Center, 0.33f, false, true);
            m_BannerText.rectTransform.sizeDelta = new Vector2(0.33f, 0.065f);
            m_Banner.SetActive(false);
        }

        // ------------------------------------------------------------------ Buttons (used by the interaction script)

        /// <summary>The button under a board position, or -1.</summary>
        public int ButtonAt(Vector2 pos)
        {
            for (int i = 0; i < m_Buttons.Length; i++)
            {
                if (m_Buttons[i] == null || !m_Buttons[i].Root.gameObject.activeSelf) continue;
                var d = pos - BoardLayout.ButtonPos[i];
                bool inside = i == (int)BoardLayout.Button.Test
                    ? d.magnitude <= BoardLayout.ButtonRadius
                    : Mathf.Abs(d.x) <= 0.036f && Mathf.Abs(d.y) <= 0.02f;
                if (inside) return i;
            }
            return -1;
        }

        public float ButtonHeight(int button) => button == (int)BoardLayout.Button.Test ? 0.0125f : 0.0085f;

        public void PressVisual(int button)
        {
            if (button < 0 || button >= m_Buttons.Length) return;
            var root = m_Buttons[button].Root;
            Anim.Run(root, 0.2f, e => root.localScale = new Vector3(1f, 1f - 0.55f * (1f - e), 1f));
            Sfx.Play(Sound.Click, root.position, 0.9f);
        }

        public void SetPinned(bool pinned) => m_Pinned = pinned;

        GameObject m_Tip, m_TipPill;
        TextMeshPro m_TipText;
        string m_TipShown;

        /// <summary>A small label over a part while a finger or ray is on it, e.g. "Poke for 220 Ω". Call every frame; null hides it.</summary>
        public void SetHoverTip(string text, Vector2 boardPos)
        {
            if (string.IsNullOrEmpty(text))
            {
                if (m_Tip != null && m_Tip.activeSelf) m_Tip.SetActive(false);
                m_TipShown = null;
                return;
            }
            if (m_Tip == null)
            {
                m_Tip = new GameObject("Hover Tip");
                m_Tip.transform.SetParent(transform, false);
                m_Tip.transform.localRotation = Quaternion.Euler(35f, 0f, 0f);
                m_TipPill = Shapes.Upright(m_Tip.transform, "Pill", Vector3.zero, 0.1f, 0.026f, 0.004f, 0.012f, Palette.Panel, 3);
                m_TipText = Shapes.Text(m_Tip.transform, "Text", new Vector3(0f, 0f, -0.0052f), Quaternion.identity, Shapes.FontSmall + 0.01f, "",
                    Palette.GlowBright, TextAlignmentOptions.Center, 0.3f, true);
                m_TipText.sortingOrder = 4;
            }
            if (!m_Tip.activeSelf) m_Tip.SetActive(true);
            if (text != m_TipShown)
            {
                m_TipShown = text;
                m_TipText.text = text;
                float width = Mathf.Clamp(0.016f + text.Length * 0.0056f, 0.06f, 0.3f);
                m_TipPill.transform.localScale = new Vector3(width / 0.1f, 1f, 1f);
                Anim.Pop(m_Tip.transform, 0.12f, 0.85f);
            }
            boardPos.x = Mathf.Clamp(boardPos.x, -0.24f, 0.24f);
            m_Tip.transform.localPosition = BoardLayout.Local(boardPos + new Vector2(0f, 0.022f), 0.05f);
        }

        /// <summary>A short message above a spot on the board, e.g. "Ask Blue for this".</summary>
        public void Toast(Vector2 boardPos, string text, float seconds = 2.2f)
        {
            if (string.IsNullOrEmpty(text)) return;
            boardPos.x = Mathf.Clamp(boardPos.x, -0.2f, 0.2f);
            boardPos.y = Mathf.Clamp(boardPos.y, -0.15f, 0.15f);
            var root = new GameObject("Toast");
            root.transform.SetParent(transform, false);
            root.transform.localPosition = BoardLayout.Local(boardPos, 0.07f);
            root.transform.localRotation = Quaternion.Euler(35f, 0f, 0f);
            float width = Mathf.Clamp(0.012f + text.Length * 0.0068f, 0.08f, 0.36f);
            Shapes.Upright(root.transform, "Pill", Vector3.zero, width, 0.03f, 0.004f, 0.014f, Palette.Panel, 3);
            var label = Shapes.Text(root.transform, "Text", new Vector3(0f, 0f, -0.0052f), Quaternion.identity, Shapes.FontBody, text, Palette.TextLight,
                TextAlignmentOptions.Center, width, true);
            label.sortingOrder = 4;
            Anim.Pop(root.transform, 0.18f);
            Anim.Run(root, seconds, _ => { }, () => Anim.Shrink(root));
        }

        // ------------------------------------------------------------------ Update

        static void Set(TextMeshPro label, string text)
        {
            if (label != null && label.text != text) label.text = text;
        }

        void Update()
        {
            if (m_InValue == null) return;
            bool connected = m_Board.IsSpawned;
            var state = connected ? m_Flow.State.Value : default;
            var solution = m_Board.Solution;
            // The practice board (after the demo): the battery and lamp show this player's own circuit.
            var practiceBoard = PracticeBoard.Instance;
            if (practiceBoard != null && practiceBoard.Active)
            {
                solution = practiceBoard.Solution;
                state.Input = practiceBoard.Input;
            }

            UpdateReadouts(connected, state, solution);
            UpdateButtons(connected, state);
            UpdateSeats(connected, state);
            UpdateGoalBoxes(connected, state);
            UpdateBanner(connected, state);
            UpdateCaptionBar(connected, state);
            UpdateDemoSign(connected, state);
            UpdateDebug();
        }

        void UpdateReadouts(bool connected, RoundState state, Solution solution)
        {
            bool live = connected && state.Phase != Phase.Lobby && state.Phase != Phase.Finished;
            Set(m_InValue, live ? GameConfig.Volts(state.Input, "0.0#") : "");

            bool closed = live && solution.LoopClosed;
            Set(m_OutValue, !live || !closed ? "" : GameConfig.Volts(solution.Output));

            bool target = live && state.HasTarget;
            Set(m_OutTarget, target ? $"target {GameConfig.Num(state.Target)} V ±{GameConfig.Num(state.Tolerance)}" : "");

            string status = !connected ? "" : state.Paused ? "paused" : PhaseWord(state.Phase);
            Set(m_OutStatus, status);

            double error = solution.Output - state.Target;
            bool inRange = closed && !solution.Short && Math.Abs(error) <= state.Tolerance + 1e-6;
            string diff = "";
            if (live)
            {
                if (solution.Short) diff = "Short circuit";
                else if (!closed) diff = solution.Blocked ? "A diode blocks" : "No closed loop";
                else if (!target) diff = "";
                else if (inRange) diff = "in range";
                else diff = $"{GameConfig.Num(Math.Round(Math.Abs(error), 2))} V too {(error < 0 ? "low" : "high")}";
            }
            Set(m_OutDiff, diff);
            bool showIcon = live && !closed && !solution.Short;
            if (m_OpenIcon.gameObject.activeSelf != showIcon) m_OpenIcon.gameObject.SetActive(showIcon);

            UpdateLamp(live && closed && !solution.Short, target, (float)solution.Output, state, inRange);
        }

        /// <summary>The output lamp. Without a target (tutorial) it simply glows with the output, compared to the input.</summary>
        void UpdateLamp(bool on, bool hasTarget, float output, RoundState state, bool inRange)
        {
            float level = 0f;
            bool high = false;
            if (on)
            {
                if (!hasTarget) level = Mathf.Clamp01(Mathf.Abs(output) / Mathf.Max(0.5f, state.Input));
                else if (inRange) level = 1f;
                else if (output > state.Target) { high = true; level = 1f; }
                else
                {
                    float start = state.Target * m_Config.lampGlowStart, full = Mathf.Max(start + 0.01f, state.Target - state.Tolerance);
                    level = Mathf.Clamp01((output - start) / (full - start)) * 0.75f; // never as bright as in range
                }
            }
            m_LampLevel = Mathf.MoveTowards(m_LampLevel, level, Time.deltaTime * 3f);
            if (m_LampMark.gameObject.activeSelf != high) m_LampMark.gameObject.SetActive(high);

            float pulse = high ? 0.75f + 0.25f * Mathf.Sin(Time.time * 9f) : 1f;
            float k = m_LampLevel * pulse;
            float shown = k + (high ? 2f : 0f);
            if (Mathf.Abs(shown - m_LampShown) < 0.004f) return;
            m_LampShown = shown;

            var glow = high ? Palette.Warn : Palette.GlowBright;
            Shapes.Tint(m_LampGlass, Color.Lerp(Palette.Glass * 0.75f, glow, high ? 0.6f + 0.4f * k : Mathf.Sqrt(k)));
            bool halo = k > 0.02f;
            if (m_LampHalo.activeSelf != halo) m_LampHalo.SetActive(halo);
            if (!halo) return;
            m_LampHalo.transform.localScale = Vector3.one * Mathf.Lerp(0.032f, 0.06f, k);
            Shapes.Tint(m_LampHalo, new Color(glow.r, glow.g, glow.b * (high ? 1f : 0.7f), 0.1f + 0.25f * k));
        }

        static string PhaseWord(Phase phase)
        {
            switch (phase)
            {
                case Phase.Lobby: return "waiting";
                case Phase.Tutorial: return "tool demo";
                case Phase.Dealing: return "new tools";
                case Phase.Building: return "building";
                case Phase.Testing: return "testing...";
                case Phase.Solved: return "solved";
                case Phase.Practice: return "practice";
                default: return "done";
            }
        }

        void UpdateButtons(bool connected, RoundState state)
        {
            Set(m_Buttons[(int)BoardLayout.Button.Pin].Label, m_Pinned ? "Move" : "Pin");
            var flowButton = m_Buttons[(int)BoardLayout.Button.Flow];
            Set(flowButton.Label, FlowView.On ? "Flow on" : "Flow");
            Shapes.Tint(flowButton.Face, FlowView.On ? Palette.Good : Palette.Slate);
            bool tutorial = connected && state.Phase == Phase.Tutorial;
            Set(m_Buttons[(int)BoardLayout.Button.Test].Label, tutorial && (state.AwaitingReady || state.TrayIntro) ? "READY" : tutorial && state.AwaitingNext ? "NEXT" : "TEST");

            var session = SessionManager.Instance;
            int seats = connected && session != null ? session.SeatMask : 0;
            for (int seat = 0; seat < 4; seat++)
            {
                var light = m_VoteLights[seat];
                bool present = (seats & (1 << seat)) != 0;
                if (light.activeSelf != present) light.SetActive(present);
                if (!present) continue;
                bool voted = (state.Votes & (1 << seat)) != 0;
                Shapes.Tint(light, voted ? m_Config.SeatColor(seat) : Palette.Off);
                // Voted lights are also taller: not colour alone.
                var scale = light.transform.localScale;
                scale.y = voted ? 0.005f : 0.002f;
                light.transform.localScale = scale;
            }
        }

        void UpdateSeats(bool connected, RoundState state)
        {
            var session = SessionManager.Instance;
            int localSeat = connected && session != null ? session.LocalSeat : -1;

            for (int seat = 0; seat < 4; seat++)
            {
                var visual = m_Seats[seat];
                ParticipantInfo info = default;
                bool present = connected && session != null && session.TryGetSeat(seat, out info);
                if (visual.Root.activeSelf != present)
                {
                    visual.Root.SetActive(present);
                    if (present) Anim.Pop(visual.Root.transform);
                    visual.ShownMask = -1;
                }
                if (!present) continue;

                bool local = seat == localSeat;
                if (visual.ShownMask == info.ToolMask && visual.ShownLocal == local) continue;
                bool hadTools = visual.ShownMask > 0;
                visual.ShownMask = info.ToolMask;
                visual.ShownLocal = local;
                Set(visual.Name, m_Config.SeatName(seat) + (local ? " (you)" : ""));
                Set(visual.ToolText, info.ToolMask == 0 ? "" : m_Config.ToolList(info.ToolMask));
                if (info.ToolMask != 0 || hadTools) Anim.Pop(visual.Root.transform, 0.25f, 0.8f);
            }

            // New deal: a card flies from the middle of the board to every seat.
            if (connected && state.Round != m_LastRound)
            {
                bool first = m_LastRound < 0;
                m_LastRound = state.Round;
                if (!first && state.Phase == Phase.Dealing && session != null)
                    for (int seat = 0; seat < 4; seat++)
                        if (session.TryGetSeat(seat, out _)) FlyCard(seat);
            }
        }

        void FlyCard(int seat)
        {
            var card = Shapes.Slab(transform, "Deal Card", new Vector3(0f, 0.05f, 0.03f), 0.05f, 0.07f, 0.002f, 0.008f, Palette.White);
            Shapes.Slab(card.transform, "Stripe", new Vector3(0f, 0.002f, -0.024f), 0.04f, 0.006f, 0.0006f, 0.002f, m_Config.SeatColor(seat), VisualKit.Instance.unlit);
            var from = card.transform.localPosition;
            var to = BoardLayout.Local(BoardLayout.SeatMarker(seat), 0.012f);
            float delay = 0.25f + seat * 0.18f;
            card.transform.localScale = Vector3.zero;
            Anim.Run(card, delay, _ => { }, () =>
            {
                Anim.Pop(card.transform, 0.15f);
                Anim.Run(card, 0.5f, e =>
                {
                    var p = Vector3.LerpUnclamped(from, to, e);
                    p.y += Mathf.Sin(Mathf.Clamp01(e) * Mathf.PI) * 0.04f;
                    card.transform.localPosition = p;
                }, () =>
                {
                    Sfx.Play(Sound.Tick, card.transform.position, 0.6f);
                    Anim.Run(card, 0.5f, _ => { }, () => Anim.Shrink(card));
                });
            });
        }

        // ------------------------------------------------------------------ Goal panel

        void UpdateGoalBoxes(bool connected, RoundState state)
        {
            m_Wanted.Clear();
            if (!connected)
            {
                m_Wanted.Add(SessionBootstrap.Instance != null ? SessionBootstrap.Instance.Status : "Not connected");
            }
            else if (state.Phase == Phase.Lobby)
            {
                m_Wanted.Add("Grab your board and put it where you like. Press Pin when it sits right.");
                m_Wanted.Add("The session starts when everyone is ready.");
            }
            else
            {
                foreach (var box in m_Flow.GoalBoxes) m_Wanted.Add(box.ToString());
            }

            // Your own Flow is on: its colour legend goes first (only on your panel, like Flow itself).
            if (connected && FlowView.On && state.Phase != Phase.Lobby) m_Wanted.Insert(0, FlowLegendKey);

            // Same list, or the old list plus new boxes at the end: keep what is there and add the new ones.
            bool prefix = m_Wanted.Count >= m_ShownBoxes.Count;
            for (int i = 0; prefix && i < m_ShownBoxes.Count; i++) prefix = m_ShownBoxes[i] == m_Wanted[i];
            if (prefix && m_Wanted.Count == m_ShownBoxes.Count) return;

            if (!prefix)
            {
                foreach (var go in m_BoxObjects) if (go != null) Destroy(go);
                m_BoxObjects.Clear();
                m_ShownBoxes.Clear();
                m_BoxCursor = PanelHeight - 0.042f;
            }
            for (int i = m_ShownBoxes.Count; i < m_Wanted.Count; i++) AddBox(m_Wanted[i], connected && m_ShownBoxes.Count > 0);
        }

        const string FlowLegendKey = "flow-legend";

        static readonly (Color colour, string text)[] FlowLegend =
        {
            (FlowView.Black, "No voltage yet"),
            (Color.Lerp(FlowView.Black, FlowView.Green, 0.4f), "Too low (greener = closer)"),
            (FlowView.Green, "Right: on target"),
            (FlowView.Red, "Too high"),
            (FlowView.Blue, "On the way back"),
        };

        /// <summary>What the colours of the moving Flow dots mean.</summary>
        void AddFlowLegend()
        {
            const float width = PanelWidth - 0.024f, row = 0.017f;
            float height = 0.026f + FlowLegend.Length * row;
            var holder = new GameObject("Flow Legend");
            holder.transform.SetParent(m_GoalContent, false);
            holder.transform.localPosition = new Vector3(0f, m_BoxCursor - height * 0.5f, 0f);
            Shapes.Upright(holder.transform, "Box", new Vector3(0f, 0f, -0.006f), width, height, 0.003f, 0.01f, Palette.PanelBox, 1);
            float left = -width * 0.5f + 0.012f, top = height * 0.5f - 0.012f;
            var title = Shapes.Text(holder.transform, "Title", new Vector3(0f, top, -0.0105f), Quaternion.identity, 0.085f, "FLOW DOTS (only you see them)",
                Palette.TextDim, TextAlignmentOptions.Left, width - 0.022f, true);
            title.sortingOrder = 3;
            for (int i = 0; i < FlowLegend.Length; i++)
            {
                float y = top - 0.017f - i * row;
                // A light rim, so the black dot shows on the dark panel too.
                Shapes.Primitive(PrimitiveType.Sphere, holder.transform, "Rim", new Vector3(left + 0.006f, y, -0.009f), Vector3.one * 0.0115f,
                    Palette.TextDim, VisualKit.Instance.unlit);
                Shapes.Primitive(PrimitiveType.Sphere, holder.transform, "Dot", new Vector3(left + 0.006f, y, -0.011f), Vector3.one * 0.009f,
                    FlowLegend[i].colour, VisualKit.Instance.unlit);
                var label = Shapes.Text(holder.transform, "Text", new Vector3(left + 0.016f + (width - 0.04f) * 0.5f, y, -0.0105f), Quaternion.identity, 0.09f,
                    FlowLegend[i].text, Palette.TextLight, TextAlignmentOptions.Left, width - 0.04f);
                label.sortingOrder = 3;
            }
            m_BoxCursor -= height + 0.007f;
            m_BoxObjects.Add(holder);
        }

        void AddBox(string text, bool announce)
        {
            m_ShownBoxes.Add(text);
            if (text == FlowLegendKey) { AddFlowLegend(); return; }
            const float width = PanelWidth - 0.024f, textWidth = width - 0.022f, size = 0.1f;

            var holder = new GameObject("Goal Box");
            holder.transform.SetParent(m_GoalContent, false);
            var label = Shapes.Text(holder.transform, "Text", new Vector3(0f, 0f, -0.0105f), Quaternion.identity, size, text, Palette.TextLight,
                TextAlignmentOptions.Left, textWidth, false, true);
            label.sortingOrder = 3;
            float textHeight = Mathf.Max(0.014f, label.GetPreferredValues(text, textWidth, 0f).y);
            label.rectTransform.sizeDelta = new Vector2(textWidth, textHeight);
            float height = textHeight + 0.016f;

            if (m_BoxCursor - height < 0.008f) { holder.SetActive(false); m_BoxObjects.Add(holder); return; } // panel is full
            holder.transform.localPosition = new Vector3(0f, m_BoxCursor - height * 0.5f, 0f);
            Shapes.Upright(holder.transform, "Box", new Vector3(0f, 0f, -0.006f), width, height, 0.003f, 0.01f, Palette.PanelBox, 1);
            m_BoxCursor -= height + 0.007f;
            m_BoxObjects.Add(holder);

            if (!announce) return;
            Anim.Pop(holder.transform, 0.25f, 0.7f);
            Sfx.Play(Sound.Tick, holder.transform.position, 0.7f);
        }

        // ------------------------------------------------------------------ Banner

        void UpdateBanner(bool connected, RoundState state)
        {
            string text = "";
            if (!BoardView.IsObserver)
            {
                if (!string.IsNullOrEmpty(LocalBanner)) text = LocalBanner;
                else if (!connected) text = SessionBootstrap.Instance != null ? SessionBootstrap.Instance.Status : "";
                else if (state.Paused) text = "Paused by the researcher. Take a break if you like.";
                else if (state.Phase == Phase.Dealing) text = "New round, new tools! See the shelf at the front of your board.";
                else if (state.Phase == Phase.Testing) text = "Testing...";
                else if (state.Phase == Phase.Lobby) text = "Your board is set. Waiting for the session to start.";
            }

            bool show = text.Length > 0;
            if (m_Banner.activeSelf != show)
            {
                m_Banner.SetActive(show);
                if (show) Anim.Pop(m_Banner.transform, 0.2f, 0.8f);
            }
            Set(m_BannerText, text);
        }
    }
}
