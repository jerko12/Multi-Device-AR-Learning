using System;
using System.Collections.Generic;
using System.Globalization;
using Unity.Netcode;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// The shared circuit. The laptop host decides: headsets send requests ("place resistor at B3-C3") and mirror the result.
    /// Only board coordinates are synced. Where each player's board stands in the room never leaves the headset.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(GameFlow))]
    public class BoardState : NetworkBehaviour
    {
        public static BoardState Instance { get; private set; }

        [SerializeField] GameConfig config;

        public NetworkList<Part> Parts;

        public GameConfig Config => GameConfig.OrDefault(config);
        public GameFlow Flow { get; private set; }

        /// <summary>The circuit or its input changed (everywhere).</summary>
        public event Action Changed;
        /// <summary>The host refused something this player tried. Text is ready to show.</summary>
        public event Action<string> Denied;
        /// <summary>(seat, board position, part id or -1, node or -1). Fires for every player's pointer, about 10 times per second.</summary>
        public event Action<int, Vector2, int, int> PointerMoved;

        readonly List<Part> m_Cache = new List<Part>();
        Solution m_Solution;
        bool m_Dirty = true;

        // Host only.
        struct UndoEntry { public byte Kind; public Part Before, After; }
        const byte UndoPlace = 0, UndoRemove = 1, UndoChange = 2;
        readonly List<UndoEntry>[] m_Undo = { new List<UndoEntry>(), new List<UndoEntry>(), new List<UndoEntry>(), new List<UndoEntry>() };
        readonly Dictionary<int, (int seat, float time)> m_LastPointedPart = new Dictionary<int, (int, float)>();
        readonly float[] m_PointStart = new float[4], m_PointLast = new float[4];
        readonly string[] m_PointTarget = new string[4];
        readonly bool[] m_Pointing = new bool[4];
        ushort m_NextId;

        void Awake()
        {
            Instance = this;
            Flow = GetComponent<GameFlow>();
            Parts = new NetworkList<Part>();
        }

        public override void OnNetworkSpawn()
        {
            Parts.OnListChanged += OnListChanged;
            Touch();
        }

        public override void OnNetworkDespawn()
        {
            Parts.OnListChanged -= OnListChanged;
            Touch();
        }

        void OnListChanged(NetworkListEvent<Part> _) => Touch();

        /// <summary>Call when the parts or the input voltage changed.</summary>
        public void Touch()
        {
            m_Cache.Clear();
            if (IsSpawned) foreach (var p in Parts) m_Cache.Add(p);
            m_Dirty = true;
            Changed?.Invoke();
        }

        // ------------------------------------------------------------------ Queries (any side)

        public IReadOnlyList<Part> PartList => m_Cache;

        public Solution Solution
        {
            get
            {
                if (m_Dirty || m_Solution == null)
                {
                    m_Solution = Solver.Solve(m_Cache, Flow.State.Value.Input, Config.loadOhms);
                    m_Dirty = false;
                }
                return m_Solution;
            }
        }

        public bool TryGet(int id, out Part part)
        {
            for (int i = 0; i < m_Cache.Count; i++)
                if (m_Cache[i].Id == id) { part = m_Cache[i]; return true; }
            part = default;
            return false;
        }

        // ------------------------------------------------------------------ Requests from the headsets

        [Rpc(SendTo.Server)]
        public void PlaceRpc(PartType type, byte a, byte b, float value, RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if (!Authorize(sender, type, "place", out int seat)) return;

            var part = new Part { Type = type, A = a, B = b, Owner = (sbyte)seat, Value = CleanValue(type, value) };
            if (Tools.NeedsAdjacent(type)) Grid.Order(ref part.A, ref part.B);

            var error = CircuitRules.CanPlace(m_Cache, type, part.A, part.B);
            if (error != PlaceError.None) { Deny(sender, CircuitRules.Describe(error), "place", type, part.Position); return; }

            part.Id = ++m_NextId;
            Parts.Add(part);
            Touch();
            PushUndo(seat, UndoPlace, part, part);
            Log(sender, "place", part, GameConfig.PartLabel(part));
            Flow.ServerCircuitChanged(Tools.IsElectrical(type));
        }

        [Rpc(SendTo.Server)]
        public void MoveRpc(ushort id, byte a, byte b, RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            int index = IndexOf(id);
            if (index < 0) return;
            var before = Parts[index];
            if (!Authorize(sender, before.Type, "move", out int seat)) return;

            var after = before;
            after.A = a; after.B = b;
            if (Tools.NeedsAdjacent(after.Type)) Grid.Order(ref after.A, ref after.B);
            if (after.A == before.A && after.B == before.B) return;

            var error = CircuitRules.CanPlace(m_Cache, after.Type, after.A, after.B, id);
            if (error != PlaceError.None) { Deny(sender, CircuitRules.Describe(error), "move", after.Type, after.Position); return; }

            Parts[index] = after;
            Touch();
            PushUndo(seat, UndoChange, before, after);
            Log(sender, "move", after, "from " + before.Position + Handover(id, seat));
            Flow.ServerCircuitChanged(Tools.IsElectrical(after.Type));
        }

        [Rpc(SendTo.Server)]
        public void AdjustRpc(ushort id, RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            int index = IndexOf(id);
            if (index < 0) return;
            var before = Parts[index];
            if (!Authorize(sender, before.Type, "adjust", out int seat)) return;

            var after = before;
            if (!Config.Adjust(ref after)) return;
            Parts[index] = after;
            Touch();
            PushUndo(seat, UndoChange, before, after);
            Log(sender, "adjust", after, GameConfig.PartLabel(after) + (after.Type == PartType.Battery && after.Flag ? " flipped" : "") + Handover(id, seat));
            Flow.ServerCircuitChanged(true);
        }

        [Rpc(SendTo.Server)]
        public void RemoveRpc(ushort id, RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            int index = IndexOf(id);
            if (index < 0) return;
            var part = Parts[index];
            if (!Authorize(sender, part.Type, "remove", out int seat, Config.anyoneCanRemove)) return;

            Parts.RemoveAt(index);
            Touch();
            PushUndo(seat, UndoRemove, part, part);
            Log(sender, "remove", part, Handover(id, seat).TrimStart(';'));
            Flow.ServerCircuitChanged(Tools.IsElectrical(part.Type));
        }

        /// <summary>Reverts the last action of the player who presses Undo.</summary>
        [Rpc(SendTo.Server)]
        public void UndoRpc(RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            var session = SessionManager.Instance;
            if (session == null || !session.TryGetParticipant(sender, out var who)) return;
            if (!Flow.CanEdit) { Deny(sender, Flow.State.Value.Paused ? "Paused" : "Not now", "undo", PartType.Wire, ""); return; }

            var stack = m_Undo[who.Seat];
            if (stack.Count == 0) { Deny(sender, "Nothing to undo", "undo", PartType.Wire, ""); return; }
            var entry = stack[stack.Count - 1];
            stack.RemoveAt(stack.Count - 1);

            bool done = false;
            int index = IndexOf(entry.After.Id);
            switch (entry.Kind)
            {
                case UndoPlace:
                    if (index >= 0) { Parts.RemoveAt(index); done = true; }
                    break;
                case UndoRemove:
                    if (CircuitRules.CanPlace(m_Cache, entry.Before.Type, entry.Before.A, entry.Before.B) == PlaceError.None)
                    {
                        var back = entry.Before;
                        back.Id = ++m_NextId;
                        Parts.Add(back);
                        done = true;
                    }
                    break;
                case UndoChange:
                    if (index >= 0 && CircuitRules.CanPlace(m_Cache, entry.Before.Type, entry.Before.A, entry.Before.B, entry.Before.Id) == PlaceError.None)
                    {
                        Parts[index] = entry.Before;
                        done = true;
                    }
                    break;
            }

            if (!done) { Deny(sender, "Can't undo that any more", "undo", entry.Before.Type, entry.Before.Position); return; }
            Touch();
            Log(sender, "undo", entry.Before, entry.Kind == UndoPlace ? "place" : entry.Kind == UndoRemove ? "remove" : "change");
            Flow.ServerCircuitChanged(Tools.IsElectrical(entry.Before.Type));
        }

        // ------------------------------------------------------------------ Pointing

        /// <summary>Sent about 10 times per second, and only while the player points at their board. No hand or head data.</summary>
        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
        public void PointRpc(Vector2 boardPosition, short partId, sbyte node, RpcParams rpcParams = default)
        {
            var session = SessionManager.Instance;
            if (session == null || !session.TryGetParticipant(rpcParams.Receive.SenderClientId, out var who)) return;
            int seat = who.Seat;

            float now = Time.unscaledTime;
            if (!m_Pointing[seat]) { m_Pointing[seat] = true; m_PointStart[seat] = now; }
            m_PointLast[seat] = now;
            if (partId >= 0 && TryGet(partId, out var part))
            {
                m_PointTarget[seat] = Config.ToolName(part.Type) + " " + part.Position;
                m_LastPointedPart[partId] = (seat, now);
            }
            else if (node >= 0) m_PointTarget[seat] = Grid.Name(node);
            else if (string.IsNullOrEmpty(m_PointTarget[seat])) m_PointTarget[seat] = "board";

            PointerRpc((sbyte)seat, boardPosition, partId, node);
        }

        /// <summary>A ping: "look here". Relayed to every board (and the laptop) and logged. Board coordinates only.</summary>
        [Rpc(SendTo.Server)]
        public void PingRpc(Vector2 boardPosition, RpcParams rpcParams = default)
        {
            var session = SessionManager.Instance;
            if (session == null || !session.TryGetParticipant(rpcParams.Receive.SenderClientId, out var who)) return;
            if (!BoardLayout.Inside(boardPosition, 0.02f)) return;
            float now = Time.unscaledTime;
            if (now < m_NextPing[who.Seat]) return;
            m_NextPing[who.Seat] = now + 0.3f;

            // What it lands on, for the log (and the handover rule: acting on a part a teammate pinged counts too).
            string target = "board";
            float best = 0.02f;
            int bestId = -1;
            foreach (var part in PartList)
            {
                float d = part.Type == PartType.Voltmeter
                    ? Vector2.Distance(boardPosition, BoardLayout.MeterBodyPos(part.A, part.B)) - 0.02f
                    : BoardLayout.DistanceToSegment(boardPosition, BoardLayout.NodePos(part.A), BoardLayout.NodePos(part.B));
                if (d >= best) continue;
                best = d;
                target = Config.ToolName(part.Type) + " " + part.Position;
                bestId = part.Id;
            }
            if (bestId >= 0) m_LastPointedPart[bestId] = (who.Seat, now);
            else
            {
                int node = BoardLayout.NearestNode(boardPosition, out float distance);
                if (node >= 0 && distance < Config.snapRadius) target = Grid.Name(node);
            }
            InteractionLog.Instance?.ServerWrite(rpcParams.Receive.SenderClientId, "ping", "", target);
            PingedRpc((sbyte)who.Seat, boardPosition);
        }

        readonly float[] m_NextPing = new float[4];

        [Rpc(SendTo.Everyone)]
        void PingedRpc(sbyte seat, Vector2 boardPosition) => Pinged?.Invoke(seat, boardPosition);

        /// <summary>(seat, board position) of a ping, on every device.</summary>
        public event Action<int, Vector2> Pinged;

        [Rpc(SendTo.Everyone, Delivery = RpcDelivery.Unreliable)]
        void PointerRpc(sbyte seat, Vector2 boardPosition, short partId, sbyte node) =>
            PointerMoved?.Invoke(seat, boardPosition, partId, node);

        void Update()
        {
            if (!IsSpawned || !IsServer) return;
            // One log row per pointing gesture: who, at what (last target), for how long.
            float now = Time.unscaledTime;
            for (int seat = 0; seat < 4; seat++)
            {
                if (!m_Pointing[seat] || now - m_PointLast[seat] < 0.6f) continue;
                m_Pointing[seat] = false;
                float duration = m_PointLast[seat] - m_PointStart[seat];
                if (duration >= 0.3f)
                    InteractionLog.Instance?.ServerWriteAs(GameConfig.SeatCode(seat), "point", "", m_PointTarget[seat],
                        duration.ToString("0.0", CultureInfo.InvariantCulture));
                m_PointTarget[seat] = "";
            }
        }

        // ------------------------------------------------------------------ Host helpers

        /// <summary>Tutorial demo and tests: place without a player.</summary>
        public bool ServerPlace(Part part)
        {
            if (!IsServer) return false;
            if (Tools.NeedsAdjacent(part.Type)) Grid.Order(ref part.A, ref part.B);
            if (CircuitRules.CanPlace(m_Cache, part.Type, part.A, part.B) != PlaceError.None) return false;
            part.Id = ++m_NextId;
            Parts.Add(part);
            Touch();
            return true;
        }

        public void ServerAdjustAt(PartType type, int a, int b)
        {
            int index = IndexAt(type, a, b);
            if (!IsServer || index < 0) return;
            var part = Parts[index];
            if (!Config.Adjust(ref part)) return;
            Parts[index] = part;
            Touch();
        }

        public void ServerRemoveAt(PartType type, int a, int b)
        {
            int index = IndexAt(type, a, b);
            if (!IsServer || index < 0) return;
            Parts.RemoveAt(index);
            Touch();
        }

        public void ServerClear()
        {
            if (!IsServer) return;
            if (Parts.Count > 0) Parts.Clear();
            foreach (var stack in m_Undo) stack.Clear();
            m_LastPointedPart.Clear();
            Touch();
        }

        int IndexOf(int id)
        {
            for (int i = 0; i < Parts.Count; i++) if (Parts[i].Id == id) return i;
            return -1;
        }

        int IndexAt(PartType type, int a, int b)
        {
            for (int i = 0; i < Parts.Count; i++)
                if (Parts[i].Type == type && Parts[i].SameSpot(a, b)) return i;
            return -1;
        }

        float CleanValue(PartType type, float value)
        {
            var allowed = type == PartType.Resistor ? Config.resistorValues : type == PartType.Battery ? Config.batteryValues : null;
            if (allowed == null) return 0f;
            foreach (float v in allowed) if (Mathf.Approximately(v, value)) return v;
            return Config.DefaultValue(type);
        }

        bool Authorize(ulong sender, PartType tool, string action, out int seat, bool anyTool = false)
        {
            seat = -1;
            var session = SessionManager.Instance;
            if (session == null || !session.TryGetParticipant(sender, out var who)) return false;
            seat = who.Seat;

            if (!Flow.CanEdit)
            {
                Deny(sender, Flow.State.Value.Paused ? "Paused" : "Not now", action, tool, "");
                return false;
            }
            if (anyTool || Tools.Has(who.ToolMask, tool)) return true;

            Deny(sender, AskText(tool), action, tool, "");
            return false;
        }

        /// <summary>"Ask Blue for this", or a fallback if nobody holds the tool this round.</summary>
        public string AskText(PartType tool)
        {
            var session = SessionManager.Instance;
            return session != null && session.TryFindHolder(tool, out var holder)
                ? $"Ask {Config.SeatName(holder.Seat)} for this"
                : "Nobody has this tool this round";
        }

        void Deny(ulong client, string message, string action, PartType tool, string position)
        {
            InteractionLog.Instance?.ServerWrite(client, "denied", Config.ToolName(tool), position, action + ": " + message);
            DeniedRpc(message, RpcTarget.Single(client, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void DeniedRpc(string message, RpcParams rpcParams) => Denied?.Invoke(message);

        void PushUndo(int seat, byte kind, Part before, Part after)
        {
            if (seat < 0 || seat >= m_Undo.Length) return;
            var stack = m_Undo[seat];
            stack.Add(new UndoEntry { Kind = kind, Before = before, After = after });
            if (stack.Count > 30) stack.RemoveAt(0);
        }

        /// <summary>";handover_from=P2" if another player pointed at this part a moment ago.</summary>
        string Handover(int partId, int actingSeat)
        {
            if (!m_LastPointedPart.TryGetValue(partId, out var last)) return "";
            if (last.seat == actingSeat || Time.unscaledTime - last.time > Config.handoverSeconds) return "";
            m_LastPointedPart.Remove(partId);
            return ";handover_from=" + GameConfig.SeatCode(last.seat);
        }

        void Log(ulong client, string action, Part part, string value) =>
            InteractionLog.Instance?.ServerWrite(client, action, Config.ToolName(part.Type), part.Position, value);
    }
}
