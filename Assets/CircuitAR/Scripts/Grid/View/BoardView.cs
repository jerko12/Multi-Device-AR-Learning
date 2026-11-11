using System.Collections.Generic;
using System.Text;
using CircuitAR.Grid.Network;
using TMPro;
using UnityEngine;

namespace CircuitAR.Grid.View
{
    /// <summary>
    /// Draws the shared board on every device: grid, level inputs/outputs, placed tiles, signal glow, multimeter and
    /// a status line. Also converts between world positions and grid cells for the interaction code.
    /// The grid is centred on this transform; cell (0,0) is the south-west corner.
    /// </summary>
    public class BoardView : MonoBehaviour
    {
        [SerializeField] BoardState board;
        [SerializeField] Material litMaterial;
        [SerializeField] Material unlitMaterial;
        [SerializeField] Material ghostMaterial;
        [Tooltip("Text size (world) for labels on and around the board. Increase if text is too small in the headset.")]
        [SerializeField] float labelFont = 0.09f;
        [Tooltip("Text size (world) for small captions (timelines, predictions).")]
        [SerializeField] float smallFont = 0.08f;
        [SerializeField] Color ghostAllowed = new(0.45f, 1f, 0.6f, 0.5f);
        [SerializeField] Color ghostRefused = new(1f, 0.35f, 0.3f, 0.5f);

        public BoardState Board => board;
        public Material LitMaterial => litMaterial;
        public Material UnlitMaterial => unlitMaterial;
        public Material GhostMaterial => ghostMaterial ? ghostMaterial : unlitMaterial;
        public float LabelFont => labelFont;
        public float SmallFont => smallFont;
        public Color GhostColor { get; set; }
        public Color GhostAllowed => ghostAllowed;
        public Color GhostRefused => ghostRefused;
        public float CellSize => board != null && board.Content != null ? board.Content.cellSize : 0.05f;
        public const float SurfaceY = 0.006f;

        public Color LevelColor(int level) => board.Content.LevelColor(level);

        LevelDefinition m_Built;
        Transform m_Static, m_TilesRoot;
        readonly Dictionary<Vector2Int, TileView> m_Views = new();
        readonly List<InputView> m_InputViews = new();
        readonly List<OutputView> m_OutputViews = new();
        ProbeView m_Probe;
        TextMeshPro m_StatusSouth, m_StatusNorth;

        void OnEnable()
        {
            GhostColor = ghostAllowed;
            if (board == null) board = GetComponent<BoardState>();
            board.LayoutChanged += Sync;
            board.Ticked += Refresh;
        }

        void OnDisable()
        {
            if (board == null) return;
            board.LayoutChanged -= Sync;
            board.Ticked -= Refresh;
        }

        void Start() => Sync();

        // Also refresh a few times per second so changes while paused (measure, predictions) show up.
        float m_NextRefresh;
        void Update()
        {
            if (Time.unscaledTime < m_NextRefresh) return;
            m_NextRefresh = Time.unscaledTime + 0.1f;
            Refresh();
        }

        // ------------------------------------------------------------------ Coordinates

        Vector2Int Size => board.Level != null ? board.Level.size : new Vector2Int(8, 6);

        public Vector3 CellToLocal(Vector2Int c)
        {
            float s = CellSize;
            var size = Size;
            return new Vector3((c.x + 0.5f - size.x * 0.5f) * s, SurfaceY, (c.y + 0.5f - size.y * 0.5f) * s);
        }

        public Vector3 CellToWorld(Vector2Int c) => transform.TransformPoint(CellToLocal(c));

        public bool LocalToCell(Vector3 local, out Vector2Int cell)
        {
            float s = CellSize;
            var size = Size;
            cell = new Vector2Int(Mathf.FloorToInt(local.x / s + size.x * 0.5f), Mathf.FloorToInt(local.z / s + size.y * 0.5f));
            return cell.x >= 0 && cell.y >= 0 && cell.x < size.x && cell.y < size.y;
        }

