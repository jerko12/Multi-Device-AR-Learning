using System;
using CircuitAR.Networking;
using TMPro;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>Builds the board itself: slab, rim, contact shadow, recessed snap points and the four terminals.</summary>
    public static class BoardBuilder
    {
        /// <param name="mini">The small copy on the tool guide: no shadow under it and no text.</param>
        public static void Build(Transform root, bool mini)
        {
            const float w = BoardLayout.Width, d = BoardLayout.Depth, t = BoardLayout.Thickness;
            if (!mini) Shapes.Shadow(root, new Vector3(0f, -t - 0.004f, 0f), w * 1.22f, d * 1.3f, 0.38f);
            Shapes.Slab(root, "Rim", new Vector3(0f, -t - 0.003f, 0f), w + 0.012f, d + 0.012f, t - 0.003f, 0.036f, Palette.Rim);
            Shapes.Slab(root, "Board", new Vector3(0f, -t, 0f), w, d, t, 0.03f, Palette.Board);

            for (int n = 0; n < Grid.GridNodes; n++)
                Shapes.Disc(root, "Snap Point", BoardLayout.Local(BoardLayout.NodePos(n), 0.0001f), 0.011f, 0.0005f, Palette.Recess);

            Terminal(root, Grid.InPlus, "+", true, mini);
            Terminal(root, Grid.InMinus, "-", false, mini);
            Terminal(root, Grid.OutPlus, "+", true, mini);
            Terminal(root, Grid.OutMinus, "-", false, mini);
            Battery(root);
            LampHolder(root, mini);
            if (!mini) GridLabels(root);
        }

        // Letters along the front edge and numbers on both sides, like a chessboard, so players can say "put it on C3"
        // (usability test 4 Dec: pointing was imprecise and boards stood at different angles). Same names as the logs.
        public const float LetterY = -0.113f, NumberX = 0.216f, NumberLift = 0.019f;
        public static readonly Color LabelColor = new Color(0.47f, 0.45f, 0.42f);

        static void GridLabels(Transform root)
        {
            for (int col = 0; col < Grid.Cols; col++)
            {
                float x = BoardLayout.NodePos(col).x;
                Shapes.Text(root, "Grid Letter", BoardLayout.Local(new Vector2(x, LetterY), 0.0008f), Shapes.Flat, Shapes.FontLabel,
                    ((char)('A' + col)).ToString(), LabelColor, TextAlignmentOptions.Center, 0.03f, true);
            }
            for (int row = 0; row < Grid.Rows; row++)
            {
                // A little above the row's line: wires from the battery and lamp run along rows 1 and 4 and would cover it.
                float y = BoardLayout.NodePos(row * Grid.Cols).y + NumberLift;
                foreach (float side in new[] { -1f, 1f })
                    Shapes.Text(root, "Grid Number", BoardLayout.Local(new Vector2(side * NumberX, y), 0.0008f), Shapes.Flat, Shapes.FontLabel,
                        (row + 1).ToString(), LabelColor, TextAlignmentOptions.Center, 0.03f, true);
            }
        }

        // The input is a battery and the output a lamp, so the board shows where the power starts, where it is used,
        // and that the loop has to go back to the battery. Both sit between their two terminals, joined by leads.
        public const float ColumnTop = 0.112f, ColumnBottom = -0.055f;
        public static readonly float BatteryX = -0.2625f, LampX = 0.2625f;
        public const float LampY = 0.085f;
        public const float BatteryHeight = 0.022f, LampPlateHeight = 0.006f;
        // The input battery is a cell like the battery tool: a cylinder lying along the column, sunk into the board
        // (an oval section, so it does not reach below the board's underside). Its top is at BatteryHeight.
        const float BatteryWidth = 0.05f, BatteryDepth = 0.04f, BatteryAxis = BatteryHeight - BatteryDepth * 0.5f;

        static void Lead(Transform root, float x, float from, float to)
        {
            float length = Mathf.Abs(to - from);
            Shapes.Slab(root, "Lead", BoardLayout.Local(new Vector2(x, (from + to) * 0.5f), 0.0002f), 0.005f, length, 0.003f, 0.002f, Palette.Graphite);
        }

        static void Battery(Transform root)
        {
            float x = BatteryX, top = ColumnTop, bottom = ColumnBottom, centre = (top + bottom) * 0.5f, length = top - bottom;
            Lead(root, x, BoardLayout.NodePos(Grid.InPlus).y, top + 0.006f);
            Lead(root, x, bottom, BoardLayout.NodePos(Grid.InMinus).y);
            Shapes.Shadow(root, BoardLayout.Local(new Vector2(x, centre), 0.0005f), 0.075f, length + 0.03f, 0.3f);
            const float capLength = 0.022f;
            Cylinder(root, "Battery", x, bottom, top - capLength, BatteryWidth, BatteryDepth, Palette.Teal);
            Cylinder(root, "Battery Plus End", x, top - capLength, top, BatteryWidth + 0.0006f, BatteryDepth + 0.0006f, Palette.White);
            Cylinder(root, "Battery Nub", x, top, top + 0.007f, 0.018f, 0.018f, Palette.White);
            // Shape and text, not colour alone: + on the white end, - at the other.
            Shapes.Text(root, "Battery Plus", BoardLayout.Local(new Vector2(x, top - 0.011f), BatteryHeight + 0.0012f), Shapes.Flat, 0.16f, "+",
                Palette.TextDark, TextAlignmentOptions.Center, 0.03f, true);
            Shapes.Text(root, "Battery Minus", BoardLayout.Local(new Vector2(x, bottom + 0.013f), BatteryHeight + 0.0012f), Shapes.Flat, 0.16f, "-",
                Palette.TextLight, TextAlignmentOptions.Center, 0.03f, true);
        }

        /// <summary>A cylinder lying along the board's y axis from y0 to y1, around the battery's axis height.</summary>
        static void Cylinder(Transform root, string name, float x, float y0, float y1, float width, float depth, Color color)
        {
            var go = Shapes.Primitive(PrimitiveType.Cylinder, root, name, BoardLayout.Local(new Vector2(x, (y0 + y1) * 0.5f), BatteryAxis),
                new Vector3(width, (y1 - y0) * 0.5f, depth), color);
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        }

        static void LampHolder(Transform root, bool mini)
        {
            float x = LampX, top = ColumnTop, bottom = ColumnBottom, centre = (top + bottom) * 0.5f, length = top - bottom;
            Lead(root, x, BoardLayout.NodePos(Grid.OutPlus).y, top);
            Lead(root, x, bottom, BoardLayout.NodePos(Grid.OutMinus).y);
            Shapes.Shadow(root, BoardLayout.Local(new Vector2(x, centre), 0.0005f), 0.085f, length + 0.03f, 0.25f);
            Shapes.Slab(root, "Lamp Plate", BoardLayout.Local(new Vector2(x, centre)), 0.068f, length, LampPlateHeight, 0.012f, Palette.Display);
            var socket = Shapes.Primitive(PrimitiveType.Cylinder, root, "Lamp Socket", BoardLayout.Local(new Vector2(x, LampY), LampPlateHeight + 0.005f),
                new Vector3(0.022f, 0.005f, 0.022f), Palette.Graphite);

            // The path through the lamp, drawn on the plate: in at the top, through the bulb, down the side and out.
            var path = Shapes.Line(root, "Lamp Path", 0.0018f, Palette.TextDim);
            path.transform.localRotation = Shapes.OnSurface;
            path.transform.localPosition = new Vector3(0f, LampPlateHeight + 0.0004f, 0f);
            float side = x + 0.027f;
            path.positionCount = 6;
            path.SetPosition(0, new Vector3(x, -top, 0f));
            path.SetPosition(1, new Vector3(x, -(LampY + 0.011f), 0f));
            path.SetPosition(2, new Vector3(x + 0.011f, -LampY, 0f));
            path.SetPosition(3, new Vector3(side, -LampY, 0f));
            path.SetPosition(4, new Vector3(side, -(bottom + 0.004f), 0f));
            path.SetPosition(5, new Vector3(x, -(bottom + 0.004f), 0f));

            // The live bulb (glow, warning) is the HUD's; the small guide board gets a plain one.
            if (mini) Shapes.Primitive(PrimitiveType.Sphere, root, "Lamp Glass", BoardLayout.Local(new Vector2(x, LampY), LampPlateHeight + 0.024f),
                Vector3.one * 0.028f, Palette.Glass);
        }

        static void Terminal(Transform root, int node, string sign, bool plus, bool mini)
        {
            var pos = BoardLayout.NodePos(node);
            Shapes.Disc(root, "Terminal Base", BoardLayout.Local(pos, 0.0001f), 0.03f, 0.0025f, Palette.Rim);
            Shapes.Disc(root, "Terminal " + Grid.Name(node), BoardLayout.Local(pos, 0.0026f), 0.02f, 0.0035f, plus ? Palette.White : Palette.Graphite);
            Shapes.Text(root, "Sign", BoardLayout.Local(pos, 0.0068f), Shapes.Flat, mini ? 0.16f : 0.12f, sign,
                plus ? Palette.TextDark : Palette.TextLight, TextAlignmentOptions.Center, 0.02f, true);
        }
    }

    /// <summary>
    /// Draws the shared circuit on this device's copy of the board and keeps it in step with the host.
    /// Runs in every headset and on the laptop (observer view).
    /// </summary>
    [RequireComponent(typeof(BoardState))]
    public class BoardView : MonoBehaviour
    {
        public BoardState Board { get; private set; }
        public GameFlow Flow { get; private set; }
        public CircuitRenderer Parts { get; private set; }
        public Transform PartsRoot { get; private set; }

        /// <summary>This device is the researcher laptop: top-down view, no hands.</summary>
        public static bool IsObserver => SessionBootstrap.Instance != null && SessionBootstrap.Instance.ResolvedRole == AppRole.Researcher;

        bool m_Dirty = true, m_First = true;
        float m_FlowPhase;
        AudioSource m_Hum;
        JunctionDots m_Junctions;
        JunctionDots Junctions => m_Junctions ??= new JunctionDots(PartsRoot);

        void Awake()
        {
            Board = GetComponent<BoardState>();
            Flow = GetComponent<GameFlow>();
        }

        void Start()
        {
            BoardBuilder.Build(transform, false);
            PartsRoot = new GameObject("Parts").transform;
            PartsRoot.SetParent(transform, false);
            Parts = new CircuitRenderer(PartsRoot, Board.Config);
            Parts.Added += (part, pos) => Sfx.Play(Sound.Click, pos, 0.8f);
            Parts.Adjusted += (part, pos) => Sfx.Play(Sound.Click, pos, 0.55f);
            Parts.Removed += (part, pos) => Sfx.Play(Sound.Tick, pos, 0.6f);
            Board.Changed += MarkDirty;
            Flow.StateChanged += OnStateChanged;

            // Low hum on live wires, only audible close to the board.
            m_Hum = gameObject.AddComponent<AudioSource>();
            m_Hum.clip = Sfx.Hum();
            m_Hum.loop = true;
            m_Hum.spatialBlend = 1f;
            m_Hum.rolloffMode = AudioRolloffMode.Linear;
            m_Hum.minDistance = 0.15f;
            m_Hum.maxDistance = 0.7f;
            m_Hum.volume = 0f;
            m_Hum.playOnAwake = false;
        }

        void OnDestroy()
        {
            if (Board != null) Board.Changed -= MarkDirty;
            if (Flow != null) Flow.StateChanged -= OnStateChanged;
        }

        void MarkDirty() => m_Dirty = true;

        void OnStateChanged(RoundState before, RoundState now)
        {
            m_Dirty = true;
            if (before.Phase == now.Phase) return;
            if (now.Phase == Phase.Solved) Sfx.Play(Sound.Chime, transform.position, 1f);
            if (now.Phase == Phase.Dealing) Sfx.Play(Sound.Deal, transform.position, 0.8f);
            if (before.Phase == Phase.Testing && now.Phase == Phase.Building) Sfx.Play(Sound.Fail, transform.position, 0.7f);
        }

        void LateUpdate()
        {
            if (Parts == null) return;
            var solution = Board.Solution;

            if (m_Dirty)
            {
                m_Dirty = false;
                // Parts that are already there when we join should not all click and pop at once.
                Parts.Sync(Board.PartList, solution, !m_First);
                Junctions.Sync(Board.PartList, !m_First);
                m_First = !Board.IsSpawned;
            }

            // Success: current dots flow through the finished circuit.
            bool flowing = Board.IsSpawned && Flow.State.Value.Phase == Phase.Solved && !FlowView.On; // the Flow view has its own dots
            if (flowing) m_FlowPhase = Mathf.Repeat(m_FlowPhase + Time.deltaTime * 1.1f, 1f);
            foreach (var view in Parts.Views)
            {
                double amps = flowing && Tools.IsElectrical(view.Part.Type) ? solution.CurrentOf(view.Part.Id) : 0;
                view.SetFlow(m_FlowPhase, Math.Abs(amps) > Solver.FlowAmps ? (amps > 0 ? 1 : -1) : 0);
            }

            bool live = Board.IsSpawned && solution.LoopClosed && !Flow.State.Value.Paused && !IsObserver;
            float target = live ? 0.05f * Sfx.MasterVolume : 0f;
            m_Hum.volume = Mathf.MoveTowards(m_Hum.volume, target, Time.deltaTime * 0.2f);
            if (m_Hum.volume > 0.001f && !m_Hum.isPlaying) m_Hum.Play();
            else if (m_Hum.volume <= 0.001f && m_Hum.isPlaying) m_Hum.Stop();
        }
    }
}
