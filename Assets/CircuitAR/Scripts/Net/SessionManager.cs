using System;
using System.Collections.Generic;
using System.Text;
using CircuitAR.Networking;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CircuitAR
{
    public partial struct Part : INetworkSerializable, IEquatable<Part>
    {
        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Id);
            s.SerializeValue(ref Type);
            s.SerializeValue(ref A);
            s.SerializeValue(ref B);
            s.SerializeValue(ref Value);
            s.SerializeValue(ref Flag);
            s.SerializeValue(ref Owner);
        }

        public bool Equals(Part o) =>
            Id == o.Id && Type == o.Type && A == o.A && B == o.B && Value.Equals(o.Value) && Flag == o.Flag && Owner == o.Owner;
    }

    public struct ParticipantInfo : INetworkSerializable, IEquatable<ParticipantInfo>
    {
        public ulong ClientId;
        /// <summary>0..3: decides the colour and the anonymous code P1..P4.</summary>
        public sbyte Seat;
        /// <summary>Bit per <see cref="PartType"/> the player holds this round.</summary>
        public byte ToolMask;
        /// <summary>The player has pinned their board. Only this yes/no is sent, never where the board stands.</summary>
        public bool Pinned;

        public string Code => GameConfig.SeatCode(Seat);

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref ClientId);
            s.SerializeValue(ref Seat);
            s.SerializeValue(ref ToolMask);
            s.SerializeValue(ref Pinned);
        }

        public bool Equals(ParticipantInfo o) => ClientId == o.ClientId && Seat == o.Seat && ToolMask == o.ToolMask && Pinned == o.Pinned;
    }

    /// <summary>
    /// Host-decided list of who is in the session: seat (colour + anonymous code) and the tools dealt this round.
    /// </summary>
    public class SessionManager : NetworkBehaviour
    {
        public static SessionManager Instance { get; private set; }

        [SerializeField] GameConfig config;

        public NetworkList<ParticipantInfo> Participants;
        public NetworkVariable<FixedString32Bytes> GroupCode = new NetworkVariable<FixedString32Bytes>("G01");

        public GameConfig Config => GameConfig.OrDefault(config);

        /// <summary>Fires everywhere when participants, tools or the group code change.</summary>
        public event Action Changed;
        /// <summary>Host only: someone joined or left.</summary>
        public event Action ServerRosterChanged;

        readonly int[,] m_History = new int[SessionBootstrap.MaxStudents, Tools.Count];
        readonly System.Random m_Rng = new System.Random();

        void Awake()
        {
            Instance = this;
            Participants = new NetworkList<ParticipantInfo>();
        }

        public override void OnNetworkSpawn()
        {
            Participants.OnListChanged += OnListChanged;
            GroupCode.OnValueChanged += OnGroupChanged;
            if (IsServer)
            {
                NetworkManager.OnClientConnectedCallback += OnClientConnected;
                NetworkManager.OnClientDisconnectCallback += OnClientDisconnected;
            }
            Changed?.Invoke();
        }

        public override void OnNetworkDespawn()
        {
            Participants.OnListChanged -= OnListChanged;
            GroupCode.OnValueChanged -= OnGroupChanged;
            if (NetworkManager != null)
            {
                NetworkManager.OnClientConnectedCallback -= OnClientConnected;
                NetworkManager.OnClientDisconnectCallback -= OnClientDisconnected;
            }
            Changed?.Invoke();
        }

        void OnListChanged(NetworkListEvent<ParticipantInfo> _) => Changed?.Invoke();
        void OnGroupChanged(FixedString32Bytes _, FixedString32Bytes __) => Changed?.Invoke();

        // ------------------------------------------------------------------ Queries (any side)

        public bool TryGetParticipant(ulong clientId, out ParticipantInfo info)
        {
            if (IsSpawned)
                foreach (var p in Participants)
                    if (p.ClientId == clientId) { info = p; return true; }
            info = new ParticipantInfo { Seat = -1 };
            return false;
        }

        public bool TryGetSeat(int seat, out ParticipantInfo info)
        {
            if (IsSpawned)
                foreach (var p in Participants)
                    if (p.Seat == seat) { info = p; return true; }
            info = new ParticipantInfo { Seat = -1 };
            return false;
        }

        public bool TryGetLocal(out ParticipantInfo info)
        {
            info = new ParticipantInfo { Seat = -1 };
            return IsSpawned && !IsServer && TryGetParticipant(NetworkManager.LocalClientId, out info);
        }

        public int LocalSeat => TryGetLocal(out var me) ? me.Seat : -1;
        public int LocalToolMask => TryGetLocal(out var me) ? me.ToolMask : 0;

        public bool TryFindHolder(PartType tool, out ParticipantInfo holder)
        {
            if (IsSpawned)
                foreach (var p in Participants)
                    if (Tools.Has(p.ToolMask, tool)) { holder = p; return true; }
            holder = new ParticipantInfo { Seat = -1 };
            return false;
        }

        public int SeatMask
        {
            get
            {
                int mask = 0;
                if (IsSpawned) foreach (var p in Participants) mask |= 1 << p.Seat;
                return mask;
            }
        }

        // ------------------------------------------------------------------ Host

        void OnClientConnected(ulong clientId)
        {
            if (clientId == NetworkManager.ServerClientId) return;
            int seat = FindFreeSeat();
            if (seat < 0)
            {
                NetworkManager.DisconnectClient(clientId, "Session is full (4 students).");
                return;
            }
            Participants.Add(new ParticipantInfo { ClientId = clientId, Seat = (sbyte)seat });
            InteractionLog.Instance?.ServerWrite(clientId, "join");
            ServerRosterChanged?.Invoke();
        }

        void OnClientDisconnected(ulong clientId)
        {
            for (int i = 0; i < Participants.Count; i++)
            {
                if (Participants[i].ClientId != clientId) continue;
                InteractionLog.Instance?.ServerWrite(clientId, "leave");
                Participants.RemoveAt(i);
                ServerRosterChanged?.Invoke();
                return;
            }
        }

        int FindFreeSeat()
        {
            for (int seat = 0; seat < SessionBootstrap.MaxStudents; seat++)
            {
                bool taken = false;
                foreach (var p in Participants) taken |= p.Seat == seat;
                if (!taken) return seat;
            }
            return -1;
        }

        /// <summary>Deals the tools for a new round. Returns a summary for the log, e.g. "P1=Wires|Voltmeter;P2=Battery cells".</summary>
        public string ServerDeal(int neededMask, int extraMask)
        {
            if (!IsServer || Participants.Count == 0) return "";

            // Players in seat order.
            var order = new List<int>();
            for (int seat = 0; seat < SessionBootstrap.MaxStudents; seat++)
                for (int i = 0; i < Participants.Count; i++)
                    if (Participants[i].Seat == seat) order.Add(i);

            var previous = new int[order.Count];
            var history = new int[order.Count, Tools.Count];
            for (int k = 0; k < order.Count; k++)
            {
                var p = Participants[order[k]];
                previous[k] = p.ToolMask;
                for (int t = 0; t < Tools.Count; t++) history[k, t] = m_History[p.Seat, t];
            }

            var deal = Dealer.Deal(order.Count, neededMask, extraMask, m_Rng, previous, history);
            var summary = new StringBuilder();
            for (int k = 0; k < order.Count; k++)
            {
                var p = Participants[order[k]];
                p.ToolMask = (byte)deal[k];
                Participants[order[k]] = p;
                for (int t = 0; t < Tools.Count; t++)
                    if ((deal[k] & (1 << t)) != 0) m_History[p.Seat, t]++;
                if (summary.Length > 0) summary.Append(';');
                summary.Append(p.Code).Append('=').Append(Config.ToolList(deal[k], "|"));
            }
            return summary.ToString();
        }

        public void ServerSetAllMasks(int mask)
        {
            if (!IsServer) return;
            for (int i = 0; i < Participants.Count; i++)
            {
                var p = Participants[i];
                if (p.ToolMask == mask) continue;
                p.ToolMask = (byte)mask;
                Participants[i] = p;
            }
        }

        public void SetGroupCode(string code)
        {
            if (!IsServer || string.IsNullOrWhiteSpace(code)) return;
            GroupCode.Value = new FixedString32Bytes(code.Trim().Length > 20 ? code.Trim().Substring(0, 20) : code.Trim());
        }

        [Rpc(SendTo.Server)]
        public void ReportPinnedRpc(bool pinned, RpcParams rpcParams = default)
        {
            var sender = rpcParams.Receive.SenderClientId;
            for (int i = 0; i < Participants.Count; i++)
            {
                if (Participants[i].ClientId != sender) continue;
                var p = Participants[i];
                if (p.Pinned == pinned) return;
                p.Pinned = pinned;
                Participants[i] = p;
                InteractionLog.Instance?.ServerWrite(sender, pinned ? "board_pinned" : "board_unpinned");
            }
        }
    }
}
