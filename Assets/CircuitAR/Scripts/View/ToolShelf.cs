using System.Collections.Generic;
using CircuitAR.Networking;
using TMPro;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// Your toolbox: a shelf along the front edge of your own board copy, with who you are ("You are Blue"),
    /// the tools you hold this round, and hint cards that are only for you. Always in view, no gesture needed.
    /// Take a part from it; drop a part back onto it (or anywhere off the board) to throw it away.
    /// During the tool demo, before anyone holds tools, it shows all tools as a preview that cannot be taken yet.
    /// Personal: each headset shows its own tools. The laptop shows no shelf.
    /// </summary>
    [RequireComponent(typeof(BoardState))]
    public class ToolShelf : MonoBehaviour
    {
        public struct TrayItem
        {
            public PartType Type;
            public float Value;
            public Transform Root;
            public bool Grabbable;
        }

        // Board coordinates: the shelf hangs in front of the board's near edge.
        const float ShelfDepth = 0.11f;
        const float ShelfCentreY = -BoardLayout.Depth * 0.5f - 0.01f - ShelfDepth * 0.5f;
        const float ShelfTop = -0.004f;
        const float CardRight = -0.17f;   // the "You are Blue" area on the left, tools to the right of it
        const float ItemStep = 0.074f;
        const int PreviewKey = 1 << 16;

        BoardState m_Board;
        HandInput m_Input;
        Transform m_Root, m_Items;
        TextMeshPro m_Title, m_Sub, m_HintText;
        GameObject m_Stripe;
        Transform m_Hint;
        readonly List<TrayItem> m_List = new List<TrayItem>();
        int m_ShownKey = -1, m_ShownSeat = -3, m_ShownMask = -1;
        float m_HintUntil;
        bool m_Subscribed;

        /// <summary>Items can be taken (the shelf is there and holds something).</summary>
        public bool TrayVisible => m_Root != null && m_Root.gameObject.activeSelf && m_List.Count > 0;

        void Awake() => m_Board = GetComponent<BoardState>();

        void Start()
        {
            m_Input = FindAnyObjectByType<HandInput>();
            m_Root = new GameObject("Tool Shelf").transform;
            m_Root.SetParent(transform, false);
            m_Root.localPosition = BoardLayout.Local(new Vector2(0f, ShelfCentreY));

            const float w = BoardLayout.Width, t = BoardLayout.Thickness;
            Shapes.Slab(m_Root, "Rim", new Vector3(0f, -t - 0.003f, 0f), w + 0.012f, ShelfDepth + 0.012f, t - 0.003f + ShelfTop, 0.03f, Palette.Rim);
            Shapes.Slab(m_Root, "Tray", new Vector3(0f, -t, 0f), w, ShelfDepth, t + ShelfTop, 0.026f, Palette.Recess);
            Shapes.Shadow(m_Root, new Vector3(0f, -t - 0.004f, 0f), w + 0.04f, ShelfDepth + 0.04f);

            // Who you are, on the left end.
            float cardX = (-w * 0.5f + CardRight) * 0.5f;
            m_Stripe = Shapes.Slab(m_Root, "Colour", new Vector3(cardX, ShelfTop + 0.0002f, 0.03f), 0.1f, 0.005f, 0.0008f, 0.002f, Palette.Off, VisualKit.Instance.unlit);
            m_Title = Shapes.Text(m_Root, "Title", new Vector3(cardX, ShelfTop + 0.0012f, 0.012f), Shapes.Flat, 0.1f, "", Palette.TextDark, TextAlignmentOptions.Center, 0.115f, true);
            m_Sub = Shapes.Text(m_Root, "Tools", new Vector3(cardX, ShelfTop + 0.0012f, -0.018f), Shapes.Flat, 0.066f, "", Palette.TextDark, TextAlignmentOptions.Center, 0.115f, false, true);
            m_Sub.rectTransform.sizeDelta = new Vector2(0.115f, 0.04f);

            m_Items = new GameObject("Items").transform;
            m_Items.SetParent(m_Root, false);

            // A hint card stands just left of the shelf, only on your board, without covering the board or your tools.
            m_Hint = new GameObject("Hint Card").transform;
            m_Hint.SetParent(m_Root, false);
            m_Hint.localPosition = new Vector3(-w * 0.5f - 0.125f, 0.045f, 0f);
            m_Hint.localRotation = Quaternion.Euler(28f, -15f, 0f);
            Shapes.Upright(m_Hint, "Panel", Vector3.zero, 0.22f, 0.07f, 0.004f, 0.014f, Palette.PanelBox);
            Shapes.Text(m_Hint, "Title", new Vector3(0f, 0.024f, -0.0052f), Quaternion.identity, 0.065f, "HINT, ONLY FOR YOU", Palette.TextDim, TextAlignmentOptions.Center, 0.2f, true);
            m_HintText = Shapes.Text(m_Hint, "Text", new Vector3(0f, -0.006f, -0.0052f), Quaternion.identity, 0.078f, "", Palette.TextLight, TextAlignmentOptions.Center, 0.2f, false, true);
            m_HintText.rectTransform.sizeDelta = new Vector2(0.2f, 0.045f);
            m_Hint.gameObject.SetActive(false);

            if (BoardView.IsObserver) m_Root.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            if (m_Subscribed && GameFlow.Instance != null)
            {
                GameFlow.Instance.HintReceived -= ShowHint;
                GameFlow.Instance.StateChanged -= OnStateChanged;
            }
        }

        void OnStateChanged(RoundState before, RoundState now)
        {
            if (before.Round != now.Round || now.Phase == Phase.Solved) m_HintUntil = 0f; // a hint belongs to its round
        }

        public void ShowHint(string text)
        {
            m_HintText.text = text;
            m_HintUntil = Time.unscaledTime + 60f;
            m_Hint.gameObject.SetActive(true);
            Anim.Pop(m_Hint, 0.25f, 0.6f);
            Sfx.Play(Sound.Tick, m_Hint.position, 1f);
            if (m_Input != null) m_Input.BuzzBoth(m_Board.Config.haptics.notify);
        }

        void LateUpdate()
        {
            if (m_Root == null || BoardView.IsObserver) return;
            var flow = GameFlow.Instance;
            if (!m_Subscribed && flow != null)
            {
                m_Subscribed = true;
                flow.HintReceived += ShowHint;
                flow.StateChanged += OnStateChanged;
            }

            var session = SessionManager.Instance;
            var config = m_Board.Config;
            int seat = session != null ? session.LocalSeat : -1;
            int mask = session != null ? session.LocalToolMask : 0;
            var phase = flow != null && flow.IsSpawned ? flow.State.Value.Phase : Phase.Lobby;
            bool preview = mask == 0 && seat >= 0 && phase == Phase.Tutorial;

            UpdateCard(config, seat, mask, preview);
            int key = preview ? Tools.AllMask | PreviewKey : mask;
            if (key != m_ShownKey) Rebuild(config, preview ? Tools.AllMask : mask, preview, mask != 0 && mask != m_ShownMask);

            bool hint = Time.unscaledTime < m_HintUntil;
            if (m_Hint.gameObject.activeSelf != hint) m_Hint.gameObject.SetActive(hint);
        }

        void UpdateCard(GameConfig config, int seat, int mask, bool preview)
        {
            if (seat < 0)
            {
                m_Title.text = "Not connected";
                m_Sub.text = SessionBootstrap.Instance != null ? SessionBootstrap.Instance.Status : "";
                if (m_ShownSeat != -1) Shapes.Tint(m_Stripe, Palette.Off);
                m_ShownSeat = -1;
                return;
            }
            if (seat == m_ShownSeat && mask == m_ShownMask) return;
            m_ShownSeat = seat;
            m_Title.text = "You are " + config.SeatName(seat);
            m_Sub.text = mask != 0 ? "Your tools" : preview ? "Tool demo: all tools. Yours come later" : "Your tools appear here";
            Shapes.Tint(m_Stripe, config.SeatColor(seat));
        }

        void Rebuild(GameConfig config, int mask, bool preview, bool dealt)
        {
            m_ShownKey = preview ? mask | PreviewKey : mask;
            if (!preview) m_ShownMask = mask;
            for (int i = m_Items.childCount - 1; i >= 0; i--) Destroy(m_Items.GetChild(i).gameObject);
            m_List.Clear();

            var entries = new List<(PartType type, float value, string label, bool grab)>();
            if (Tools.Has(mask, PartType.Wire)) entries.Add((PartType.Wire, 0f, "Wire: touch a dot and draw", false));
            if (Tools.Has(mask, PartType.Resistor)) entries.Add((PartType.Resistor, config.DefaultValue(PartType.Resistor), "Resistor", true));
            if (Tools.Has(mask, PartType.Battery))
                foreach (float volts in config.batteryValues) entries.Add((PartType.Battery, volts, GameConfig.Num(volts) + " V cell", true));
            if (Tools.Has(mask, PartType.Switch)) entries.Add((PartType.Switch, 0f, "Switch", true));
            if (Tools.Has(mask, PartType.Voltmeter)) entries.Add((PartType.Voltmeter, 0f, "Voltmeter", true));
            if (Tools.Has(mask, PartType.Ammeter)) entries.Add((PartType.Ammeter, 0f, "Ammeter", true));
            if (Tools.Has(mask, PartType.Diode)) entries.Add((PartType.Diode, 0f, "Diode", true));

            // Left-aligned next to the name card. Many tools (the demo preview shows all of them) move closer and get smaller.
            float room = BoardLayout.Width * 0.5f - (CardRight + 0.01f);
            float step = Mathf.Min(ItemStep, room / Mathf.Max(1, entries.Count));
            float scale = step / ItemStep;
            float left = CardRight + 0.01f + step * 0.5f;
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                bool meter = entry.type == PartType.Voltmeter;
                var root = new GameObject("Shelf " + entry.label).transform;
                root.SetParent(m_Items, false);
                root.localPosition = new Vector3(left + i * step, ShelfTop, meter ? 0.024f : 0.014f);
                var view = new PartView(root, new Part { Type = entry.type, Value = entry.value, Owner = -1 }, config, false, true);
                view.Root.transform.localScale = Vector3.one * ((meter ? 0.72f : entry.type == PartType.Ammeter ? 0.78f : 0.85f) * scale);
                var label = Shapes.Text(root, "Label", new Vector3(0f, 0.0012f, -0.038f - root.localPosition.z + 0.014f), Shapes.Flat, 0.06f, entry.label,
                    preview ? Palette.TextDim : Palette.TextDark, TextAlignmentOptions.Center, step - 0.006f, true, true);
                label.rectTransform.sizeDelta = new Vector2(step - 0.006f, 0.016f);
                m_List.Add(new TrayItem { Type = entry.type, Value = entry.value, Root = root, Grabbable = entry.grab && !preview });
                if (dealt) Anim.Pop(root, 0.3f, 0.3f);
            }

            if (!dealt) return;
            // New tools land on the shelf.
            Sfx.Play(Sound.Deal, m_Root.position, 1f);
            if (m_Input != null) m_Input.BuzzBoth(config.haptics.notify);
        }

        /// <summary>Where a tool sits on the shelf, in board coordinates (for the demo hand). Any item counts, preview included.</summary>
        public bool ItemBoardPos(PartType type, float value, out Vector3 local)
        {
            local = default;
            bool found = false;
            foreach (var item in m_List)
            {
                if (item.Root == null || item.Type != type) continue;
                local = transform.InverseTransformPoint(item.Root.position);
                found = true;
                if (type != PartType.Battery || Mathf.Approximately(item.Value, value)) break;
            }
            return found;
        }

        /// <summary>The shelf item under a hand, controller or mouse pointer.</summary>
        public bool TryPick(PointerInput p, out TrayItem picked)
        {
            picked = default;
            if (!TrayVisible) return false;
            float best = float.MaxValue;
            foreach (var item in m_List)
            {
                if (item.Root == null || !item.Grabbable) continue;
                var pos = item.Root.position + item.Root.up * 0.012f;
                float d = Vector3.Distance(p.HoldPoint, pos);
                bool hit = !p.IsMouse && d < 0.045f;
                if (!hit && !p.IsHand && p.RayValid)
                {
                    // Controller or mouse from a distance: how close does the ray pass?
                    float along = Vector3.Dot(pos - p.Ray.origin, p.Ray.direction);
                    if (along > 0f && along < 2f)
                    {
                        d = Vector3.Distance(p.Ray.GetPoint(along), pos);
                        hit = d < 0.032f;
                    }
                }
                if (hit && d < best) { best = d; picked = item; }
            }
            return best < float.MaxValue;
        }
    }
}