        /// <summary>Intersects a ray with the board surface. True if it hits a cell.</summary>
        public bool RaycastCell(Ray ray, float maxDistance, out Vector2Int cell, out Vector3 hitPoint)
        {
            cell = default;
            hitPoint = default;
            var plane = new Plane(transform.up, transform.TransformPoint(new Vector3(0, SurfaceY, 0)));
            if (!plane.Raycast(ray, out float d) || d > maxDistance) return false;
            hitPoint = ray.GetPoint(d);
            return LocalToCell(transform.InverseTransformPoint(hitPoint), out cell);
        }

        // ------------------------------------------------------------------ Building

        void Sync()
        {
            var level = board.Level;
            if (level == null) return;
            if (level != m_Built) BuildStatic(level);

            var desired = new Dictionary<Vector2Int, (TileDefinition def, int rot, int config, int seat)>();
            foreach (var p in level.prefilled) if (p.tile != null) desired[p.cell] = (p.tile, p.rotation, p.config, -1);
            if (board.IsSpawned)
                foreach (var t in board.Tiles) desired[t.Cell] = (board.Content.Tile(t.TileId), t.Rotation, t.Config, t.Seat);

            var stale = new List<Vector2Int>();
            foreach (var kv in m_Views)
            {
                if (!desired.TryGetValue(kv.Key, out var d) || d.def != kv.Value.Definition || d.rot != kv.Value.Rotation || d.seat != kv.Value.Seat)
                    stale.Add(kv.Key);
                else if (d.config != kv.Value.Config) kv.Value.SetConfig(d.config);
            }
            foreach (var c in stale) { Destroy(m_Views[c].gameObject); m_Views.Remove(c); }

            foreach (var kv in desired)
            {
                if (m_Views.ContainsKey(kv.Key) || kv.Value.def == null) continue;
                var go = new GameObject($"Tile {kv.Value.def.name} {kv.Key.x}:{kv.Key.y}");
                go.transform.SetParent(m_TilesRoot, false);
                go.transform.localPosition = CellToLocal(kv.Key);
                var view = go.AddComponent<TileView>();
                view.Build(this, kv.Value.def, kv.Key, kv.Value.rot, kv.Value.config, kv.Value.seat);
                m_Views[kv.Key] = view;
            }

            foreach (var v in m_Views.Values) v.RefreshArms();
            Refresh();
        }

