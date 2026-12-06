using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// One grammar for every tool: pick it from your tool shelf, place it on the board, and it is live.
    ///
    ///   Action              Hands                                          Controllers                 Mouse (Editor)
    ///   Pick a part         pinch it on the tool shelf                     grip on it                  click it
    ///   Place a part        let go near a snap point (ghost shows)         let go                      let go
    ///   Draw a wire         touch a dot, slide, lift over another dot      trigger on a dot, drag,     drag
    ///                                                                      let go
    ///   Adjust a part       tap it                                         trigger click on it         click it
    ///   Remove a part       pinch it, drop it off the board                grip it, drop it off        drag it off
    ///   Point               point a finger (dot shows for all)             controller ray              mouse
    ///   Ping (pulse for all) pinch from a distance (hand ray on board)    B / Y on the ray's spot     right click
    ///   Test circuit        thumbs-up, or poke TEST                        A / X, or trigger on TEST   T, or click TEST
    ///
    /// A ring on the board shows which snap point a touch will pick; an outline shows which part a pinch will grab.
    /// The headset only sends requests. The host decides, and "Ask Blue for this" appears if you do not hold the tool.
    /// </summary>
    public class PlayerInteraction : MonoBehaviour
    {
        public HandInput input;
        public BoardPlacement placement;

        // Hand-tracking tuning, in metres and seconds.
        const float TouchDown = 0.012f;      // fingertip this close to the board surface (or below it) = touching
        const float TouchUp = 0.03f;         // and this far above it = lifted
        const float HoverHeight = 0.06f;     // hover ring shows below this height
        const float LookBack = 0.1f;         // a pinch or lift uses the target from this long before, so finger motion does not move it
        // Drawing a wire by touch (usability test 4 Dec: lines got lost or stopped halfway).
        const float WireLift = 0.045f;       // the fingertip must rise this far above the board to end a touch-drawn wire...
        const float WireLiftHold = 0.08f;    // ...and stay up this long: a wobble upwards while sliding is not a lift
        const float WireGrace = 0.6f;        // lifted away from any dot, or hand tracking lost: the line waits this long
        const float WireTrackingGrace = 0.4f;
        const float PinchAfterDraw = 0.4f;   // a hand pinch this soon after touch-drawing is ignored (tracking can misread a pointing finger)
        const float ButtonCooldown = 0.6f;   // one poke = one press
        // Poke or pinch (Quest test 6 Dec: drawing failed when the thumb was close to the pointing finger). In a poke the index
        // fingertip is the lowest point and the thumb stays above it; in a pinch on the board both tips are about level.
        const float PokeThumbAbove = 0.012f; // thumb tip at least this much higher than the index tip (board up) = poking posture
        const float PinchAimGap = 0.05f;     // thumb this close to the index tip (and not poking) = a pinch is coming

        enum Mode { Idle, DrawWire, TouchWire, DragProbe, HoldNew, HoldPart, MoveBoard }

        class Pointer
        {
            public bool Left;
            public Mode Mode;
            public int StartNode, SnapNode = -1, SnapA = -1, SnapB = -1;
            public Part Held;
            public Vector2 PressPos, LastPos;
            public float PressTime, LastAsk = -10f;
            public bool Moved;
            public PartView HeldView, Ghost;
            public LineRenderer DrawLine, RayLine, Ring, DropLine;
            /// <summary>Next to a part carried from the board: "Let go to remove" (off the board) or how to remove a wire.</summary>
            public TextMeshPro HoldTag;
            /// <summary>Hand: thumb and index are closing, a pinch (grab) is coming. Never while in the poking posture.</summary>
            public bool PinchAim;
            /// <summary>Hand: index pointing down at the board with the thumb above it. Touches draw and tap, even if the
            /// thumb is close enough to the index finger for the tracking to call it a pinch.</summary>
            public bool PokePose;
            public Transform FingerDot;
            public LineRenderer StartRing;
            public bool PreviewOk;
            public float LostSince = -1f, LiftedSince = -1f, DrawEndedAt = -10f, ReleasedAt = -1f;
            /// <summary>Hand: where the finger ray hit the board recently. The ray goes away when the fingers close,
            /// and the index finger curls while closing, so a pinch from a distance pings the spot from just before.</summary>
            public int TapHover = -1; // the tappable part this pointer is over (for the "Poke for 220 Ω" label)
            public readonly Vector2[] FarAimPos = new Vector2[16];
            public readonly float[] FarAimTime = new float[16];
            public int FarAimHead;

            // Where this pointer is on the board this frame.
            public bool On, Direct;
            public Vector2 Pos;
            public float Height, RayDistance;
            public Vector3 World;

            // The snap point a touch or pinch would pick (sticky), and its recent history.
            public int Hover = -1;
            public readonly NodeHistory HoverHistory = new NodeHistory(), SnapHistory = new NodeHistory();

            // Poking and touching with a fingertip.
            public bool PokeArmed = true, GuideArmed = true, TouchArmed = true, ThumbWasUp;
            public int PokePart = -1;
            public float PokeTime;
        }

        /// <summary>The last few targets with their times, to look back past the motion of a pinch or a lift.</summary>
        class NodeHistory
        {
            readonly float[] m_Time = new float[24];
            readonly int[] m_Node = new int[24];
            int m_Count, m_Head;

            public void Clear() => m_Count = 0;

            public void Push(int node, float time)
            {
                m_Head = (m_Head + 1) % m_Time.Length;
                m_Time[m_Head] = time;
                m_Node[m_Head] = node;
                m_Count = Mathf.Min(m_Count + 1, m_Time.Length);
            }

            /// <summary>The target at (or just before) the given time ago; the oldest one if the history is shorter.</summary>
            public int Ago(float seconds, float now, int fallback)
            {
                int result = fallback;
                for (int i = 0; i < m_Count; i++)
                {
                    int index = (m_Head - i + m_Time.Length) % m_Time.Length;
                    result = m_Node[index];
                    if (now - m_Time[index] >= seconds) break;
                }
                return result;
            }
        }

        readonly Pointer m_L = new Pointer { Left = true }, m_R = new Pointer();
        readonly float[] m_ButtonBlockedUntil = new float[BoardLayout.ButtonCount];
        BoardState m_Board;
        ToolShelf m_Shelf;
        GameFlow m_Flow;
        BoardView m_View;
        BoardHud m_Hud;
        PointerLayer m_Pointers;
        GuidePanel m_Guide;
        GameConfig m_Config;
        Transform m_Holder;
        float m_NextPointerSend, m_GuideBlockedUntil, m_AdjustBlockedUntil;
        int m_LastAdjustPart = -1;
        Vector2 m_LastActivePos;
        bool m_LastActiveLeft;
        HowToDemo m_HowTo;
        DemoHand m_DemoHand;
        // First-placement tip: the part types this player has been shown (or has tapped already). Once per session.
        readonly HashSet<PartType> m_Tipped = new HashSet<PartType>();
        bool m_TipCheck;

        bool Resolve()
        {
            if (m_Board != null) return m_View.Parts != null;
            m_Board = BoardState.Instance;
            if (m_Board == null) return false;
            m_Flow = m_Board.Flow;
            m_View = m_Board.GetComponent<BoardView>();
            m_Hud = m_Board.GetComponent<BoardHud>();
            m_Pointers = m_Board.GetComponent<PointerLayer>();
            m_Guide = m_Board.GetComponent<GuidePanel>();
            m_Shelf = m_Board.GetComponent<ToolShelf>();
            m_HowTo = m_Board.GetComponent<HowToDemo>();
            m_DemoHand = m_Board.GetComponent<DemoHand>();
            m_Practice = m_Board.GetComponent<PracticeBoard>();
            m_Config = m_Board.Config;
            m_Board.Changed += OnBoardChanged;
            m_Holder = new GameObject("Held Parts").transform;
            m_Board.Denied += OnDenied;
            m_Flow.StateChanged += OnFlowState;
            return m_View.Parts != null;
        }

        void OnDestroy()
        {
            if (m_Board != null) { m_Board.Denied -= OnDenied; m_Board.Changed -= OnBoardChanged; }
            if (m_Flow != null) m_Flow.StateChanged -= OnFlowState;
        }

        /// <summary>The test result, felt in both hands.</summary>
        void OnFlowState(RoundState before, RoundState now)
        {
            if (before.Phase != Phase.Testing) return;
            if (now.Phase == Phase.Solved) input.BuzzBoth(m_Config.haptics.success);
            else if (now.Phase == Phase.Building) input.BuzzBoth(m_Config.haptics.warning);
        }

        void OnDenied(string message)
        {
            m_Hud.Toast(m_LastActivePos, message);
            Sfx.Play(Sound.Tick, m_Board.transform.position, 0.8f);
            input.Buzz(m_LastActiveLeft, m_Config.haptics.warning);
        }

        SessionManager Session => SessionManager.Instance;
        int Seat => Session != null ? Session.LocalSeat : -1;
        Color SeatColor => Seat >= 0 ? m_Config.SeatColor(Seat) : Palette.White;
        bool Has(PartType tool) => Session != null && Tools.Has(Session.LocalToolMask, tool);

        // ------------------------------------------------------------------ Shared board, or this player's practice board

        PracticeBoard m_Practice;
        /// <summary>After the demo: this player's private practice board takes every part action.</summary>
        bool Practising => m_Practice != null && m_Practice.Active;
        IReadOnlyList<Part> Parts => Practising ? m_Practice.PartList : m_Board.PartList;
        bool TryGetPart(int id, out Part part) => Practising ? m_Practice.TryGet(id, out part) : m_Board.TryGet(id, out part);
        CircuitRenderer PartViews => Practising ? m_Practice.Renderer : m_View.Parts;
        Transform PartsRoot => Practising ? m_Practice.PartsRoot : m_View.PartsRoot;

        void RequestPlace(PartType type, byte a, byte b, float value)
        {
            if (Practising) PracticeResult(m_Practice.Place(type, a, b, value));
            else m_Board.PlaceRpc(type, a, b, value);
        }

        void RequestMove(ushort id, byte a, byte b)
        {
            if (Practising) PracticeResult(m_Practice.Move(id, a, b));
            else m_Board.MoveRpc(id, a, b);
        }

        void RequestRemove(ushort id)
        {
            if (Practising) PracticeResult(m_Practice.Remove(id));
            else m_Board.RemoveRpc(id);
        }

        void RequestAdjust(ushort id)
        {
            if (Practising) PracticeResult(m_Practice.Adjust(id));
            else m_Board.AdjustRpc(id);
        }

        void PracticeResult(string error)
        {
            if (string.IsNullOrEmpty(error)) return;
            m_Hud.Toast(m_LastActivePos, error);
            input.Buzz(m_LastActiveLeft, m_Config.haptics.warning);
        }

        /// <summary>The demo runs: watch only, so nothing on the board offers itself to be touched (no rings, badges or tips).</summary>
        bool Watching => m_Flow != null && m_Flow.IsSpawned && m_Flow.State.Value.Phase == Phase.Tutorial;

        /// <summary>The cell whose flip icon is at this board position, or -1.</summary>
        int FlipIconAt(Vector2 pos, float slack)
        {
            foreach (var part in Parts)
                if (PartView.HasFlipIcon(part.Type) && Vector2.Distance(pos, PartView.FlipIconPos(part)) < PartView.FlipIconRadius + slack)
                    return part.Id;
            return -1;
        }

        void Update()
        {
            if (input == null || !Resolve()) return;
            m_Hud.LocalDebug = m_Config.showInputDebug && !input.Desktop
                ? input.DebugText + (m_L.PokePose ? "  L poke" : m_L.PinchAim ? "  L pinch-aim" : "") + (m_R.PokePose ? "  R poke" : m_R.PinchAim ? "  R pinch-aim" : "")
                : "";
            Process(m_L, input.Left);
            Process(m_R, input.Right);
            SendPointer();
            UpdateTapCues();
        }

        // ------------------------------------------------------------------ Per hand

        void Process(Pointer ptr, PointerInput p)
        {
            if (!p.Tracked)
            {
                // A touch-drawn wire survives a short tracking dropout: fast moves, or the hand hidden for a moment.
                float now = Time.unscaledTime;
                if (ptr.Mode == Mode.TouchWire && (ptr.LostSince < 0f || now - ptr.LostSince < WireTrackingGrace))
                {
                    if (ptr.LostSince < 0f) ptr.LostSince = now;
                    return;
                }
                Cancel(ptr);
                ShowRay(ptr, p, false);
                ShowRing(ptr, -1);
                ShowFingerDot(ptr, p, false);
                ptr.Hover = -1;
                return;
            }

            ptr.LostSince = -1f;
            ComputeHit(ptr, p);
            ShowRay(ptr, p, !p.IsMouse && (p.IsHand ? ptr.On && !ptr.Direct : true));
            if (ptr.On) { ptr.LastPos = ptr.Pos; m_LastActivePos = ptr.Pos; m_LastActiveLeft = ptr.Left; }
            if (p.IsHand && ptr.On && !ptr.Direct)
            {
                ptr.FarAimHead = (ptr.FarAimHead + 1) % ptr.FarAimPos.Length;
                ptr.FarAimPos[ptr.FarAimHead] = ptr.Pos;
                ptr.FarAimTime[ptr.FarAimHead] = Time.unscaledTime;
            }
            // "How to use" replay on this board: hands off the real circuit; a thumbs-up (A / X, T) goes back.
            if (m_HowTo != null && m_HowTo.Active)
            {
                if (ptr.Mode != Mode.Idle) Cancel(ptr);
                bool thumb = p.ThumbsUp && !ptr.ThumbWasUp;
                ptr.ThumbWasUp = p.ThumbsUp;
                if (thumb || p.ConfirmDown)
                {
                    m_HowTo.End("thumbs_up");
                    input.Buzz(ptr.Left, m_Config.haptics.press);
                }
                ptr.Hover = ptr.TapHover = -1;
                ShowRing(ptr, -1);
                ShowFingerDot(ptr, p, false);
                return;
            }

            if (p.IsHand) UpdateHandHover(ptr, p);
            else ptr.Hover = ptr.On && placement.Pinned && !Watching ? NearestNode(ptr.Pos, m_Config.snapRadius) : -1;

            // Thumbs-up, or A / X: confirm the test.
            if (p.ThumbsUp && !ptr.ThumbWasUp) Vote(true);
            ptr.ThumbWasUp = p.ThumbsUp;
            if (p.ConfirmDown) Vote(!HasVoted);
            if (p.PingDown && ptr.On) Ping(ptr, ptr.Pos); // B / Y, or the right mouse button

            switch (ptr.Mode)
            {
                case Mode.Idle:
                    // Right after drawing by touch, a "pinch" is most likely the tracking misreading the pointing finger:
                    // it must not grab (and carry away) the wire that was just drawn or one next to it.
                    bool justDrew = p.IsHand && Time.unscaledTime - ptr.DrawEndedAt < PinchAfterDraw;
                    // Fingertip at a dot in the poking posture: a "pinch" is the thumb resting near the index finger, not a grab.
                    // The same during a tap on a part that already started. Pinching a part, or a wire away from its dots, still grabs it.
                    bool pokeWins = p.IsHand && ptr.PokePose && (ptr.Hover >= 0 || ptr.PokePart >= 0);
                    if ((p.PrimaryDown || p.GrabDown) && !justDrew && !pokeWins) BeginPress(ptr, p);
                    else if (p.IsHand) Poke(ptr, p);
                    break;
                case Mode.DrawWire:
                case Mode.DragProbe:
                    UpdateDraw(ptr, p);
                    break;
                case Mode.TouchWire:
                    UpdateTouchWire(ptr, p);
                    break;
                case Mode.HoldNew:
                case Mode.HoldPart:
                    UpdateHold(ptr, p);
                    break;
                case Mode.MoveBoard:
                    // Hand tracking can drop a pinch for a frame or two: the board stays held through a short gap.
                    if (p.Grab) { ptr.ReleasedAt = -1f; placement.Drag(p); }
                    else if (ptr.ReleasedAt < 0f) ptr.ReleasedAt = Time.unscaledTime;
                    bool released = !p.Grab && (!p.IsHand || Time.unscaledTime - ptr.ReleasedAt > BoardReleaseGrace);
                    if (released || placement.Pinned || !placement.Dragging) { placement.EndDrag(); ptr.Mode = Mode.Idle; }
                    break;
            }

            ptr.TapHover = ptr.Mode == Mode.Idle ? FindTapHover(ptr, p) : -1;
            bool drawing = ptr.Mode == Mode.DrawWire || ptr.Mode == Mode.TouchWire || ptr.Mode == Mode.DragProbe;
            ShowRing(ptr, drawing ? ptr.SnapNode : ptr.Mode == Mode.Idle ? ptr.Hover : -1);
            ShowFingerDot(ptr, p, p.IsHand);
        }

        void ComputeHit(Pointer ptr, PointerInput p)
        {
            var board = m_Board.transform;
            ptr.On = ptr.Direct = false;
            bool holding = ptr.Mode == Mode.HoldNew || ptr.Mode == Mode.HoldPart;

            // Touching: the pinch point or controller is right above the board.
            if (!p.IsMouse)
            {
                var local = board.InverseTransformPoint(p.HoldPoint);
                float reach = holding ? 0.16f : p.IsHand ? 0.07f : 0.045f;
                if (BoardLayout.Inside(BoardLayout.Flat(local), 0.02f) && local.y > -0.06f && local.y < reach)
                {
                    ptr.On = ptr.Direct = true;
                    ptr.Pos = BoardLayout.Flat(local);
                    ptr.Height = local.y;
                    ptr.World = board.TransformPoint(new Vector3(local.x, 0f, local.z));
                    return;
                }
            }

            // Pointing from a distance: controller ray, finger ray or mouse.
            if (!p.RayValid) return;
            var origin = board.InverseTransformPoint(p.Ray.origin);
            var dir = board.InverseTransformDirection(p.Ray.direction);
            if (dir.y > -0.05f || origin.y <= 0f) return;
            float t = -origin.y / dir.y;
            if (t > (p.IsHand ? 0.6f : p.IsMouse ? 10f : 2.5f)) return;
            var hit = origin + dir * t;
            if (!BoardLayout.Inside(BoardLayout.Flat(hit), 0.01f)) return;
            ptr.On = true;
            ptr.Pos = BoardLayout.Flat(hit);
            ptr.Height = 0f;
            ptr.RayDistance = t;
            ptr.World = board.TransformPoint(hit);
        }

        // ------------------------------------------------------------------ Target selection

        static int NearestNode(Vector2 pos, float radius)
        {
            int node = BoardLayout.NearestNode(pos, out float distance);
            return distance <= radius ? node : -1;
        }

        /// <summary>
        /// The snap point near a position, sticky: the current one stays until another is clearly closer.
        /// Stops the target from flickering between two points when the hand sits between them.
        /// </summary>
        int Sticky(int current, Vector2 pos, float radius, int exclude = -1)
        {
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int n = 0; n < Grid.NodeCount; n++)
            {
                if (n == exclude) continue;
                float d = Vector2.Distance(pos, BoardLayout.NodePos(n));
                if (d < bestDistance) { bestDistance = d; best = n; }
            }
            if (bestDistance > radius) best = -1;
            if (current < 0 || current == exclude || current == best) return best;
            float currentDistance = Vector2.Distance(pos, BoardLayout.NodePos(current));
            if (currentDistance > radius * 1.15f) return best;
            return best >= 0 && bestDistance < currentDistance - 0.008f ? best : current;
        }

        /// <summary>
        /// Which snap point the index fingertip is over (for drawing wires by touch). While the fingers close for a pinch
        /// there is none: a pinch grabs a part, and the outline around that part shows which one.
        /// </summary>
        void UpdateHandHover(Pointer ptr, PointerInput p)
        {
            int hover = -1;
            ptr.PokePose = IsPokePose(p);
            ptr.PinchAim = p.PinchGap < PinchAimGap && !ptr.PokePose;
            if (placement.Pinned && ptr.Mode == Mode.Idle && !ptr.PinchAim && !Watching)
            {
                var local = m_Board.transform.InverseTransformPoint(p.Tip);
                var pos = BoardLayout.Flat(local);
                if (BoardLayout.Inside(pos, 0.01f) && local.y < HoverHeight && local.y > -0.06f && m_Hud.ButtonAt(pos) < 0)
                    hover = Sticky(ptr.Hover, pos, m_Config.snapRadius * 1.1f);
                if (hover >= 0 && OnPartBody(pos, hover)) hover = -1; // over a part: no ring, a touch is a tap there
            }
            ptr.Hover = hover;
            ptr.HoverHistory.Push(hover, Time.unscaledTime);
        }

        /// <summary>Index finger out and its tip near the board, with the thumb clearly above the tip: pointing to poke.</summary>
        bool IsPokePose(PointerInput p)
        {
            if (!p.IsHand || !p.IndexExtended) return false;
            var board = m_Board.transform;
            float tip = board.InverseTransformPoint(p.Tip).y, thumb = board.InverseTransformPoint(p.ThumbTip).y;
            return tip < HoverHeight && tip > -0.06f && thumb - tip > PokeThumbAbove;
        }

        /// <summary>Move mode: a pinch this close to the board (its edges, the shelf, a little above or below) grabs it.</summary>
        bool NearBoard(Vector3 world)
        {
            var local = m_Board.transform.InverseTransformPoint(world);
            return BoardLayout.Inside(BoardLayout.Flat(local), BoardGrabMargin) && local.y > -0.12f && local.y < 0.18f;
        }

        const float BoardGrabMargin = 0.1f, BoardReleaseGrace = 0.15f;

        /// <summary>How far from a part (on the board, in metres) a pinch still grabs it.</summary>
        const float HandGrabReach = 0.025f;

        /// <param name="wholeLength">Hand pinch or tap: measure to the whole part, ends included, and prefer what this player
        /// can act on (their own tools, bodies over wires), so a teammate's wire next to your resistor does not steal the pinch.
        /// Otherwise the middle only, so a pointer near a part's end picks the snap point instead.</param>
        /// <param name="adjustableOnly">Tap: only parts a tap can change (resistor, cell, switch).</param>
        void PickTarget(Vector2 pos, out int node, out float nodeDistance, out Part part, out bool hasPart, out float partDistance,
            bool wholeLength = false, bool adjustableOnly = false)
        {
            node = BoardLayout.NearestNode(pos, out nodeDistance);
            part = default;
            hasPart = false;
            partDistance = float.MaxValue;
            float bestScore = float.MaxValue;
            var parts = Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                var candidate = parts[i];
                if (adjustableOnly && !Tools.Tappable(candidate.Type)) continue;
                Vector2 a = BoardLayout.NodePos(candidate.A), b = BoardLayout.NodePos(candidate.B);
                float d;
                if (candidate.Type == PartType.Voltmeter) d = Vector2.Distance(pos, BoardLayout.MeterBodyPos(candidate.A, candidate.B)) - 0.014f;
                else if (wholeLength) d = BoardLayout.DistanceToSegment(pos, a, b) - (candidate.Type == PartType.Wire ? 0.004f : 0.01f);
                else d = BoardLayout.DistanceToSegment(pos, Vector2.Lerp(a, b, 0.3f), Vector2.Lerp(a, b, 0.7f));
                d = Mathf.Max(0f, d);
                float score = d;
                if (wholeLength)
                {
                    if (candidate.Type == PartType.Wire) score += 0.008f;            // thin and long: bodies win
                    if (Has(candidate.Type) || m_Config.anyoneCanRemove) score -= 0.01f; // yours wins over a teammate's
                }
                if (score < bestScore) { bestScore = score; partDistance = d; part = candidate; hasPart = true; }
            }
        }

        /// <summary>Close to a snap point the point wins; otherwise the part under the pointer.</summary>
        bool PartWins(float nodeDistance, bool hasPart, float partDistance) =>
            hasPart && partDistance < 0.028f && nodeDistance >= 0.015f && partDistance < nodeDistance;

        bool FindProbe(Vector2 pos, out Part meter, out bool isA)
        {
            var parts = Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i].Type != PartType.Voltmeter) continue;
                meter = parts[i];
                if (Vector2.Distance(pos, BoardLayout.NodePos(meter.A)) < 0.022f) { isA = true; return true; }
                if (Vector2.Distance(pos, BoardLayout.NodePos(meter.B)) < 0.022f) { isA = false; return true; }
            }
            meter = default;
            isA = false;
            return false;
        }

        // ------------------------------------------------------------------ Press

        void BeginPress(Pointer ptr, PointerInput p)
        {
            bool oneButton = p.IsHand || p.IsMouse;
            ptr.PressPos = ptr.Pos;
            ptr.PressTime = Time.unscaledTime;
            ptr.Moved = false;
            ptr.PokePart = -1;

            // 1. Board not pinned (move mode): the only things to do are moving it and pinning it. A pinch or grip on the
            // board, near its edges or shelf, or (hands) aimed at it from a distance grabs it; nothing else can take the pinch.
            if (!placement.Pinned)
            {
                int pinButton = ptr.On ? m_Hud.ButtonAt(ptr.Pos) : -1;
                if (pinButton >= 0 && p.PrimaryDown && !p.IsHand) { PressButton(ptr, pinButton); return; }
                if (!p.GrabDown || (p.IsHand && ptr.Direct && pinButton >= 0)) return; // fingers poke Pin, not pinch it
                bool near = NearBoard(p.HoldPoint);
                bool farAim = p.IsHand && !ptr.Direct && RecentFarAim(ptr, out _);
                if (!near && !farAim && !(ptr.On && !p.IsHand)) return;
                // Hands always hold the board at the pinch point (also from a distance): it follows the hand one to one.
                placement.BeginDrag(p, p.IsHand || near, ptr.RayDistance);
                ptr.Mode = Mode.MoveBoard;
                ptr.ReleasedAt = -1f;
                Feedback(ptr, Sound.Tick, m_Config.haptics.grab);
                InteractionLog.Record("board_grab", "", "", p.IsHand ? (near ? "pinch" : "pinch_far") : "grip");
                return;
            }

            // 2. The tool shelf at the front of the board.
            if (p.GrabDown && m_Shelf != null && m_Shelf.TryPick(p, out var item))
            {
                ptr.Held = new Part { Type = item.Type, Value = item.Value, Owner = (sbyte)Seat };
                ptr.Mode = Mode.HoldNew;
                BeginHoldVisual(ptr);
                Feedback(ptr, Sound.Tick, m_Config.haptics.grab);
                return;
            }

            // 3. The tool guide (controller trigger or mouse; fingers poke it).
            if (p.PrimaryDown && !p.IsHand && m_Guide != null && m_Guide.Raycast(p.Ray, out var guidePos, out float guideDistance) &&
                (!ptr.On || (!ptr.Direct && guideDistance < ptr.RayDistance)))
            {
                m_Guide.Click(guidePos);
                input.Buzz(ptr.Left, m_Config.haptics.press);
                return;
            }

            // Hands: a pinch from a distance (not touching the board) pings the spot the finger ray pointed at just before.
            if (p.IsHand && !ptr.Direct)
            {
                if (RecentFarAim(ptr, out var aim)) Ping(ptr, aim);
                return;
            }
            if (!ptr.On) return;

            int button = m_Hud.ButtonAt(ptr.Pos);
            bool canTouch = ptr.Direct || !p.IsHand; // hands work by touch, not from a distance

            // 4. Buttons on the board (fingers poke them instead).
            if (button >= 0)
            {
                if (p.PrimaryDown && !p.IsHand) PressButton(ptr, button);
                return;
            }
            if (!canTouch) return;

            // Controller trigger (or mouse) on a cell's flip icon: turn the cell round.
            if (p.PrimaryDown && !p.IsHand)
            {
                int icon = FlipIconAt(ptr.Pos, 0.004f);
                if (icon >= 0 && TryGetPart((ushort)icon, out var cell)) { TryAdjust(ptr, cell); return; }
            }

            // Hands draw wires by touching the board, so a pinch only grabs: any part along its whole length.
            PickTarget(ptr.Pos, out int node, out float nodeDistance, out var part, out bool hasPart, out float partDistance, p.IsHand);
            bool partWins = PartWins(nodeDistance, hasPart, partDistance);

            // A hand uses the point it was aiming at a moment ago: closing the fingers moves the pinch point.
            int aimed = p.IsHand ? ptr.HoverHistory.Ago(LookBack, Time.unscaledTime, ptr.Hover) : -1;
            if (aimed >= 0 && !p.IsHand) { node = aimed; nodeDistance = 0f; partWins = false; }

            // 5. A voltmeter probe: drag it to another point.
            var probePos = aimed >= 0 ? BoardLayout.NodePos(aimed) : ptr.Pos;
            if (p.GrabDown && FindProbe(probePos, out var meter, out bool isA) && (Has(PartType.Voltmeter) || !oneButton || !Has(PartType.Wire)))
            {
                if (!EditOpen(ptr)) return;
                if (!Has(PartType.Voltmeter)) { Ask(ptr, PartType.Voltmeter, meter.Position); return; }
                ptr.Held = meter;
                ptr.StartNode = isA ? meter.B : meter.A; // the end that stays
                ptr.Mode = Mode.DragProbe;
                BeginDrawVisual(ptr);
                Feedback(ptr, Sound.Tick, m_Config.haptics.grab);
                return;
            }

            // 6. A snap point: draw a wire from it (controllers and mouse; hands touch the board instead).
            if (!p.IsHand && p.PrimaryDown && !partWins && nodeDistance < m_Config.snapRadius)
            {
                StartWire(ptr, node, Mode.DrawWire);
                return;
            }

            if (!hasPart || partDistance > (p.IsHand ? HandGrabReach : 0.03f)) return;

            // 7. A part: pick it up (pinch, grip, mouse) or adjust it (controller trigger).
            if (p.GrabDown)
            {
                if (!EditOpen(ptr)) return;
                if (!Has(part.Type) && !m_Config.anyoneCanRemove) { Ask(ptr, part.Type, part.Position); return; }
                ptr.Held = part;
                ptr.Mode = Mode.HoldPart;
                PartViews.SetVisible(part.Id, false);
                BeginHoldVisual(ptr);
                Feedback(ptr, Sound.Tick, m_Config.haptics.grab);
            }
            else if (p.PrimaryDown) TryAdjust(ptr, part);
        }

        void StartWire(Pointer ptr, int node, Mode mode)
        {
            if (!EditOpen(ptr)) return;
            if (!Has(PartType.Wire)) { Ask(ptr, PartType.Wire, Grid.Name(node)); return; }
            ptr.StartNode = node;
            ptr.Mode = mode;
            BeginDrawVisual(ptr);
            Feedback(ptr, Sound.Tick, m_Config.haptics.grab);
        }

        bool EditOpen(Pointer ptr)
        {
            if (Practising || m_Flow.CanEdit) return true;
            string why = !m_Board.IsSpawned ? "Not connected"
                : m_Flow.State.Value.Paused ? "Paused"
                : m_Flow.State.Value.Phase == Phase.Tutorial ? "Just watch for now"
                : m_Flow.State.Value.Phase == Phase.Dealing ? "One moment: new tools" : "Not now";
            Warn(ptr, why);
            return false;
        }

        /// <summary>The player tried a tool they do not hold: show who to ask, and log it as a request-for-help moment.</summary>
        void Ask(Pointer ptr, PartType tool, string position)
        {
            if (Practising) { Warn(ptr, "In the practice you use only your own tools"); return; }
            if (Time.unscaledTime - ptr.LastAsk < 1.2f) return;
            ptr.LastAsk = Time.unscaledTime;
            m_Hud.Toast(ptr.LastPos, m_Board.AskText(tool));
            Feedback(ptr, Sound.Tick, m_Config.haptics.warning);
            string holder = Session != null && Session.TryFindHolder(tool, out var who) ? who.Code : "";
            InteractionLog.Record("ask", m_Config.ToolName(tool), position, holder);
        }

        void TryAdjust(Pointer ptr, Part part)
        {
            if (!Tools.Tappable(part.Type)) return; // wires, meters: nothing to adjust
            // One tap = one change, even if hand tracking reports the tap twice.
            if (part.Id == m_LastAdjustPart && Time.unscaledTime < m_AdjustBlockedUntil) return;
            if (!EditOpen(ptr)) return;
            if (!Has(part.Type)) { Ask(ptr, part.Type, part.Position); return; }
            m_LastAdjustPart = part.Id;
            m_AdjustBlockedUntil = Time.unscaledTime + 0.5f;
            RequestAdjust(part.Id);
            m_Tipped.Add(part.Type); // knows how already: no first-placement tip for this type
            input.Buzz(ptr.Left, m_Config.haptics.press);
        }

        void Feedback(Pointer ptr, Sound sound, HapticPattern haptic)
        {
            Sfx.Play(sound, ptr.On ? ptr.World : m_Board.transform.position, 0.9f);
            input.Buzz(ptr.Left, haptic);
        }

        /// <summary>An error message next to the hand, with the warning vibration.</summary>
        void Warn(Pointer ptr, string message)
        {
            m_Hud.Toast(ptr.LastPos, message);
            input.Buzz(ptr.Left, m_Config.haptics.warning);
        }

        // ------------------------------------------------------------------ Buttons, votes

        bool HasVoted => Seat >= 0 && (m_Flow.State.Value.Votes & (1 << Seat)) != 0;

        void Vote(bool on)
        {
            if (!m_Board.IsSpawned || Seat < 0 || Practising) return; // the practice ends by itself
            if (!m_Flow.CanVote) { if (on) m_Hud.Toast(BoardLayout.ButtonPos[0] + new Vector2(0f, 0.04f), "Nothing to test yet"); return; }
            if (on == HasVoted) return;
            m_Flow.VoteRpc(on);
            Sfx.Play(Sound.Click, m_Board.transform.position, 0.9f);
            // The tutorial waits for everyone: confirm this player's thumbs-up was read (the sign shows who is ready).
            if (on && Watching) m_Hud.Toast(BoardLayout.ButtonPos[0] + new Vector2(0f, 0.05f), "Thumbs-up seen: you are ready");
        }

        void PressButton(Pointer ptr, int button)
        {
            // One press per button per cooldown, whichever hand or input it comes from.
            if (Time.unscaledTime < m_ButtonBlockedUntil[button]) return;
            m_ButtonBlockedUntil[button] = Time.unscaledTime + ButtonCooldown;

            m_Hud.PressVisual(button);
            input.Buzz(ptr.Left, m_Config.haptics.press);
            switch ((BoardLayout.Button)button)
            {
                case BoardLayout.Button.Test: Vote(!HasVoted); break;
                case BoardLayout.Button.Undo:
                    if (Practising) m_Practice.Undo();
                    else if (m_Board.IsSpawned) m_Board.UndoRpc();
                    break;
                case BoardLayout.Button.Pin:
                    placement.TogglePin();
                    // Into move mode: nothing half-done (a wire, a held part) may keep a hand busy.
                    if (!placement.Pinned) { Cancel(m_L); Cancel(m_R); }
                    break;
                case BoardLayout.Button.Guide: if (m_Guide != null) m_Guide.ToggleFold(); break;
                case BoardLayout.Button.Flow:
                    FlowView.Toggle();
                    InteractionLog.Record(FlowView.On ? "flow_on" : "flow_off");
                    break;
            }
        }

        // ------------------------------------------------------------------ Touching with a fingertip

        void Poke(Pointer ptr, PointerInput p)
        {
            float now = Time.unscaledTime;

            // The guide panel.
            if (m_Guide != null && m_Guide.Project(p.Tip, out var guidePos, out float guideHeight))
            {
                if (guideHeight < 0.008f && ptr.GuideArmed && p.IndexExtended && now >= m_GuideBlockedUntil)
                {
                    ptr.GuideArmed = false;
                    m_GuideBlockedUntil = now + 0.5f;
                    m_Guide.Click(guidePos);
                }
                else if (guideHeight > 0.03f) ptr.GuideArmed = true;
            }
            else ptr.GuideArmed = true;

            var local = m_Board.transform.InverseTransformPoint(p.Tip);
            var pos = BoardLayout.Flat(local);
            float height = local.y;
            // Pinching blocks pokes, unless the hand is in the poking posture (thumb held above the fingertip).
            bool pinched = p.Primary && !ptr.PokePose;
            if (!BoardLayout.Inside(pos, 0.01f) || height > 0.08f || height < -0.06f)
            {
                ptr.PokeArmed = ptr.TouchArmed = true;
                ptr.PokePart = -1;
                return;
            }

            // Buttons: press down onto them. Re-armed only after the finger is clearly lifted.
            int button = m_Hud.ButtonAt(pos);
            if (button >= 0)
            {
                float top = m_Hud.ButtonHeight(button);
                bool allowed = placement.Pinned || button == (int)BoardLayout.Button.Pin || button == (int)BoardLayout.Button.Guide;
                if (height < top + 0.004f && ptr.PokeArmed && p.IndexExtended && !pinched)
                {
                    ptr.PokeArmed = false;
                    if (allowed) PressButton(ptr, button);
                }
                else if (height > top + 0.03f) ptr.PokeArmed = true;
                ptr.TouchArmed = false; // sliding off a button must not start a wire
                return;
            }

            if (height > 0.04f) ptr.PokeArmed = true;
            if (height > TouchUp) ptr.TouchArmed = true;
            if (!placement.Pinned) return;

            // Touch a snap point: start drawing a wire. Slide over the board and lift over another point to place it.
            // On the body of a resistor, cell or switch a touch is a tap instead (to change it), even near a dot.
            if (height < TouchDown && ptr.TouchArmed && p.IndexExtended && !pinched && ptr.Hover >= 0 && !OnPartBody(pos, ptr.Hover))
            {
                ptr.TouchArmed = false;
                ptr.PokeArmed = false;
                ptr.PressPos = pos;
                ptr.LastPos = pos;
                StartWire(ptr, ptr.Hover, Mode.TouchWire);
                if (ptr.Mode == Mode.TouchWire) return;
            }

            // Parts: a tap (down and up again, without pinching) cycles the value, flips or switches.
            if (ptr.PokePart >= 0)
            {
                if (pinched || now - ptr.PokeTime > 0.9f) ptr.PokePart = -1; // it became a grab, or the finger just rests there
                else if (height > 0.032f)
                {
                    if (TryGetPart(ptr.PokePart, out var tapped)) TryAdjust(ptr, tapped);
                    ptr.PokePart = -1;
                }
                return;
            }
            if (height > 0.022f || !ptr.PokeArmed || !p.IndexExtended || pinched) return;
            // A cell's flip icon first, then parts it can change, over their whole body, so wires nearby never get in the way.
            int icon = FlipIconAt(pos, 0.006f);
            if (icon >= 0) ptr.PokePart = icon;
            else
            {
                PickTarget(pos, out _, out _, out var part, out bool hasPart, out float partDistance, true, true);
                if (!hasPart || partDistance > 0.022f) return;
                ptr.PokePart = part.Id;
            }
            ptr.PokeTime = now;
            ptr.PokeArmed = false;
        }

        /// <summary>The fingertip is on the body of a part a tap can change, and not right on the dot.</summary>
        bool OnPartBody(Vector2 pos, int node)
        {
            if (node >= 0 && Vector2.Distance(pos, BoardLayout.NodePos(node)) < 0.012f) return false; // right on the dot: draw
            if (FlipIconAt(pos, 0.004f) >= 0) return true;
            foreach (var part in Parts)
            {
                if (!Tools.NeedsAdjacent(part.Type)) continue;
                Vector2 a = BoardLayout.NodePos(part.A), b = BoardLayout.NodePos(part.B);
                if (BoardLayout.DistanceToSegment(pos, Vector2.Lerp(a, b, 0.18f), Vector2.Lerp(a, b, 0.82f)) < 0.014f) return true;
            }
            return false;
        }

        void UpdateTouchWire(Pointer ptr, PointerInput p)
        {
            if (!p.IsHand) { Cancel(ptr); return; }
            // A pinch while drawing is ignored rather than cancelling the line: hand tracking can briefly read a
            // pointing finger on the table as a pinch.
            var local = m_Board.transform.InverseTransformPoint(p.Tip);
            var pos = BoardLayout.Flat(local);
            float height = local.y;
            float now = Time.unscaledTime;
            bool down = height < WireLift;
            if (down && BoardLayout.Inside(pos, 0.03f)) ptr.LastPos = pos;

            int snap = down && BoardLayout.Inside(pos, 0.02f) ? Sticky(ptr.SnapNode, pos, m_Config.snapRadius * 1.25f, ptr.StartNode) : -1;
            if (snap != ptr.SnapNode)
            {
                ptr.SnapNode = snap;
                if (snap >= 0) Feedback(ptr, Sound.Tick, m_Config.haptics.select);
            }
            if (down)
            {
                ptr.SnapHistory.Push(snap, now);
                ptr.LiftedSince = -1f;
                DrawPreview(ptr, snap >= 0 ? BoardLayout.NodePos(snap) : ptr.LastPos);
                TintPreview(ptr, snap >= 0 && CircuitRules.CanPlace(Parts, PartType.Wire, ptr.StartNode, snap) == PlaceError.None);
                return;
            }

            // Lifted. Place the wire on the dot the finger was on just before lifting; after a fast slide, the nearest dot.
            if (ptr.LiftedSince < 0f) ptr.LiftedSince = now;
            float lifted = now - ptr.LiftedSince;
            int end = ptr.SnapHistory.Ago(LookBack, ptr.LiftedSince, -1);
            if (end < 0 || end == ptr.StartNode) end = NearestNode(ptr.LastPos, m_Config.snapRadius * 1.8f);
            if (end == ptr.StartNode) end = -1;
            if (end >= 0)
            {
                if (lifted < WireLiftHold && height < 0.07f) return; // a short wobble upwards is not a lift
                if (EditOpen(ptr))
                {
                    var error = CircuitRules.CanPlace(Parts, PartType.Wire, ptr.StartNode, end);
                    if (error == PlaceError.None) { RequestPlace(PartType.Wire, (byte)ptr.StartNode, (byte)end, 0f); Feedback(ptr, Sound.Click, m_Config.haptics.place); }
                    else Warn(ptr, CircuitRules.Describe(error));
                }
                ptr.DrawEndedAt = now;
                Cancel(ptr);
                return;
            }

            // Lifted away from every dot: keep the line a moment, so the finger can come back down and carry on.
            if (lifted < WireGrace && height < 0.15f) return;
            Warn(ptr, "Lift over a dot to place the wire");
            ptr.DrawEndedAt = now;
            Cancel(ptr);
        }

        /// <summary>The wire preview turns green when lifting now would place it.</summary>
        void TintPreview(Pointer ptr, bool ok)
        {
            if (ptr.DrawLine == null || ptr.PreviewOk == ok) return;
            ptr.PreviewOk = ok;
            Shapes.Tint(ptr.DrawLine, ok ? Palette.Good : Palette.Graphite);
            if (ptr.Ring != null) Shapes.Tint(ptr.Ring, ok ? Palette.Good : Color.white);
        }

        // ------------------------------------------------------------------ Drawing a wire / dragging a probe

        void BeginDrawVisual(Pointer ptr)
        {
            if (ptr.DrawLine == null)
            {
                ptr.DrawLine = Shapes.Line(m_Board.transform, "Wire Preview", 0.006f, Palette.Graphite);
                ptr.DrawLine.transform.localRotation = Shapes.OnSurface;
                ptr.DrawLine.transform.localPosition = new Vector3(0f, 0.012f, 0f);
                ptr.DrawLine.positionCount = 2;
            }
            ptr.DrawLine.gameObject.SetActive(true);
            ptr.PreviewOk = true;
            TintPreview(ptr, false);
            ptr.LiftedSince = -1f;
            ptr.SnapNode = -1;
            ptr.SnapHistory.Clear();
            ShowStartRing(ptr, ptr.StartNode);
            DrawPreview(ptr, BoardLayout.NodePos(ptr.StartNode));
        }

        void DrawPreview(Pointer ptr, Vector2 to)
        {
            var from = BoardLayout.NodePos(ptr.StartNode);
            ptr.DrawLine.SetPosition(0, new Vector3(from.x, -from.y, 0f));
            ptr.DrawLine.SetPosition(1, new Vector3(to.x, -to.y, 0f));
        }

        void UpdateDraw(Pointer ptr, PointerInput p)
        {
            bool probe = ptr.Mode == Mode.DragProbe;
            if (probe && !TryGetPart(ptr.Held.Id, out _)) { Cancel(ptr); return; } // someone removed it meanwhile
            float now = Time.unscaledTime;

            int end = ptr.On ? Sticky(ptr.SnapNode, ptr.Pos, m_Config.snapRadius * 1.3f, ptr.StartNode) : -1;
            if (end != ptr.SnapNode)
            {
                ptr.SnapNode = end;
                if (end >= 0) Feedback(ptr, Sound.Tick, m_Config.haptics.select); // every snap clicks
            }
            ptr.SnapHistory.Push(end, now);
            DrawPreview(ptr, end >= 0 ? BoardLayout.NodePos(end) : ptr.LastPos);

            bool held = probe ? p.Grab : p.Primary;
            if (held) return;

            // Opening the fingers moves the pinch point: use where it was just before.
            if (p.IsHand) end = ptr.SnapHistory.Ago(LookBack, now, end);
            if (end >= 0 && EditOpen(ptr))
            {
                if (probe)
                {
                    bool movedA = ptr.StartNode == ptr.Held.B;
                    int a = movedA ? end : ptr.Held.A, b = movedA ? ptr.Held.B : end;
                    var error = CircuitRules.CanPlace(Parts, PartType.Voltmeter, a, b, ptr.Held.Id);
                    if (error == PlaceError.None) { RequestMove(ptr.Held.Id, (byte)a, (byte)b); Feedback(ptr, Sound.Click, m_Config.haptics.place); }
                    else Warn(ptr, CircuitRules.Describe(error));
                }
                else
                {
                    var error = CircuitRules.CanPlace(Parts, PartType.Wire, ptr.StartNode, end);
                    if (error == PlaceError.None) { RequestPlace(PartType.Wire, (byte)ptr.StartNode, (byte)end, 0f); input.Buzz(ptr.Left, m_Config.haptics.place); }
                    else Warn(ptr, CircuitRules.Describe(error));
                }
            }
            Cancel(ptr);
        }

        // ------------------------------------------------------------------ Holding a part

        void BeginHoldVisual(Pointer ptr)
        {
            var loose = ptr.Held;
            ptr.HeldView = new PartView(m_Holder, loose, m_Config, false, true);
            ptr.HeldView.Root.transform.localScale = Vector3.one * 0.9f;
            ptr.SnapA = ptr.SnapB = -1;
        }

        /// <summary>Where the held part would land: a pair of neighbouring points.</summary>
        bool FindSpot(Pointer ptr, out int a, out int b)
        {
            a = b = -1;
            if (!ptr.On) return false;
            if (ptr.Held.Type == PartType.Wire) return false; // a wire is drawn, not moved
            return BoardLayout.NearestEdge(ptr.Pos, out a, out b, out float distance) && distance < 0.075f;
        }

        void UpdateHold(Pointer ptr, PointerInput p)
        {
            bool existing = ptr.Mode == Mode.HoldPart;
            if (existing && !TryGetPart(ptr.Held.Id, out _)) { Cancel(ptr); return; }
            if (!ptr.On || Vector2.Distance(ptr.Pos, ptr.PressPos) > 0.012f) ptr.Moved = true;

            // The part follows the hand, a little above the board.
            var board = m_Board.transform;
            Vector3 world = ptr.On ? board.TransformPoint(BoardLayout.Local(ptr.Pos, Mathf.Max(0.035f, ptr.Direct ? ptr.Height : 0f)))
                : p.IsHand ? p.HoldPoint : p.Ray.GetPoint(p.IsMouse ? 0.5f : 0.25f);
            var view = ptr.HeldView.Root.transform;
            view.position = Vector3.Lerp(view.position, world, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 30f));
            view.rotation = board.rotation;

            // Ghost preview on the spot where it would land. Sticky, so it does not flicker between two spots.
            bool spot = FindSpot(ptr, out int a, out int b);
            if (spot && ptr.SnapA >= 0 && !(a == ptr.SnapA && b == ptr.SnapB))
            {
                var keep = (BoardLayout.NodePos(ptr.SnapA) + BoardLayout.NodePos(ptr.SnapB)) * 0.5f;
                var next = (BoardLayout.NodePos(a) + BoardLayout.NodePos(b)) * 0.5f;
                if (Vector2.Distance(ptr.Pos, keep) < Vector2.Distance(ptr.Pos, next) + 0.008f) { a = ptr.SnapA; b = ptr.SnapB; }
            }
            var error = spot ? CircuitRules.CanPlace(Parts, ptr.Held.Type, a, b, existing ? ptr.Held.Id : -1) : PlaceError.BadNode;
            bool valid = spot && error == PlaceError.None;
            if (valid && (a != ptr.SnapA || b != ptr.SnapB))
            {
                var preview = ptr.Held;
                preview.A = (byte)a; preview.B = (byte)b; preview.Owner = -1;
                if (Tools.NeedsAdjacent(preview.Type)) Grid.Order(ref preview.A, ref preview.B);
                if (ptr.Ghost == null) ptr.Ghost = new PartView(PartsRoot, preview, m_Config, true, false, SeatColor);
                else ptr.Ghost.SetPart(preview);
                Feedback(ptr, Sound.Tick, m_Config.haptics.select);
            }
            ptr.SnapA = valid ? a : -1;
            ptr.SnapB = valid ? b : -1;
            if (ptr.Ghost != null && ptr.Ghost.Root.activeSelf != valid) ptr.Ghost.Root.SetActive(valid);
            ShowDropLine(ptr, valid ? view.position : (Vector3?)null, valid ? ptr.Ghost.WorldCentre : default);

            // Carrying a part from the board (wires too): say what letting go does. Off the board it is removed.
            bool offBoard = existing && !ptr.On;
            string tag = offBoard ? "Let go to remove it"
                : existing && ptr.Held.Type == PartType.Wire && ptr.Moved ? "Take it off the board to remove it" : null;
            ShowHoldTag(ptr, tag, offBoard, view.position);

            if (p.Grab) return;

            // Let go.
            var held = ptr.Held;
            bool quickClick = p.IsMouse && !ptr.Moved && Time.unscaledTime - ptr.PressTime < 0.4f;
            if (m_Guide != null && m_Guide.InSlot(view.position)) m_Guide.Open(held.Type, "drop");
            else if (!existing)
            {
                if (valid && EditOpen(ptr)) { RequestPlace(held.Type, (byte)a, (byte)b, held.Value); input.Buzz(ptr.Left, m_Config.haptics.place); }
                else if (spot && error != PlaceError.None) Warn(ptr, CircuitRules.Describe(error));
            }
            else if (quickClick) TryAdjust(ptr, held);
            else if (!ptr.On)
            {
                // Dropped off the board: remove.
                if (EditOpen(ptr)) { RequestRemove(held.Id); input.Buzz(ptr.Left, m_Config.haptics.remove); }
            }
            else if (valid && !held.SameSpot(a, b) && EditOpen(ptr))
            {
                if (Has(held.Type)) { RequestMove(held.Id, (byte)a, (byte)b); input.Buzz(ptr.Left, m_Config.haptics.place); }
                else Ask(ptr, held.Type, held.Position);
            }
            Cancel(ptr);
        }

        /// <summary>Back to idle, cleaning up whatever this hand was showing.</summary>
        void Cancel(Pointer ptr)
        {
            if (ptr.Mode == Mode.HoldPart) PartViews.SetVisible(ptr.Held.Id, true);
            if (ptr.Mode == Mode.MoveBoard) placement.EndDrag();
            if (ptr.HeldView != null) { Destroy(ptr.HeldView.Root); ptr.HeldView = null; }
            if (ptr.Ghost != null) { Destroy(ptr.Ghost.Root); ptr.Ghost = null; }
            ShowDropLine(ptr, null, default);
            ShowHoldTag(ptr, null, false, default);
            if (ptr.DrawLine != null) ptr.DrawLine.gameObject.SetActive(false);
            if (ptr.Mode == Mode.DrawWire || ptr.Mode == Mode.TouchWire || ptr.Mode == Mode.DragProbe) TintPreview(ptr, false);
            ShowStartRing(ptr, -1);
            ptr.Mode = Mode.Idle;
            ptr.SnapNode = ptr.SnapA = ptr.SnapB = -1;
        }

        // ------------------------------------------------------------------ Local visuals: ray, target ring, fingertip dot

        /// <summary>A thin line from the carried part down to its ghost: this is where it lands if you let go now.</summary>
        void ShowDropLine(Pointer ptr, Vector3? from, Vector3 to)
        {
            if (from == null)
            {
                if (ptr.DropLine != null && ptr.DropLine.enabled) ptr.DropLine.enabled = false;
                return;
            }
            if (ptr.DropLine == null)
            {
                ptr.DropLine = Shapes.Line(m_Holder, "Drop Line", 0.0018f, Color.white);
                ptr.DropLine.useWorldSpace = true;
                ptr.DropLine.alignment = LineAlignment.View;
                ptr.DropLine.positionCount = 2;
            }
            ptr.DropLine.enabled = true;
            var color = SeatColor;
            color.a = 0.7f;
            Shapes.Tint(ptr.DropLine, color);
            ptr.DropLine.SetPosition(0, from.Value);
            ptr.DropLine.SetPosition(1, to + m_Board.transform.up * 0.004f);
        }

        void ShowHoldTag(Pointer ptr, string text, bool warn, Vector3 at)
        {
            if (string.IsNullOrEmpty(text))
            {
                if (ptr.HoldTag != null && ptr.HoldTag.gameObject.activeSelf) ptr.HoldTag.gameObject.SetActive(false);
                return;
            }
            if (ptr.HoldTag == null)
            {
                ptr.HoldTag = Shapes.Text(m_Holder, "Hold Tag", Vector3.zero, Quaternion.identity, Shapes.FontBody, "", Palette.TextLight,
                    TextAlignmentOptions.Center, 0.2f, true);
                ptr.HoldTag.sortingOrder = 6;
                ptr.HoldTag.outlineWidth = 0.25f;
                ptr.HoldTag.outlineColor = new Color32(20, 20, 24, 255);
            }
            if (!ptr.HoldTag.gameObject.activeSelf) ptr.HoldTag.gameObject.SetActive(true);
            ptr.HoldTag.text = text;
            ptr.HoldTag.color = warn ? Palette.Warn : Palette.TextLight;
            var tagPos = at + m_Board.transform.up * 0.045f;
            ptr.HoldTag.transform.position = tagPos;
            var cam = Camera.main;
            if (cam != null) ptr.HoldTag.transform.rotation = Quaternion.LookRotation(tagPos - cam.transform.position, cam.transform.up);
        }

        void ShowRay(Pointer ptr, PointerInput p, bool show)
        {
            if (!show)
            {
                if (ptr.RayLine != null && ptr.RayLine.enabled) ptr.RayLine.enabled = false;
                return;
            }
            if (ptr.RayLine == null)
            {
                ptr.RayLine = Shapes.Line(m_Holder, "Pointer Ray", 0.002f, Color.white);
                ptr.RayLine.useWorldSpace = true;
                ptr.RayLine.alignment = LineAlignment.View;
                ptr.RayLine.positionCount = 2;
            }
            ptr.RayLine.enabled = true;
            var color = SeatColor;
            if (!ptr.On) color.a = 0.45f;
            Shapes.Tint(ptr.RayLine, color);

            // Hands get a short ray near the board. Controllers always show one, so players see where they point.
            Vector3 from, to;
            if (p.IsHand)
            {
                to = ptr.World;
                from = Vector3.Lerp(ptr.World, p.Ray.origin, Mathf.Min(1f, 0.12f / Mathf.Max(0.01f, ptr.RayDistance)));
            }
            else
            {
                from = p.Ray.origin;
                to = ptr.On && !ptr.Direct ? ptr.World : p.Ray.GetPoint(0.35f);
            }
            ptr.RayLine.SetPosition(0, from);
            ptr.RayLine.SetPosition(1, to);
        }

        /// <summary>A ring around the snap point a touch, pinch or release would pick.</summary>
        static LineRenderer MakeRing(Transform board, string name, float radius, Color color)
        {
            var ring = Shapes.Line(board, name, 0.0025f, color, true);
            ring.transform.localRotation = Shapes.OnSurface;
            const int points = 24;
            ring.positionCount = points;
            for (int i = 0; i < points; i++)
            {
                float angle = i / (float)points * Mathf.PI * 2f;
                ring.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * radius);
            }
            ring.gameObject.SetActive(false);
            return ring;
        }

        /// <summary>A ring in the player's colour on the dot a wire starts from, while drawing.</summary>
        void ShowStartRing(Pointer ptr, int node)
        {
            if (ptr.StartRing == null)
            {
                if (node < 0) return;
                ptr.StartRing = MakeRing(m_Board.transform, "Start Ring", 0.013f, SeatColor);
            }
            bool show = node >= 0;
            if (ptr.StartRing.gameObject.activeSelf != show) ptr.StartRing.gameObject.SetActive(show);
            if (!show) return;
            Shapes.Tint(ptr.StartRing, SeatColor);
            ptr.StartRing.transform.localPosition = BoardLayout.Local(BoardLayout.NodePos(node), Grid.IsTerminal(node) ? 0.0075f : 0.0015f);
        }

        void ShowRing(Pointer ptr, int node)
        {
            if (ptr.Ring == null)
            {
                ptr.Ring = Shapes.Line(m_Board.transform, "Target Ring", 0.0025f, Color.white, true);
                ptr.Ring.transform.localRotation = Shapes.OnSurface;
                const int points = 24;
                ptr.Ring.positionCount = points;
                for (int i = 0; i < points; i++)
                {
                    float angle = i / (float)points * Mathf.PI * 2f;
                    ptr.Ring.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * 0.015f);
                }
                ptr.Ring.gameObject.SetActive(false);
            }
            bool show = node >= 0;
            if (ptr.Ring.gameObject.activeSelf != show) ptr.Ring.gameObject.SetActive(show);
            if (!show) return;
            var target = BoardLayout.Local(BoardLayout.NodePos(node), Grid.IsTerminal(node) ? 0.0075f : 0.0015f);
            if (ptr.Ring.transform.localPosition != target)
            {
                ptr.Ring.transform.localPosition = target;
                Anim.Pop(ptr.Ring.transform, 0.12f, 0.7f);
            }
            Shapes.Tint(ptr.Ring, SeatColor);
        }

        /// <summary>A small dot on the index fingertip, in the player's colour. It grows when the finger touches the board.</summary>
        void ShowFingerDot(Pointer ptr, PointerInput p, bool show)
        {
            if (ptr.FingerDot == null)
            {
                ptr.FingerDot = Shapes.Primitive(PrimitiveType.Sphere, m_Holder, "Fingertip Dot", Vector3.zero, Vector3.one * 0.008f,
                    Palette.White, VisualKit.Instance.unlit).transform;
                ptr.FingerDot.gameObject.SetActive(false);
            }
            if (ptr.FingerDot.gameObject.activeSelf != show) ptr.FingerDot.gameObject.SetActive(show);
            if (!show) return;

            float height = m_Board.transform.InverseTransformPoint(p.Tip).y;
            bool touching = ptr.Mode == Mode.TouchWire || (height < TouchDown && height > -0.06f && ptr.On);
            ptr.FingerDot.position = p.Tip;
            float size = touching ? 0.012f : 0.008f;
            ptr.FingerDot.localScale = Vector3.Lerp(ptr.FingerDot.localScale, Vector3.one * size, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 25f));
            Shapes.Tint(ptr.FingerDot.gameObject, touching ? Palette.GlowBright : SeatColor);
        }

        // ------------------------------------------------------------------ Tap cues

        /// <summary>The tappable part (resistor, cell, switch) a fingertip hovers over, or a ray points at. -1 if none.</summary>
        int FindTapHover(Pointer ptr, PointerInput p)
        {
            if (!placement.Pinned || Seat < 0 || Watching) return -1;
            Vector2 pos;
            if (p.IsHand)
            {
                var local = m_Board.transform.InverseTransformPoint(p.Tip);
                if (local.y > 0.06f || local.y < -0.01f || ptr.PinchAim) return -1;
                pos = BoardLayout.Flat(local);
            }
            else if (ptr.On) pos = ptr.Pos;
            else return -1;
            if (!BoardLayout.Inside(pos, 0.005f)) return -1;
            int icon = FlipIconAt(pos, p.IsHand ? 0.006f : 0.003f);
            if (icon >= 0) return icon;

            foreach (var part in Parts)
            {
                if (!Tools.Tappable(part.Type)) continue;
                Vector2 a = BoardLayout.NodePos(part.A), b = BoardLayout.NodePos(part.B);
                if (BoardLayout.DistanceToSegment(pos, Vector2.Lerp(a, b, 0.2f), Vector2.Lerp(a, b, 0.8f)) < (p.IsHand ? 0.016f : 0.011f)) return part.Id;
            }
            return -1;
        }

        /// <summary>What one tap would do, or who to ask.</summary>
        string TapText(Part part)
        {
            if (!Has(part.Type)) return m_Board.AskText(part.Type);
            var next = part;
            m_Config.Adjust(ref next);
            switch (part.Type)
            {
                case PartType.Resistor: return "Poke for " + GameConfig.Ohms(next.Value);
                case PartType.Battery: return "Poke the flip icon to turn it round";
                case PartType.Switch: return next.Flag ? "Poke to close it" : "Poke to open it";
                case PartType.Diode: return "Poke the flip icon to turn it round";
                default: return null;
            }
        }

        string TipText(PartType type)
        {
            switch (type)
            {
                case PartType.Resistor:
                    var values = new List<string>();
                    foreach (float ohms in m_Config.resistorValues) values.Add(GameConfig.Ohms(ohms));
                    return "Poke it to change it: " + string.Join(", ", values);
                case PartType.Battery: return "Poke the flip icon to turn it round: + and - swap";
                case PartType.Switch: return "Poke it to open or close it";
                case PartType.Diode: return "Poke the flip icon to turn it round: it lets current through one way only";
                default: return "";
            }
        }

        void OnBoardChanged() => m_TipCheck = true;

        void UpdateTapCues()
        {
            // Hover label: right hand first.
            string text = null;
            Vector2 at = default;
            bool open = m_Board.IsSpawned && !HowToDemo.Showing;
            int id = !open ? -1 : m_R.TapHover >= 0 ? m_R.TapHover : m_L.TapHover;
            if (id >= 0 && TryGetPart((ushort)id, out var hovered))
            {
                text = TapText(hovered);
                at = (BoardLayout.NodePos(hovered.A) + BoardLayout.NodePos(hovered.B)) * 0.5f;
            }
            m_Hud.SetHoverTip(text, at);
            PartView.HideTapBadges(Watching);

            // First-placement tip: the first time this player places a part that can be tapped, show how, once per type.
            if (!m_TipCheck || !open || Seat < 0 || m_Flow.State.Value.Phase == Phase.Tutorial || Practising) return;
            m_TipCheck = false;
            foreach (var part in Parts)
            {
                if (part.Owner != Seat || !Tools.Tappable(part.Type) || m_Tipped.Contains(part.Type)) continue;
                m_Tipped.Add(part.Type);
                if (m_DemoHand != null) m_DemoHand.PlayTap(part);
                m_Hud.Toast((BoardLayout.NodePos(part.A) + BoardLayout.NodePos(part.B)) * 0.5f, TipText(part.Type), 6f);
                InteractionLog.Record("tap_tip", m_Config.ToolName(part.Type), part.Position);
                break; // one at a time
            }
        }

        // ------------------------------------------------------------------ Ping

        float m_NextPing;

        /// <summary>A short pulse on everyone's board at this spot: "look here".</summary>
        void Ping(Pointer ptr, Vector2 pos)
        {
            if (Seat < 0 || !m_Board.IsSpawned || Practising || Time.unscaledTime < m_NextPing) return;
            m_NextPing = Time.unscaledTime + 0.4f;
            m_Board.PingRpc(pos);
            input.Buzz(ptr.Left, m_Config.haptics.press);
        }

        /// <summary>Where the hand ray pointed about <see cref="LookBack"/> before now (before the fingers began to close),
        /// or the latest spot if the ray was only there briefly. None if the ray left the board more than half a second ago.</summary>
        static bool RecentFarAim(Pointer ptr, out Vector2 pos)
        {
            pos = default;
            float now = Time.unscaledTime;
            int n = ptr.FarAimPos.Length;
            bool found = false;
            for (int k = 0; k < n; k++)
            {
                int i = (ptr.FarAimHead - k + n) % n;
                float age = now - ptr.FarAimTime[i];
                if (ptr.FarAimTime[i] <= 0f || age > 0.5f) break;
                pos = ptr.FarAimPos[i];
                found = true;
                if (age >= LookBack) break; // old enough: from before the pinch started
            }
            return found;
        }

        // ------------------------------------------------------------------ Pointer dot for the teammates

        void SendPointer()
        {
            int seat = Seat;
            if (seat < 0 || !placement.Pinned || !m_Board.IsSpawned) return;
            var ptr = m_R.On ? m_R : m_L.On ? m_L : null;
            if (ptr == null) return;

            PickTarget(ptr.Pos, out int node, out float nodeDistance, out var part, out bool hasPart, out float partDistance, ptr.PinchAim);
            int partId = PartWins(nodeDistance, hasPart, partDistance) ? part.Id : -1;
            // A hand about to pinch: outline exactly the part the pinch would grab.
            if (ptr.PinchAim) { partId = hasPart && partDistance < HandGrabReach ? part.Id : -1; node = -1; }
            else if (partId < 0 && nodeDistance > m_Config.snapRadius)
            {
                node = -1;
                if (hasPart && partDistance < 0.03f) partId = part.Id;
            }

            m_Pointers.ShowLocal(seat, ptr.Pos, partId, node);
            if (Practising) return; // the private board is not the teammates' board

            // Only the spot in board coordinates and what is under it. No hand or head data.
            if (Time.unscaledTime < m_NextPointerSend) return;
            m_NextPointerSend = Time.unscaledTime + 0.1f;
            m_Board.PointRpc(ptr.Pos, (short)partId, (sbyte)node);
        }
    }
}
