using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CircuitAR.Logging;
using CircuitAR.Session;
using Unity.Netcode;
using UnityEngine;

namespace CircuitAR.Grid.Network
{
    public struct NetTile : INetworkSerializable, IEquatable<NetTile>
    {
        public short X, Y, TileId;
        public byte Rotation, Config;
        /// <summary>Seat of the student who placed it (-1 = level/researcher). Drives the "who did what" colour.</summary>
        public sbyte Seat;

        public Vector2Int Cell => new(X, Y);

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref X); s.SerializeValue(ref Y); s.SerializeValue(ref TileId);
            s.SerializeValue(ref Rotation); s.SerializeValue(ref Config); s.SerializeValue(ref Seat);
        }

        public bool Equals(NetTile o) => X == o.X && Y == o.Y && TileId == o.TileId && Rotation == o.Rotation && Config == o.Config && Seat == o.Seat;
    }

    public struct NetPrediction : INetworkSerializable, IEquatable<NetPrediction>
    {
        public sbyte Seat;
        public byte Output;
        /// <summary>1 = "will work", 2 = "will not work".</summary>
        public byte Value;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Seat); s.SerializeValue(ref Output); s.SerializeValue(ref Value);
        }

        public bool Equals(NetPrediction o) => Seat == o.Seat && Output == o.Output && Value == o.Value;
    }

    public enum RunState : byte { Paused, Running }

    public enum ToolAction : byte { Measure, PlayPause, Step, Reset, Test, Predict }

    /// <summary>
    /// The shared grid. Server-authoritative: clients send requests, the server validates them against the
    /// student's tools, the level inventory and the session rules, applies them, logs them and runs the simulation.
    /// Signal levels are streamed to clients every tick (a few bytes per cell).
    /// </summary>
    public class BoardState : NetworkBehaviour
    {
        public const int HistoryTicks = 32;

        [SerializeField] CircuitARContent content;

        public static BoardState Instance { get; private set; }

        public NetworkVariable<int> LevelIndex = new(0);
        public NetworkList<NetTile> Tiles;
        public NetworkList<NetPrediction> Predictions;
        public NetworkVariable<SessionRules> Rules = new(SessionRules.Default);
        public NetworkVariable<RunState> Run = new(RunState.Running);
        public NetworkVariable<float> TicksPerSecond = new(5f);
        public NetworkVariable<bool> TestActive = new(false);
        /// <summary>0 = none yet, 1 = last test passed, 2 = last test failed.</summary>
        public NetworkVariable<byte> LastTestResult = new(0);
        /// <summary>Cell the multimeter points at (y * 256 + x), or -1.</summary>
        public NetworkVariable<int> ProbeCell = new(-1);

        public CircuitARContent Content => content;
        public LevelDefinition Level => content != null ? content.Level(LevelIndex.Value) : null;

        /// <summary>Tile layout mirror on every peer (used for visuals and local pre-checks, never stepped on clients).</summary>
        public GridSimulation Layout { get; private set; }

        // ---- Live data received every tick (all peers) ----
        public int Tick { get; private set; }
        public float SolveProgress { get; private set; }
        byte[] m_Cells = Array.Empty<byte>();
        byte[] m_Outputs = Array.Empty<byte>();
        readonly byte[][] m_CellHistory = new byte[HistoryTicks][];
        readonly byte[][] m_OutputHistory = new byte[HistoryTicks][];
        int m_HistoryHead, m_HistoryCount;

        public event Action LayoutChanged;
        public event Action Ticked;
        /// <summary>A message for the local student (refusals, test results).</summary>
        public event Action<string> LocalFeedback;

        LevelRunner m_Runner;
        float m_Accumulator;

        void Awake()
        {
            Instance = this;
            Tiles = new NetworkList<NetTile>();
            Predictions = new NetworkList<NetPrediction>();
        }

        public override void OnNetworkSpawn()
        {
            Tiles.OnListChanged += _ => RebuildLayout();
            LevelIndex.OnValueChanged += (_, _) => RebuildLayout();
            if (IsServer)
            {
                Rules.Value = content.defaultRules;
                TicksPerSecond.Value = content.ticksPerSecond;
                NetworkManager.OnClientConnectedCallback += SendSnapshotTo;
                ServerLoadLevel(LevelIndex.Value);
            }
            RebuildLayout();
        }

        public override void OnNetworkDespawn()
        {
            if (NetworkManager != null) NetworkManager.OnClientConnectedCallback -= SendSnapshotTo;
            m_Runner = null; // stop ticking while Netcode shuts down
        }

        // =====================================================================================================
        // Queries
        // =====================================================================================================

        public int CellIndex(Vector2Int c) => Level == null ? -1 : c.y * Level.size.x + c.x;

        /// <summary>Wires: (channel 0, channel 1). Components: (max output, max input).</summary>
        public void CellLevels(Vector2Int c, out int a, out int b)
        {
            int i = CellIndex(c) * 2;
            a = i >= 0 && i + 1 < m_Cells.Length ? m_Cells[i] : 0;
            b = i >= 0 && i + 1 < m_Cells.Length ? m_Cells[i + 1] : 0;
        }

        public int OutputActual(int o) => o * 3 < m_Outputs.Length ? m_Outputs[o * 3] : 0;
        public OutputStatus OutputStatusOf(int o) => o * 3 + 1 < m_Outputs.Length ? (OutputStatus)m_Outputs[o * 3 + 1] : OutputStatus.Unknown;
        public bool OutputExpected(int o) => o * 3 + 2 < m_Outputs.Length && m_Outputs[o * 3 + 2] != 0;

        public int HistoryCount => m_HistoryCount;

        /// <summary>Display level of a cell 'ago' ticks back (0 = now).</summary>
        public int CellLevelAgo(Vector2Int c, int ago)
        {
            var snap = Snapshot(m_CellHistory, ago);
            int i = CellIndex(c) * 2;
            return snap == null || i < 0 || i + 1 >= snap.Length ? 0 : Mathf.Max(snap[i], snap[i + 1]);
        }

        public bool OutputAgo(int o, int ago, out int actual, out bool expected)
        {
            var snap = Snapshot(m_OutputHistory, ago);
            actual = 0; expected = false;
            if (snap == null || o * 3 + 2 >= snap.Length) return false;
            actual = snap[o * 3];
            expected = snap[o * 3 + 2] != 0;
            return true;
        }

        byte[] Snapshot(byte[][] ring, int ago)
        {
            if (ago < 0 || ago >= m_HistoryCount) return null;
            return ring[(m_HistoryHead - 1 - ago + HistoryTicks * 2) % HistoryTicks];
        }

        public int PlacedCount(TileDefinition tile)
        {
            int id = content.TileId(tile), n = 0;
            foreach (var t in Tiles) if (t.TileId == id) n++;
            return n;
        }

        /// <summary>-1 unlimited, otherwise how many more can be placed.</summary>
        public int Remaining(TileDefinition tile)
        {
            if (!Rules.Value.inventoryLimits || Level == null) return -1;
            int limit = Level.InventoryCount(tile);
            return limit < 0 ? -1 : Mathf.Max(0, limit - PlacedCount(tile));
        }

        public bool TryGetPlaced(Vector2Int c, out NetTile tile, out int index)
        {
            for (int i = 0; i < Tiles.Count; i++)
                if (Tiles[i].X == c.x && Tiles[i].Y == c.y) { tile = Tiles[i]; index = i; return true; }
            tile = default; index = -1;
            return false;
        }

        public bool TryGetPrediction(int seat, int output, out byte value)
        {
            foreach (var p in Predictions)
                if (p.Seat == seat && p.Output == output) { value = p.Value; return true; }
            value = 0;
            return false;
        }

        public static int PackCell(Vector2Int c) => c.y * 256 + c.x;
        public static Vector2Int UnpackCell(int v) => new(v % 256, v / 256);

        void RebuildLayout()
        {
            var level = Level;
            if (level == null) { Layout = null; LayoutChanged?.Invoke(); return; }
            var sim = new GridSimulation(level.size.x, level.size.y, content.maxLevel);
            foreach (var f in level.FixedTiles(content)) sim.SetTile(f.cell, f.tile, f.rotation, f.config);
            foreach (var t in Tiles) sim.SetTile(t.Cell, content.Tile(t.TileId), t.Rotation, t.Config);
            Layout = sim;
            LayoutChanged?.Invoke();
        }

        // =====================================================================================================
        // Client requests (call these from interaction code)
        // =====================================================================================================

        public void RequestPlace(Vector2Int c, TileDefinition tile, int rotation) =>
            PlaceRpc((short)c.x, (short)c.y, (short)content.TileId(tile), (byte)(rotation & 3));
        public void RequestRemove(Vector2Int c) => RemoveRpc((short)c.x, (short)c.y);
        public void RequestRotate(Vector2Int c) => RotateRpc((short)c.x, (short)c.y);
        public void RequestConfigure(Vector2Int c) => ConfigureRpc((short)c.x, (short)c.y);
        public void RequestAction(ToolAction action, Vector2Int cell = default, int output = 0) =>
            ActionRpc(action, PackCell(cell), (byte)output);

        // =====================================================================================================
        // Server: validation + application
        // =====================================================================================================

        SessionManager Session => SessionManager.Instance;

        [Rpc(SendTo.Server)]
        void PlaceRpc(short x, short y, short tileId, byte rotation, RpcParams rpc = default)
        {
            var sender = rpc.Receive.SenderClientId;
            var cell = new Vector2Int(x, y);
            var tile = content.Tile(tileId);
            var level = Level;
            if (tile == null || level == null || tile.IsLevelTile) return;
            int mask = Session.ToolMaskOf(sender);

            if (TestActive.Value) { Refuse(sender, "place", tile.name, "Wait until the test is finished."); return; }
            if (!content.MaskOwns(mask, tile)) { Refuse(sender, "place", tile.name, $"That's a {ToolName(tile)} tile.{AskHolder(tile)}"); return; }
            if (!level.InBounds(cell) || level.IsBlocked(cell) || level.IsFixedCell(cell) || TryGetPlaced(cell, out _, out _))
            { Refuse(sender, "place", tile.name, "That cell is taken."); return; }
            if (Rules.Value.inventoryLimits)
            {
                int limit = level.InventoryCount(tile);
                if (limit == 0) { Refuse(sender, "place", tile.name, $"No {tile.DisplayName} in this level."); return; }
                if (limit > 0 && PlacedCount(tile) >= limit) { Refuse(sender, "place", tile.name, $"No {tile.DisplayName} left."); return; }
            }

            int rot = tile.Rotatable ? rotation & 3 : 0;
            Tiles.Add(new NetTile { X = x, Y = y, TileId = tileId, Rotation = (byte)rot, Seat = (sbyte)SeatOf(sender) });
            m_Runner.Sim.SetTile(cell, tile, rot, 0);
            Log(sender, "place", tile.name, $"{x}:{y} r{rot}");
        }

        [Rpc(SendTo.Server)]
        void RemoveRpc(short x, short y, RpcParams rpc = default)
        {
            var sender = rpc.Receive.SenderClientId;
            if (!CanEdit(sender, new Vector2Int(x, y), "remove", out var t, out int index)) return;
            Tiles.RemoveAt(index);
            m_Runner.Sim.RemoveTile(t.Cell);
            Log(sender, "remove", content.Tile(t.TileId).name, $"{x}:{y}");
        }

        [Rpc(SendTo.Server)]
        void RotateRpc(short x, short y, RpcParams rpc = default)
        {
            var sender = rpc.Receive.SenderClientId;
            if (!CanEdit(sender, new Vector2Int(x, y), "rotate", out var t, out int index)) return;
            var def = content.Tile(t.TileId);
            if (!def.Rotatable) return;
            t.Rotation = (byte)((t.Rotation + 1) & 3);
            Tiles[index] = t;
            m_Runner.Sim.SetTile(t.Cell, def, t.Rotation, t.Config);
            Log(sender, "rotate", def.name, $"{x}:{y} r{t.Rotation}");
        }

        [Rpc(SendTo.Server)]
        void ConfigureRpc(short x, short y, RpcParams rpc = default)
        {
            var sender = rpc.Receive.SenderClientId;
            if (!CanEdit(sender, new Vector2Int(x, y), "configure", out var t, out int index)) return;
            var def = content.Tile(t.TileId);
            if (def.ConfigOptions <= 1) return;
            t.Config = (byte)((t.Config + 1) % def.ConfigOptions);
            Tiles[index] = t;
            m_Runner.Sim.SetTile(t.Cell, def, t.Rotation, t.Config);
            Log(sender, "configure", def.name, $"{x}:{y} {def.ConfigLabel(t.Config)}");
        }

        bool CanEdit(ulong sender, Vector2Int cell, string action, out NetTile tile, out int index)
        {
            if (!TryGetPlaced(cell, out tile, out index)) return false;
            var def = content.Tile(tile.TileId);
            if (TestActive.Value) { Refuse(sender, action, def.name, "Wait until the test is finished."); return false; }
            if (Rules.Value.ownerOnlyEditing && !content.MaskOwns(Session.ToolMaskOf(sender), def))
            {
                Refuse(sender, action, def.name, $"Only the {ToolName(def)} tool can {action} this.{AskHolder(def)}");
                return false;
            }
            return true;
        }

        [Rpc(SendTo.Server)]
        void ActionRpc(ToolAction action, int packedCell, byte output, RpcParams rpc = default)
        {
            var sender = rpc.Receive.SenderClientId;
            int mask = Session.ToolMaskOf(sender);
            bool timeAllowed = !Rules.Value.onlyTimeToolControlsTime || content.MaskHas(mask, ToolAbility.TimeControl);

            switch (action)
            {
                case ToolAction.Measure:
                    if (!content.MaskHas(mask, ToolAbility.Measure)) { Refuse(sender, "measure", "", "Only the multimeter can measure." + AskHolder(ToolAbility.Measure)); return; }
                    ProbeCell.Value = packedCell;
                    var c = UnpackCell(packedCell);
                    m_Runner.Sim.CellDisplay(c, out int a, out int b);
                    Log(sender, "measure", $"{c.x}:{c.y}", content.Volts(Mathf.Max(a, b)));
                    break;

                case ToolAction.PlayPause:
                    if (!timeAllowed) { Refuse(sender, "play_pause", "", "Ask the time keeper." + AskHolder(ToolAbility.TimeControl)); return; }
                    Run.Value = Run.Value == RunState.Running ? RunState.Paused : RunState.Running;
                    Log(sender, Run.Value == RunState.Running ? "play" : "pause");
                    break;

                case ToolAction.Step:
                    if (!timeAllowed) { Refuse(sender, "step", "", "Ask the time keeper." + AskHolder(ToolAbility.TimeControl)); return; }
                    Run.Value = RunState.Paused;
                    StepServer();
                    Log(sender, "step", "", m_Runner.Sim.Tick.ToString());
                    break;

                case ToolAction.Reset:
                    if (!timeAllowed) { Refuse(sender, "reset", "", "Ask the time keeper." + AskHolder(ToolAbility.TimeControl)); return; }
                    if (TestActive.Value) return;
                    m_Runner.Restart();
                    BroadcastTick();
                    Log(sender, "reset");
                    break;

                case ToolAction.Test:
                    bool testAllowed = !Rules.Value.onlyTimeToolControlsTime || content.MaskHas(mask, ToolAbility.Test);
                    if (!testAllowed) { Refuse(sender, "test", "", "Only the multimeter can start a test." + AskHolder(ToolAbility.Test)); return; }
                    ServerStartTest(sender);
                    break;

                case ToolAction.Predict:
                    ServerTogglePrediction(sender, output);
                    break;
            }
        }

        // ---------------- Predictions & tests ----------------

        void ServerTogglePrediction(ulong sender, int output)
        {
            int seat = SeatOf(sender);
            if (seat < 0 || Level == null || output >= Level.outputs.Count || TestActive.Value) return;
            byte next = 1;
            for (int i = 0; i < Predictions.Count; i++)
            {
                if (Predictions[i].Seat != seat || Predictions[i].Output != output) continue;
                next = (byte)((Predictions[i].Value + 1) % 3); // works → fails → none
                Predictions.RemoveAt(i);
                break;
            }
            if (next != 0) Predictions.Add(new NetPrediction { Seat = (sbyte)seat, Output = (byte)output, Value = next });
            Log(sender, "predict", Level.outputs[output].label, next == 1 ? "works" : next == 2 ? "fails" : "cleared");
        }

        void ServerStartTest(ulong sender)
        {
            if (TestActive.Value || Level == null) return;
            if (Rules.Value.requirePredictions)
            {
                int needed = Session.Participants.Count * Level.outputs.Count;
                if (Predictions.Count < needed)
                {
                    Refuse(sender, "test", "", $"Everyone must predict every output first ({Predictions.Count}/{needed}).");
                    return;
                }
            }
            Log(sender, "test_start", Level.name, PredictionSummary());
            m_Runner.Restart();
            TestActive.Value = true;
            Run.Value = RunState.Running;
            BroadcastTick();
        }

        void ServerEndTest(bool passed)
        {
            TestActive.Value = false;
            LastTestResult.Value = (byte)(passed ? 1 : 2);
            var level = Level;
            var results = new StringBuilder();
            for (int o = 0; o < level.outputs.Count; o++)
            {
                var status = m_Runner.Checker.Status(o);
                if (results.Length > 0) results.Append(';');
                results.Append(level.outputs[o].label).Append('=').Append(status);
            }
            Log(NetworkManager.ServerClientId, passed ? "test_pass" : "test_fail", level.name, results.ToString());

            foreach (var p in Predictions)
            {
                var status = m_Runner.Checker.Status(p.Output);
                bool predictedWorks = p.Value == 1;
                bool works = status == OutputStatus.Correct;
                InteractionLog.Instance?.ServerWrite(ClientOfSeat(p.Seat), "prediction_result", level.outputs[p.Output].label,
                    $"predicted={(predictedWorks ? "works" : "fails")} actual={status} {(predictedWorks == works ? "right" : "wrong")}");
            }
            Predictions.Clear();

            if (passed) Log(NetworkManager.ServerClientId, "level_solved", level.name, m_Runner.Checker.SolvedAtTick.ToString());
            FeedbackRpc(passed ? "Test passed! Level solved." : $"Test failed: {results}", RpcTarget.ClientsAndHost);
        }

        string PredictionSummary()
        {
            var sb = new StringBuilder();
            foreach (var p in Predictions)
            {
                if (sb.Length > 0) sb.Append(';');
                sb.Append(SessionManager.ParticipantCode(p.Seat)).Append(':').Append(Level.outputs[p.Output].label)
                  .Append('=').Append(p.Value == 1 ? "works" : "fails");
            }
            return sb.ToString();
        }

        // ---------------- Researcher controls (server only) ----------------

        public void ServerLoadLevel(int index)
        {
            if (!IsServer) return;
            index = Mathf.Clamp(index, 0, Mathf.Max(0, content.levels.Count - 1));
            var level = content.Level(index);
            if (level == null) { Debug.LogError("[BoardState] No levels in CircuitARContent."); return; }
            LevelIndex.Value = index;
            Tiles.Clear();
            Predictions.Clear();
            TestActive.Value = false;
            LastTestResult.Value = 0;
            ProbeCell.Value = -1;
            m_Runner = new LevelRunner(content, level);
            Run.Value = RunState.Running;
            m_Accumulator = 0f;
            ResetHistory();
            Log(NetworkManager.ServerClientId, "level_load", level.name, index.ToString());
            BroadcastTick();
        }

        /// <summary>Places the level's reference solution (researcher demo / debugging).</summary>
        public void ServerPlaceSolution()
        {
            if (!IsServer || Level == null) return;
            foreach (var p in Level.referenceSolution)
            {
                if (p.tile == null || TryGetPlaced(p.cell, out _, out _) || Level.IsFixedCell(p.cell)) continue;
                Tiles.Add(new NetTile { X = (short)p.cell.x, Y = (short)p.cell.y, TileId = (short)content.TileId(p.tile), Rotation = (byte)p.rotation, Config = (byte)p.config, Seat = -1 });
                m_Runner.Place(p);
            }
            Log(NetworkManager.ServerClientId, "solution_shown", Level.name);
        }

        public void ServerClearBoard()
        {
            if (!IsServer) return;
            ServerLoadLevel(LevelIndex.Value);
        }

        public void ServerSetRules(SessionRules rules)
        {
            if (!IsServer || rules.Equals(Rules.Value)) return;
            Rules.Value = rules;
            Log(NetworkManager.ServerClientId, "rules", "", rules.ToString());
        }

        public void ServerSetSpeed(float ticksPerSecond)
        {
            if (!IsServer) return;
            TicksPerSecond.Value = Mathf.Clamp(ticksPerSecond, 0.5f, 20f);
        }

        public void ServerTogglePause() => Run.Value = Run.Value == RunState.Running ? RunState.Paused : RunState.Running;
        public void ServerStep() { Run.Value = RunState.Paused; StepServer(); }
        public void ServerRestart() { m_Runner?.Restart(); BroadcastTick(); }
        public void ServerTest() => ServerStartTest(NetworkManager.ServerClientId);
        public LevelChecker ServerChecker => m_Runner?.Checker;

        // ---------------- Ticking ----------------

        void Update()
        {
            if (!IsServer || !IsSpawned || m_Runner == null || Run.Value != RunState.Running) return;
            if (NetworkManager == null || !NetworkManager.IsListening || NetworkManager.ShutdownInProgress) return;
            m_Accumulator += Time.deltaTime;
            float dt = 1f / Mathf.Max(0.1f, TicksPerSecond.Value);
            int steps = 0;
            while (m_Accumulator >= dt && steps < 5) { m_Accumulator -= dt; StepServer(); steps++; }
            if (steps == 5) m_Accumulator = 0f;
        }

        void StepServer()
        {
            m_Runner.Step();
            if (TestActive.Value)
            {
                if (m_Runner.Checker.Solved) ServerEndTest(true);
                else if (m_Runner.Sim.Tick >= m_Runner.MaxTestTicks) ServerEndTest(false);
            }
            BroadcastTick();
        }

        void BroadcastTick()
        {
            if (m_Runner == null || !IsSpawned || NetworkManager == null || NetworkManager.ShutdownInProgress) return;
            var (cells, outputs, progress) = BuildTickData();
            ApplyTick(m_Runner.Sim.Tick, cells, outputs, progress);
            TickRpc(m_Runner.Sim.Tick, cells, outputs, progress, RpcTarget.NotServer);
        }

        void SendSnapshotTo(ulong clientId)
        {
            if (m_Runner == null || clientId == NetworkManager.ServerClientId) return;
            var (cells, outputs, progress) = BuildTickData();
            TickRpc(m_Runner.Sim.Tick, cells, outputs, progress, RpcTarget.Single(clientId, RpcTargetUse.Temp));
        }

        (byte[] cells, byte[] outputs, byte progress) BuildTickData()
        {
            var level = m_Runner.Level;
            var sim = m_Runner.Sim;
            var cells = new byte[level.size.x * level.size.y * 2];
            for (int y = 0; y < level.size.y; y++)
            for (int x = 0; x < level.size.x; x++)
            {
                sim.CellDisplay(new Vector2Int(x, y), out int a, out int b);
                int i = (y * level.size.x + x) * 2;
                cells[i] = (byte)a;
                cells[i + 1] = (byte)b;
            }
            bool showStatus = Rules.Value.showLiveCorrectness || TestActive.Value;
            var outputs = new byte[level.outputs.Count * 3];
            for (int o = 0; o < level.outputs.Count; o++)
            {
                outputs[o * 3] = (byte)m_Runner.OutputLevel(o);
                outputs[o * 3 + 1] = (byte)(showStatus ? m_Runner.Checker.Status(o) : OutputStatus.Unknown);
                outputs[o * 3 + 2] = (byte)(m_Runner.Checker.ExpectedNow(o) ? 1 : 0);
            }
            var progress = (byte)Mathf.RoundToInt((showStatus ? m_Runner.Checker.Progress : 0f) * 100f);
            return (cells, outputs, progress);
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void TickRpc(int tick, byte[] cells, byte[] outputs, byte progress, RpcParams rpc = default) =>
            ApplyTick(tick, cells, outputs, progress);

        void ApplyTick(int tick, byte[] cells, byte[] outputs, byte progress)
        {
            if (tick < Tick) ResetHistory();
            Tick = tick;
            m_Cells = cells;
            m_Outputs = outputs;
            SolveProgress = progress / 100f;
            m_CellHistory[m_HistoryHead] = cells;
            m_OutputHistory[m_HistoryHead] = outputs;
            m_HistoryHead = (m_HistoryHead + 1) % HistoryTicks;
            m_HistoryCount = Mathf.Min(m_HistoryCount + 1, HistoryTicks);
            Ticked?.Invoke();
        }

        void ResetHistory()
        {
            m_HistoryHead = 0;
            m_HistoryCount = 0;
            Tick = 0;
        }

        // ---------------- Helpers ----------------

        [Rpc(SendTo.SpecifiedInParams)]
        void FeedbackRpc(string message, RpcParams rpc = default) => LocalFeedback?.Invoke(message);

        void Refuse(ulong sender, string action, string target, string message)
        {
            Log(sender, "denied", action, $"{target} {message}".Trim());
            if (sender != NetworkManager.ServerClientId)
                FeedbackRpc(message, RpcTarget.Single(sender, RpcTargetUse.Temp));
            else
                LocalFeedback?.Invoke(message);
        }

        void Log(ulong client, string evt, string target = "", string value = "") =>
            InteractionLog.Instance?.ServerWrite(client, evt, target, value);

        int SeatOf(ulong client) => Session != null && Session.TryGetParticipant(client, out var p) ? p.Seat : -1;

        ulong ClientOfSeat(int seat)
        {
            foreach (var p in Session.Participants) if (p.Seat == seat) return p.ClientId;
            return NetworkManager.ServerClientId;
        }

        string ToolName(TileDefinition tile) => content.ToolOwning(tile)?.DisplayName ?? "another";

        string AskHolder(TileDefinition tile) =>
            Session != null && Session.TryFindHolder(tile, out var h) ? $" Ask {h.Code}." : "";

        string AskHolder(ToolAbility ability) =>
            Session != null && Session.TryFindHolder(ability, out var h) ? $" Ask {h.Code}." : "";

        static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
