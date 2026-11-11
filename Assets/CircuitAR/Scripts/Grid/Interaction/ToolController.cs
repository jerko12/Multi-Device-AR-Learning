using System.Collections.Generic;
using System.Text;
using CircuitAR.Alignment;
using CircuitAR.Grid.Network;
using CircuitAR.Grid.View;
using CircuitAR.Networking;
using CircuitAR.Session;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace CircuitAR.Grid.Interaction
{
    /// <summary>
    /// The student's hand-held tool (right controller) and palette (left wrist).
    ///
    ///   Trigger            place the selected tile / use the selected action (hold + drag to draw wires)
    ///   Trigger on own tile rotate it
    ///   Grip + Trigger     remove (your own tool's tiles)
    ///   A                  configure the tile you point at (e.g. delay length)
    ///   Stick up/down      choose palette entry      Stick left/right  rotate the preview
    ///
    /// Desktop fallback (no headset, e.g. Multiplayer Play Mode): mouse to point, left click = trigger,
    /// right click = remove, R = rotate, Tab / Q = next / previous entry, F = configure.
    /// </summary>
    public class ToolController : MonoBehaviour
    {
        public enum EntryKind { Tile, Action }

        public struct Entry
        {
            public EntryKind Kind;
            public TileDefinition Tile;
            public ToolAction Action;
            public string Label;
            public string Hint;
        }

        [SerializeField] Transform rayOrigin;
        [SerializeField] Transform paletteAnchor;
        [SerializeField] TextMeshPro paletteText;
        [SerializeField] float maxRayDistance = 1.5f;

        [Header("Input (defaults are created if left empty)")]
        [SerializeField] InputActionProperty selectAction;
        [SerializeField] InputActionProperty removeModifierAction;
        [SerializeField] InputActionProperty removeDirectAction;
        [SerializeField] InputActionProperty stickAction;
        [SerializeField] InputActionProperty configureAction;
        [SerializeField] InputActionProperty rotateKeyAction;
        [SerializeField] InputActionProperty nextKeyAction;
        [SerializeField] InputActionProperty prevKeyAction;

        public IReadOnlyList<Entry> Entries => m_Entries;
        public int Selected { get; private set; }
        public bool HasHover => m_HasHover;
        public Vector2Int HoverCell => m_Hover;

        readonly List<Entry> m_Entries = new();
        readonly List<InputAction> m_OwnedActions = new();
        BoardView m_BoardView;
        BoardState m_Board;
        int m_Rotation;
        int m_EntriesMask = -1;
        SessionRules m_EntriesRules;
        bool m_HasHover;
        Vector2Int m_Hover, m_LastDragCell = new(-1, -1);
        TileView m_Ghost;
        (TileDefinition def, int rot, Vector2Int cell) m_GhostKey;
        GameObject m_Cursor;
        LineRenderer m_Line;
        bool m_StickXArmed = true, m_StickYArmed = true;
        bool m_Desktop;

        void Awake()
        {
            Ensure(ref selectAction, "Select", InputActionType.Button, "<XRController>{RightHand}/{TriggerButton}", "<Mouse>/leftButton");
            Ensure(ref removeModifierAction, "RemoveModifier", InputActionType.Button, "<XRController>{RightHand}/{GripButton}", "<Keyboard>/leftShift");
            Ensure(ref removeDirectAction, "RemoveDirect", InputActionType.Button, "<Mouse>/rightButton");
            Ensure(ref stickAction, "Stick", InputActionType.Value, "<XRController>{RightHand}/{Primary2DAxis}");
            Ensure(ref configureAction, "Configure", InputActionType.Button, "<XRController>{RightHand}/{PrimaryButton}", "<Keyboard>/f");
            Ensure(ref rotateKeyAction, "RotateKey", InputActionType.Button, "<Keyboard>/r");
            Ensure(ref nextKeyAction, "NextKey", InputActionType.Button, "<Keyboard>/tab");
            Ensure(ref prevKeyAction, "PrevKey", InputActionType.Button, "<Keyboard>/q");
        }

        void Ensure(ref InputActionProperty prop, string name, InputActionType type, params string[] bindings)
        {
            if (prop.action != null && prop.action.bindings.Count > 0) return;
            var a = new InputAction(name, type, expectedControlType: type == InputActionType.Value ? "Vector2" : null);
            foreach (var b in bindings) a.AddBinding(b);
            m_OwnedActions.Add(a);
            prop = new InputActionProperty(a);
        }

        void OnEnable()
        {
            foreach (var p in new[] { selectAction, removeModifierAction, removeDirectAction, stickAction, configureAction, rotateKeyAction, nextKeyAction, prevKeyAction })
                p.action?.Enable();
        }

        void OnDestroy()
        {
            foreach (var a in m_OwnedActions) a.Dispose();
            if (m_Board != null) m_Board.LocalFeedback -= OnFeedback;
        }

        // ------------------------------------------------------------------ Main loop

        void Update()
        {
            if (!EnsureBoard()) return;
            m_Desktop = !XRSettings.isDeviceActive;

            bool ready = IsReady(out var me);
            RebuildEntriesIfNeeded(me.ToolMask);
            UpdatePaletteText(ready, me);

            if (!ready) { SetHover(false, default, default); return; }

            HandlePaletteInput();
            UpdateHover();
            HandleActions();
            UpdateGhost();
        }

        bool EnsureBoard()
        {
            if (m_Board == null)
            {
                m_Board = BoardState.Instance;
                m_BoardView = m_Board != null ? m_Board.GetComponent<BoardView>() : null;
                if (m_Board != null) m_Board.LocalFeedback += OnFeedback;
            }
            return m_Board != null && m_BoardView != null;
        }

        bool IsReady(out ParticipantInfo me)
        {
            me = default;
            var session = SessionManager.Instance;
            if (!m_Board.IsSpawned || session == null || !session.IsSpawned || !session.TryGetLocal(out me)) return false;
            if (SessionBootstrap.Instance != null && SessionBootstrap.Instance.ResolvedRole != AppRole.Student) return false;
            var cal = TableCalibration.Instance;
            // Ignore the trigger press that just finished calibrating.
            return cal == null || (cal.Current == TableCalibration.State.Calibrated && Time.time - cal.CalibratedAt > 0.4f);
        }

        // ------------------------------------------------------------------ Palette

        void RebuildEntriesIfNeeded(int mask)
        {
            var rules = m_Board.IsSpawned ? m_Board.Rules.Value : default;
            if (mask == m_EntriesMask && rules.Equals(m_EntriesRules)) return;
            m_EntriesMask = mask;
            m_EntriesRules = rules;
            m_Entries.Clear();

            var content = m_Board.Content;
            var seen = new HashSet<TileDefinition>();
            for (int i = 0; i < content.tools.Count; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                foreach (var t in content.tools[i].Tiles)
                    if (t != null && seen.Add(t))
                        m_Entries.Add(new Entry
                        {
                            Kind = EntryKind.Tile, Tile = t, Label = t.DisplayName,
                            Hint = t.IsConductor ? "trigger: draw (hold + drag) · grip+trigger: remove"
                                                 : "trigger: place / rotate · grip+trigger: remove · A: setting",
                        });
            }

            bool time = !rules.onlyTimeToolControlsTime || content.MaskHas(mask, ToolAbility.TimeControl);
            bool test = !rules.onlyTimeToolControlsTime || content.MaskHas(mask, ToolAbility.Test);
            if (content.MaskHas(mask, ToolAbility.Measure)) AddAction(ToolAction.Measure, "Measure", "point at any cell + trigger: show its voltage to everyone");
            if (time)
            {
                AddAction(ToolAction.PlayPause, "Play / Pause", "trigger: start or pause time");
                AddAction(ToolAction.Step, "Step 1 tick", "trigger: advance one tick (pauses)");
                AddAction(ToolAction.Reset, "Reset time", "trigger: back to tick 0");
            }
            if (test) AddAction(ToolAction.Test, "TEST", "trigger: start the official test");
            AddAction(ToolAction.Predict, "Predict", "point at an output + trigger: works, fails, none");

            Selected = Mathf.Clamp(Selected, 0, Mathf.Max(0, m_Entries.Count - 1));
        }

        void AddAction(ToolAction a, string label, string hint) =>
            m_Entries.Add(new Entry { Kind = EntryKind.Action, Action = a, Label = label, Hint = hint });

        void HandlePaletteInput()
        {
            int delta = 0;
            if (nextKeyAction.action.WasPressedThisFrame()) delta++;
            if (prevKeyAction.action.WasPressedThisFrame()) delta--;
            if (rotateKeyAction.action.WasPressedThisFrame()) m_Rotation = (m_Rotation + 1) & 3;

            var stick = stickAction.action.ReadValue<Vector2>();
            if (m_StickYArmed && Mathf.Abs(stick.y) > 0.7f) { delta += stick.y < 0 ? 1 : -1; m_StickYArmed = false; Buzz(0.1f, 0.03f); }
            if (Mathf.Abs(stick.y) < 0.3f) m_StickYArmed = true;
            if (m_StickXArmed && Mathf.Abs(stick.x) > 0.7f) { m_Rotation = (m_Rotation + (stick.x > 0 ? 1 : 3)) & 3; m_StickXArmed = false; Buzz(0.1f, 0.03f); }
            if (Mathf.Abs(stick.x) < 0.3f) m_StickXArmed = true;

            if (delta != 0 && m_Entries.Count > 0) Selected = (Selected + delta + m_Entries.Count) % m_Entries.Count;
        }

        void UpdatePaletteText(bool ready, ParticipantInfo me)
        {
            if (!paletteText) return;
            if (!ready || m_Entries.Count == 0) { paletteText.text = ""; return; }

            var sb = new StringBuilder();
            sb.Append($"<color=#{ColorUtility.ToHtmlStringRGB(me.Color)}><b>{me.Code} · {m_Board.Content.ToolNames(me.ToolMask)}</b></color>\n");
            for (int i = 0; i < m_Entries.Count; i++)
            {
                var e = m_Entries[i];
                string count = "";
                if (e.Kind == EntryKind.Tile)
                {
                    int left = m_Board.Remaining(e.Tile);
                    count = left < 0 ? "" : $"  ×{left}";
                }
                sb.Append(i == Selected ? $"<color=#FFFFFF><b>> {e.Label}{count}</b></color>\n" : $"<color=#B0B4BC>   {e.Label}{count}</color>\n");
            }
            if (Selected < m_Entries.Count) sb.Append($"<size=70%><color=#9AD0FF>{m_Entries[Selected].Hint}</color></size>");
            paletteText.text = sb.ToString();
        }

        // ------------------------------------------------------------------ Pointing

        void UpdateHover()
        {
            Ray ray;
            if (m_Desktop)
            {
                var cam = Camera.main;
                if (cam == null || Mouse.current == null) { SetHover(false, default, default); return; }
                ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
            }
            else
            {
                if (rayOrigin == null) { SetHover(false, default, default); return; }
                ray = new Ray(rayOrigin.position, rayOrigin.forward);
            }

            bool hit = m_BoardView.RaycastCell(ray, m_Desktop ? 20f : maxRayDistance, out var cell, out var point);
            SetHover(hit, cell, point);
        }

        void SetHover(bool hit, Vector2Int cell, Vector3 point)
        {
            m_HasHover = hit;
            m_Hover = cell;

            if (m_Cursor == null && m_BoardView != null)
            {
                m_Cursor = Viz.Box(m_BoardView.transform, "Cursor", Vector3.zero, new Vector3(m_BoardView.CellSize * 0.98f, 0.0015f, m_BoardView.CellSize * 0.98f), m_BoardView.GhostMaterial, new Color(1f, 1f, 1f, 0.35f));
            }
            if (m_Cursor != null)
            {
                m_Cursor.SetActive(hit);
                if (hit) m_Cursor.transform.localPosition = m_BoardView.CellToLocal(cell) + new Vector3(0, 0.0015f, 0);
            }

            if (!m_Desktop && rayOrigin != null)
            {
                if (m_Line == null) CreateLine();
                m_Line.enabled = SessionBootstrap.Instance == null || SessionBootstrap.Instance.ResolvedRole == AppRole.Student;
                var end = hit ? point : rayOrigin.position + rayOrigin.forward * 0.25f;
                m_Line.SetPosition(0, rayOrigin.position);
                m_Line.SetPosition(1, end);
            }
            else if (m_Line != null) m_Line.enabled = false;
        }

        void CreateLine()
        {
            var go = new GameObject("Tool Ray");
            go.transform.SetParent(transform, false);
            m_Line = go.AddComponent<LineRenderer>();
            m_Line.positionCount = 2;
            m_Line.startWidth = 0.003f;
            m_Line.endWidth = 0.0015f;
            m_Line.useWorldSpace = true;
            m_Line.sharedMaterial = m_BoardView.UnlitMaterial;
            var color = SessionManager.Instance != null && SessionManager.Instance.TryGetLocal(out var me) ? me.Color : Color.white;
            Viz.Tint(m_Line, color);
        }

        // ------------------------------------------------------------------ Actions

        void HandleActions()
        {
            if (m_Entries.Count == 0) return;
            var entry = m_Entries[Selected];
            bool pressed = selectAction.action.WasPressedThisFrame();
            bool held = selectAction.action.IsPressed();
            bool removeHeld = removeModifierAction.action.IsPressed();

            if (removeDirectAction.action.WasPressedThisFrame() && m_HasHover) { m_Board.RequestRemove(m_Hover); Buzz(0.3f, 0.05f); }
            if (configureAction.action.WasPressedThisFrame() && m_HasHover) { m_Board.RequestConfigure(m_Hover); Buzz(0.3f, 0.05f); }

            if (!held) m_LastDragCell = new Vector2Int(-1, -1);

            if (entry.Kind == EntryKind.Action)
            {
                if (!pressed) return;
                switch (entry.Action)
                {
                    case ToolAction.Measure:
                        if (m_HasHover) m_Board.RequestAction(ToolAction.Measure, m_Hover);
                        break;
                    case ToolAction.Predict:
                        int output = m_HasHover && m_Board.Level != null ? m_Board.Level.OutputAt(m_Hover) : -1;
                        if (output >= 0) m_Board.RequestAction(ToolAction.Predict, m_Hover, output);
                        else ShowLocal("Point at an output lamp to predict.");
                        break;
                    default:
                        m_Board.RequestAction(entry.Action);
                        break;
                }
                Buzz(0.4f, 0.05f);
                return;
            }

            if (!m_HasHover) return;
            var tile = entry.Tile;

            if (pressed && removeHeld)
            {
                m_Board.RequestRemove(m_Hover);
                Buzz(0.3f, 0.05f);
                return;
            }

            bool occupied = m_Board.TryGetPlaced(m_Hover, out var existing, out _) || m_Board.Level.IsFixedCell(m_Hover);

            if (pressed)
            {
                if (!occupied) { m_Board.RequestPlace(m_Hover, tile, m_Rotation); m_LastDragCell = m_Hover; Buzz(0.5f, 0.05f); }
                else if (existing.TileId == m_Board.Content.TileId(tile) && tile.Rotatable) { m_Board.RequestRotate(m_Hover); Buzz(0.3f, 0.04f); }
                else ShowLocal("That cell is taken.");
                return;
            }

            // Hold + drag to draw wires along cells.
            if (held && tile.IsConductor && m_HasHover && m_Hover != m_LastDragCell && !occupied && !removeHeld)
            {
                m_Board.RequestPlace(m_Hover, tile, 0);
                m_LastDragCell = m_Hover;
                Buzz(0.25f, 0.03f);
            }
        }

        void UpdateGhost()
        {
            bool show = m_HasHover && m_Entries.Count > 0 && m_Entries[Selected].Kind == EntryKind.Tile;
            var tile = show ? m_Entries[Selected].Tile : null;
            bool free = show && !m_Board.TryGetPlaced(m_Hover, out _, out _) && !m_Board.Level.IsFixedCell(m_Hover) && !m_Board.Level.IsBlocked(m_Hover);
            show &= free;

            if (!show)
            {
                if (m_Ghost) m_Ghost.gameObject.SetActive(false);
                return;
            }

            int left = m_Board.Remaining(tile);
            m_BoardView.GhostColor = left != 0 ? m_BoardView.GhostAllowed : m_BoardView.GhostRefused;
            var key = (tile, tile.Rotatable ? m_Rotation : 0, m_Hover);
            if (m_Ghost == null || m_GhostKey.def != key.Item1 || m_GhostKey.rot != key.Item2)
            {
                if (m_Ghost) Destroy(m_Ghost.gameObject);
                m_Ghost = m_BoardView.CreateGhost(tile, m_Hover, key.Item2);
            }
            m_GhostKey = key;
            m_Ghost.gameObject.SetActive(true);
            m_Ghost.transform.localPosition = m_BoardView.CellToLocal(m_Hover) + new Vector3(0, 0.002f, 0);
            foreach (var r in m_Ghost.GetComponentsInChildren<Renderer>()) Viz.Tint(r, m_BoardView.GhostColor);
        }

        // ------------------------------------------------------------------ Feedback

        public event System.Action<string> LocalMessage;

        void ShowLocal(string message)
        {
            LocalMessage?.Invoke(message);
            Buzz(0.15f, 0.1f);
        }

        void OnFeedback(string message) => Buzz(0.8f, 0.15f);

        static void Buzz(float amplitude, float duration)
        {
            var device = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (device.isValid) device.SendHapticImpulse(0, amplitude, duration);
        }
    }
}