        void BuildStatic(LevelDefinition level)
        {
            if (m_Static) Destroy(m_Static.gameObject);
            if (m_TilesRoot) Destroy(m_TilesRoot.gameObject);
            m_Views.Clear();
            m_InputViews.Clear();
            m_OutputViews.Clear();
            m_Built = level;

            m_Static = new GameObject("Board Static").transform;
            m_Static.SetParent(transform, false);
            m_TilesRoot = new GameObject("Tiles").transform;
            m_TilesRoot.SetParent(transform, false);

            float s = CellSize;
            var size = level.size;
            float w = size.x * s, h = size.y * s;
            Viz.Box(m_Static, "Base", new Vector3(0, SurfaceY * 0.5f - 0.001f, 0), new Vector3(w + 0.012f, SurfaceY, h + 0.012f), litMaterial, new Color(0.11f, 0.12f, 0.15f));

            for (int y = 0; y < size.y; y++)
            for (int x = 0; x < size.x; x++)
            {
                var c = new Vector2Int(x, y);
                var p = CellToLocal(c);
                if (level.IsBlocked(c))
                    Viz.Box(m_Static, $"Blocked {x}:{y}", p + new Vector3(0, s * 0.15f, 0), new Vector3(s * 0.9f, s * 0.3f, s * 0.9f), litMaterial, new Color(0.3f, 0.3f, 0.32f));
                else
                    Viz.Box(m_Static, $"Cell {x}:{y}", p + new Vector3(0, 0.0005f, 0), new Vector3(s * 0.92f, 0.001f, s * 0.92f), unlitMaterial,
                            (x + y) % 2 == 0 ? new Color(0.17f, 0.18f, 0.22f) : new Color(0.15f, 0.16f, 0.2f));
            }

            float left = -w * 0.5f - 0.008f, right = w * 0.5f + 0.008f;
            for (int i = 0; i < level.inputs.Count; i++)
            {
                var go = new GameObject($"Input {level.inputs[i].label}");
                go.transform.SetParent(m_Static, false);
                go.transform.localPosition = CellToLocal(level.inputs[i].cell);
                var view = go.AddComponent<InputView>();
                view.Build(this, level.inputs[i], left - go.transform.localPosition.x);
                m_InputViews.Add(view);
            }
            for (int i = 0; i < level.outputs.Count; i++)
            {
                var go = new GameObject($"Output {level.outputs[i].label}");
                go.transform.SetParent(m_Static, false);
                go.transform.localPosition = CellToLocal(level.outputs[i].cell);
                var view = go.AddComponent<OutputView>();
                view.Build(this, level, i, right - go.transform.localPosition.x);
                m_OutputViews.Add(view);
            }

            var probeGo = new GameObject("Multimeter");
            probeGo.transform.SetParent(m_Static, false);
            m_Probe = probeGo.AddComponent<ProbeView>();
            m_Probe.Build(this);

            // Status line on the south edge, and a copy facing the other side of the table.
            m_StatusSouth = StatusText("Status South", new Vector3(0, 0.002f, -h * 0.5f - 0.03f), 0f, w);
            m_StatusNorth = StatusText("Status North", new Vector3(0, 0.002f, h * 0.5f + 0.03f), 180f, w);
        }

        TextMeshPro StatusText(string name, Vector3 pos, float yaw, float width)
        {
            var t = Viz.FlatText(m_Static, name, pos, labelFont, "", TextAlignmentOptions.Center, width * 1.3f, yaw);
            t.textWrappingMode = TextWrappingModes.Normal;
            t.rectTransform.sizeDelta = new Vector2(width * 1.3f, 0.05f);
            return t;
        }

        /// <summary>Creates a translucent preview tile (used by the tool controller).</summary>
        public TileView CreateGhost(TileDefinition def, Vector2Int cell, int rotation)
        {
            var go = new GameObject("Ghost");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = CellToLocal(cell) + new Vector3(0, 0.002f, 0);
            var view = go.AddComponent<TileView>();
            view.Build(this, def, cell, rotation, 0, -1, ghost: true);
            return view;
        }

        // ------------------------------------------------------------------ Per tick

        void Refresh()
        {
            var level = board.Level;
            if (level == null || level != m_Built) return;

            foreach (var kv in m_Views)
            {
                board.CellLevels(kv.Key, out int a, out int b);
                kv.Value.SetSignal(a, b);
            }
            foreach (var iv in m_InputViews) iv.Refresh(board.Tick);
            if (board.IsSpawned)
            {
                foreach (var ov in m_OutputViews) ov.Refresh(board, level);
                m_Probe.Refresh(board);
            }

            var sb = new StringBuilder();
            sb.Append("<b>").Append(level.title).Append("</b>: ").Append(level.goal).Append('\n');
            if (board.IsSpawned)
            {
                if (board.TestActive.Value) sb.Append($"<color=#FFD040>TEST RUNNING {Mathf.RoundToInt(board.SolveProgress * 100f)}%</color>");
                else sb.Append(board.Run.Value == RunState.Running ? "Running" : "<color=#80C8FF>Paused</color>");
                sb.Append(" · tick ").Append(board.Tick);
                if (!board.TestActive.Value && board.LastTestResult.Value == 1) sb.Append(" · <color=#3CE07A>last test passed</color>");
                if (!board.TestActive.Value && board.LastTestResult.Value == 2) sb.Append(" · <color=#FF5A5A>last test failed</color>");
            }
            m_StatusSouth.text = m_StatusNorth.text = sb.ToString();
        }
    }
}
