using System;
using System.Collections.Generic;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// The Flow view: small dots run through every wire and part that carries current, in the direction of the current.
    /// It is personal: each player switches it on for their own headset with the Flow button (the laptop has its own switch).
    ///
    /// Colours (on the dots only, wires keep their own colour):
    ///   way in  (from IN+ up to the output): from the voltage at that spot compared with the target:
    ///            black at 0 V, a faint green while still too low, full green at the target, red above it;
    ///   way back (from the output back to IN-): blue;
    ///   no current: no dots.
    /// A dot blends from the colour at one end of its wire to the colour at the other end.
    /// </summary>
    [RequireComponent(typeof(BoardState))]
    public class FlowView : MonoBehaviour
    {
        public static readonly Color Black = new Color(0.04f, 0.04f, 0.05f);
        public static readonly Color Green = new Color(0.20f, 0.85f, 0.35f);
        public static readonly Color Blue = new Color(0.22f, 0.52f, 1.00f);
        public static readonly Color Red = new Color(1.00f, 0.18f, 0.12f);

        const float Spacing = 0.022f;   // metres between dots
        const float Speed = 0.06f;      // metres per second
        const float DotSize = 0.009f;
        const float WireHeight = 0.0115f, PartHeight = 0.028f;

        /// <summary>On or off for this device only.</summary>
        public static bool On { get; private set; }
        public static event Action Toggled;

        public static void Toggle() => Set(!On);

        static void Set(bool on)
        {
            if (On == on) return;
            On = on;
            Toggled?.Invoke();
        }

        static bool s_Defaulted;

        struct Segment
        {
            public Vector3 From, To;
            public Color FromColour, ToColour;
            public float Length;
        }

        BoardState m_Board;
        GameFlow m_Flow;
        Transform m_Root;
        readonly List<Segment> m_Segments = new List<Segment>();
        readonly List<Renderer> m_Dots = new List<Renderer>();
        readonly List<int> m_Path = new List<int>();
        bool m_Dirty = true;
        float m_Travel;
        int m_Shown;
        int m_PracticeVersion = -1;

        void Awake()
        {
            m_Board = GetComponent<BoardState>();
            m_Flow = GetComponent<GameFlow>();
        }

        void Start()
        {
            m_Root = new GameObject("Flow Dots").transform;
            m_Root.SetParent(transform, false);
            m_Board.Changed += MarkDirty;
            m_Flow.StateChanged += OnStateChanged;
            Toggled += MarkDirty;
            if (!s_Defaulted) { s_Defaulted = true; Set(m_Board.Config.flowOnAtStart); }
        }

        void OnDestroy()
        {
            if (m_Board != null) m_Board.Changed -= MarkDirty;
            if (m_Flow != null) m_Flow.StateChanged -= OnStateChanged;
            Toggled -= MarkDirty;
        }

        void MarkDirty() => m_Dirty = true;
        void OnStateChanged(RoundState before, RoundState now)
        {
            m_Dirty = true;
            // A new session starts with the dots on, also if someone turned them off last time.
            if (before.Phase == Phase.Lobby && now.Phase != Phase.Lobby && m_Board.Config.flowOnAtStart) Set(true);
        }

        void LateUpdate()
        {
            if (m_Root == null) return;
            // The practice board (after the demo) has its own circuit: follow it while it runs.
            var practice = PracticeBoard.Instance;
            int version = practice != null && practice.Active ? practice.Version : -1;
            if (version != m_PracticeVersion) { m_PracticeVersion = version; m_Dirty = true; }
            if (!On || !m_Board.IsSpawned || HowToDemo.Showing) // a personal replay hides the real circuit, its dots too
            {
                Show(0);
                return;
            }
            if (m_Dirty)
            {
                m_Dirty = false;
                Rebuild();
            }

            m_Travel += Time.deltaTime * Speed;
            int used = 0;
            foreach (var seg in m_Segments)
            {
                int count = Mathf.Max(1, Mathf.RoundToInt(seg.Length / Spacing));
                for (int i = 0; i < count; i++)
                {
                    float t = Mathf.Repeat(m_Travel / seg.Length + i / (float)count, 1f);
                    var dot = Dot(used++);
                    dot.transform.localPosition = Vector3.Lerp(seg.From, seg.To, t);
                    // Fade in and out at the ends, so dots do not pop where segments meet.
                    float edge = Mathf.Clamp01(Mathf.Min(t, 1f - t) * seg.Length / 0.006f);
                    dot.transform.localScale = Vector3.one * (DotSize * Mathf.Lerp(0.4f, 1f, edge));
                    Shapes.Tint(dot, Color.Lerp(seg.FromColour, seg.ToColour, t));
                }
            }
            Show(used);
        }

        Renderer Dot(int index)
        {
            while (m_Dots.Count <= index)
            {
                var go = Shapes.Primitive(PrimitiveType.Sphere, m_Root, "Flow Dot", Vector3.zero, Vector3.one * DotSize, Black, VisualKit.Instance.unlit);
                m_Dots.Add(go.GetComponent<Renderer>());
            }
            return m_Dots[index];
        }

        void Show(int count)
        {
            for (int i = 0; i < m_Dots.Count; i++)
            {
                bool active = i < count;
                if (i >= m_Shown && !active) break;
                if (m_Dots[i].gameObject.activeSelf != active) m_Dots[i].gameObject.SetActive(active);
            }
            m_Shown = count;
        }

        // ------------------------------------------------------------------ Where the current goes, and in which colour

        void Rebuild()
        {
            m_Segments.Clear();
            var practice = PracticeBoard.Instance;
            bool practising = practice != null && practice.Active;
            var parts = practising ? practice.PartList : m_Board.PartList;
            var solution = practising ? practice.Solution : m_Board.Solution;
            var state = m_Flow.State.Value;
            if (practising) state.Input = practice.Input;
            if (!solution.LoopClosed && !solution.Short) return;

            // Outside a puzzle (tutorial) there is no target: compare with the input instead.
            float target = state.HasTarget ? state.Target : Mathf.Max(0.1f, state.Input);
            float tolerance = state.HasTarget ? state.Tolerance : 0.2f;
            var wayIn = WayIn(parts);

            foreach (var part in parts)
            {
                if (!Tools.IsElectrical(part.Type) || part.A == part.B) continue;
                if (part.Type == PartType.Switch && !part.Flag) continue;
                float height = part.Type == PartType.Wire ? WireHeight : PartHeight;

                if (part.Type == PartType.Wire)
                {
                    // A wire with taps can carry a different current in each stretch.
                    Grid.Path(part.A, part.B, m_Path);
                    for (int k = 0; k + 1 < m_Path.Count; k++)
                    {
                        double amps = (solution.V[m_Path[k]] - solution.V[m_Path[k + 1]]) / Solver.WireOhms;
                        Add(m_Path[k], m_Path[k + 1], amps, height, solution, wayIn, target, tolerance);
                    }
                }
                else Add(part.A, part.B, solution.CurrentOf(part.Id), height, solution, wayIn, target, tolerance);
            }

            // The battery and the lamp are part of the loop too: dots run up through the battery (- to +) and through
            // the lamp, so the demo shows one closed ring from + round to - (usability test 4 Dec, #12).
            if (m_Segments.Count == 0) return;
            float input = state.Input;
            if (Mathf.Abs(input) > 0.01f)
            {
                float x = BoardBuilder.BatteryX;
                var minus = BoardLayout.NodePos(Grid.InMinus);
                var plus = BoardLayout.NodePos(Grid.InPlus);
                Color low = Blue, high = NodeColour(Grid.InPlus, solution, wayIn, target, tolerance);
                var path = new List<Vector3>
                {
                    BoardLayout.Local(minus, LeadHeight), BoardLayout.Local(new Vector2(x, BoardBuilder.ColumnBottom - 0.004f), LeadHeight),
                    BoardLayout.Local(new Vector2(x, BoardBuilder.ColumnBottom + 0.004f), BatteryTop),
                    BoardLayout.Local(new Vector2(x, BoardBuilder.ColumnTop - 0.004f), BatteryTop),
                    BoardLayout.Local(new Vector2(x, BoardBuilder.ColumnTop + 0.008f), LeadHeight), BoardLayout.Local(plus, LeadHeight),
                };
                if (input < 0f) { path.Reverse(); (low, high) = (high, low); }
                AddPath(path, low, high);
            }

            double outVolts = solution.V[Grid.OutPlus] - solution.V[Grid.OutMinus];
            if (!solution.Short && Math.Abs(outVolts / Math.Max(1.0, m_Board.Config.loadOhms)) > Solver.FlowAmps)
            {
                float x = BoardBuilder.LampX, side = x + 0.027f, y = BoardBuilder.LampY, top = BoardBuilder.ColumnTop, bottom = BoardBuilder.ColumnBottom;
                const float h = BoardBuilder.LampPlateHeight + 0.004f;
                var path = new List<Vector3>
                {
                    BoardLayout.Local(BoardLayout.NodePos(Grid.OutPlus), LeadHeight), BoardLayout.Local(new Vector2(x, top), h),
                    BoardLayout.Local(new Vector2(x, y + 0.011f), h), BoardLayout.Local(new Vector2(x + 0.011f, y), h),
                    BoardLayout.Local(new Vector2(side, y), h), BoardLayout.Local(new Vector2(side, bottom + 0.004f), h),
                    BoardLayout.Local(new Vector2(x, bottom + 0.004f), h), BoardLayout.Local(BoardLayout.NodePos(Grid.OutMinus), LeadHeight),
                };
                Color from = NodeColour(Grid.OutPlus, solution, wayIn, target, tolerance), to = Blue;
                if (outVolts < 0) { path.Reverse(); (from, to) = (to, from); }
                AddPath(path, from, to);
            }
        }

        const float LeadHeight = 0.008f, BatteryTop = BoardBuilder.BatteryHeight + 0.005f;

        /// <summary>Dots along a fixed path (battery, lamp), blending from one colour to the other over its whole length.</summary>
        void AddPath(List<Vector3> points, Color from, Color to)
        {
            float total = 0f;
            for (int i = 0; i + 1 < points.Count; i++) total += Vector3.Distance(points[i], points[i + 1]);
            if (total < 1e-4f) return;
            float done = 0f;
            for (int i = 0; i + 1 < points.Count; i++)
            {
                float length = Vector3.Distance(points[i], points[i + 1]);
                if (length < 0.002f) { done += length; continue; }
                m_Segments.Add(new Segment
                {
                    From = points[i], To = points[i + 1], Length = length,
                    FromColour = Color.Lerp(from, to, done / total),
                    ToColour = Color.Lerp(from, to, (done + length) / total),
                });
                done += length;
            }
        }

        void Add(int a, int b, double amps, float height, Solution solution, bool[] wayIn, float target, float tolerance)
        {
            if (Math.Abs(amps) <= Solver.FlowAmps) return;
            int from = amps > 0 ? a : b, to = amps > 0 ? b : a; // current runs from A to B when positive
            var p0 = BoardLayout.Local(BoardLayout.NodePos(from), height);
            var p1 = BoardLayout.Local(BoardLayout.NodePos(to), height);
            float length = Vector3.Distance(p0, p1);
            if (length < 0.002f) return;
            m_Segments.Add(new Segment
            {
                From = p0, To = p1, Length = length,
                FromColour = NodeColour(from, solution, wayIn, target, tolerance),
                ToColour = NodeColour(to, solution, wayIn, target, tolerance),
            });
        }

        /// <summary>The colour at one snap point. Public for the tests.</summary>
        public static Color NodeColour(int node, Solution solution, bool[] wayIn, float target, float tolerance)
        {
            if (!wayIn[node]) return Blue;
            float volts = (float)solution.V[node];
            if (volts > target + tolerance) return Red;
            if (volts >= target - tolerance) return Green;
            return Color.Lerp(Black, Green, Mathf.Clamp01(volts / target));
        }

        /// <summary>
        /// Which snap points are on the way in: reachable from IN+ through the parts without passing the output (OUT+).
        /// Everything after the output, on the way back to IN-, is the way out.
        /// </summary>
        public static bool[] WayIn(IReadOnlyList<Part> parts)
        {
            const int N = Grid.NodeCount;
            var path = new List<int>();
            var edges = new List<int>[N];
            for (int i = 0; i < N; i++) edges[i] = new List<int>();

            // Points joined by wires or closed switches are one and the same point electrically.
            var group = new int[N];
            for (int i = 0; i < N; i++) group[i] = i;
            int Find(int x) { while (group[x] != x) x = group[x] = group[group[x]]; return x; }

            foreach (var part in parts)
            {
                if (!Tools.IsElectrical(part.Type) || part.A == part.B) continue;
                if (part.Type == PartType.Switch && !part.Flag) continue;
                if (part.Type == PartType.Wire) Grid.Path(part.A, part.B, path);
                else { path.Clear(); path.Add(part.A); path.Add(part.B); }
                bool zeroOhm = part.Type == PartType.Wire || part.Type == PartType.Switch;
                for (int k = 0; k + 1 < path.Count; k++)
                {
                    edges[path[k]].Add(path[k + 1]);
                    edges[path[k + 1]].Add(path[k]);
                    if (zeroOhm) group[Find(path[k])] = Find(path[k + 1]);
                }
            }

            var wayIn = new bool[N];
            int output = Find(Grid.OutPlus);
            var queue = new Queue<int>();
            wayIn[Grid.InPlus] = true;
            queue.Enqueue(Grid.InPlus);
            while (queue.Count > 0)
            {
                int n = queue.Dequeue();
                if (Find(n) == output) continue; // reached the output: the way in stops here
                foreach (int next in edges[n])
                {
                    if (wayIn[next]) continue;
                    wayIn[next] = true;
                    queue.Enqueue(next);
                }
            }
            // If the way in reaches the output, the whole output point (everything wired to OUT+) belongs to it.
            bool reached = false;
            for (int i = 0; i < N; i++) reached |= wayIn[i] && Find(i) == output;
            if (reached) for (int i = 0; i < N; i++) if (Find(i) == output) wayIn[i] = true;
            return wayIn;
        }
    }
}
