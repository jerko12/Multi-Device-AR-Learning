using System;
using CircuitAR.Grid;
using CircuitAR.Logging;
using CircuitAR.Networking;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CircuitAR.Session
{
    public struct ParticipantInfo : INetworkSerializable, IEquatable<ParticipantInfo>
    {
        public ulong ClientId;
        /// <summary>0..3, decides the colour and the anonymous code P1..P4.</summary>
        public int Seat;
        /// <summary>Bit i set = holds CircuitARContent.tools[i].</summary>
        public int ToolMask;
        public bool Calibrated;

        public string Code => SessionManager.ParticipantCode(Seat);
        public Color Color => SessionManager.SeatColor(Seat);

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref ClientId);
            s.SerializeValue(ref Seat);
            s.SerializeValue(ref ToolMask);
            s.SerializeValue(ref Calibrated);
        }

        public bool Equals(ParticipantInfo o) =>
            ClientId == o.ClientId && Seat == o.Seat && ToolMask == o.ToolMask && Calibrated == o.Calibrated;
    }

    /// <summary>
    /// Server-authoritative list of who is in the session: seat (colour + anonymous code), tools and calibration state.
    /// Tools are dealt from the ToolSetup asset in CircuitARContent.
    /// </summary>
    public class SessionManager : NetworkBehaviour
    {
        /// <summary>Okabe-Ito colours: distinguishable with common colour-vision deficiencies.</summary>
        public static readonly Color[] SeatColors =
        {
            new(0.902f, 0.624f, 0.000f), // orange
            new(0.337f, 0.706f, 0.914f), // sky blue
            new(0.000f, 0.620f, 0.451f), // bluish green
            new(0.800f, 0.475f, 0.655f), // reddish purple
        };

        public static Color SeatColor(int seat) => seat >= 0 && seat < SeatColors.Length ? SeatColors[seat] : Color.gray;
        public static string ParticipantCode(int seat) => seat >= 0 ? $"P{seat + 1}" : "R";

        public static SessionManager Instance { get; private set; }

        [SerializeField] CircuitARContent content;
        [Tooltip("Re-deal tools automatically whenever someone joins or leaves. Turned off when the researcher sets tools manually.")]
        [SerializeField] bool autoAssignTools = true;

        public NetworkList<ParticipantInfo> Participants;
        public NetworkVariable<FixedString32Bytes> GroupCode = new("G01");

        public CircuitARContent Content => content;
        public bool AutoAssignTools => autoAssignTools;

        /// <summary>Fires on every client and the server when participants or the group code change.</summary>
        public event Action Changed;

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
        }

        void OnListChanged(NetworkListEvent<ParticipantInfo> _) => Changed?.Invoke();
        void OnGroupChanged(FixedString32Bytes _, FixedString32Bytes __) => Changed?.Invoke();

        // ---------------- Queries (any side) ----------------

        public bool TryGetParticipant(ulong clientId, out ParticipantInfo info)
        {
            foreach (var p in Participants)
                if (p.ClientId == clientId) { info = p; return true; }
            info = default;
            info.Seat = -1;
            return false;
        }

        public bool TryGetLocal(out ParticipantInfo info) => TryGetParticipant(NetworkManager.LocalClientId, out info);

        public int ToolMaskOf(ulong clientId) => TryGetParticipant(clientId, out var p) ? p.ToolMask : 0;

        public string ToolNames(int mask) => content != null ? content.ToolNames(mask) : mask.ToString();

        /// <summary>Who currently holds a tool that owns this tile (for "ask P3" messages).</summary>
        public bool TryFindHolder(TileDefinition tile, out ParticipantInfo holder)
        {
            foreach (var p in Participants)
                if (content != null && content.MaskOwns(p.ToolMask, tile)) { holder = p; return true; }
            holder = default;
            holder.Seat = -1;
            return false;
        }

        public bool TryFindHolder(ToolAbility ability, out ParticipantInfo holder)
        {
            foreach (var p in Participants)
                if (content != null && content.MaskHas(p.ToolMask, ability)) { holder = p; return true; }
            holder = default;
            holder.Seat = -1;
            return false;
        }

        // ---------------- Server ----------------

        void OnClientConnected(ulong clientId)
        {
            if (clientId == NetworkManager.ServerClientId) return;
            int seat = FindFreeSeat();
            if (seat < 0)
            {
                NetworkManager.DisconnectClient(clientId, "Session is full (4 students).");
                return;
            }
            Participants.Add(new ParticipantInfo { ClientId = clientId, Seat = seat });
            if (autoAssignTools) AssignDefaultTools();
            InteractionLog.Instance?.ServerWrite(clientId, "join");
        }

        void OnClientDisconnected(ulong clientId)
        {
            for (int i = 0; i < Participants.Count; i++)
            {
                if (Participants[i].ClientId != clientId) continue;
                InteractionLog.Instance?.ServerWrite(clientId, "leave");
                Participants.RemoveAt(i);
                if (autoAssignTools) AssignDefaultTools();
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

        /// <summary>Deals tools from the ToolSetup asset, by seat order, for the current group size.</summary>
        public void AssignDefaultTools()
        {
            if (!IsServer || content == null || content.toolSetup == null) return;
            int n = Participants.Count;
            int rank = 0;
            for (int seat = 0; seat < SessionBootstrap.MaxStudents; seat++)
            {
                for (int i = 0; i < Participants.Count; i++)
                {
                    if (Participants[i].Seat != seat) continue;
                    int mask = 0;
                    foreach (var tool in content.toolSetup.ToolsFor(n, rank))
                    {
                        int idx = content.ToolIndex(tool);
                        if (idx >= 0) mask |= 1 << idx;
                    }
                    rank++;
                    var p = Participants[i];
                    if (p.ToolMask == mask) continue;
                    p.ToolMask = mask;
                    Participants[i] = p;
                    InteractionLog.Instance?.ServerWrite(p.ClientId, "tools_assigned", "", content.ToolNames(mask, "|"));
                }
            }
        }

        /// <summary>Researcher override from the observer panel. Disables auto re-dealing.</summary>
        public void SetToolMask(ulong clientId, int mask)
        {
            if (!IsServer) return;
            autoAssignTools = false;
            for (int i = 0; i < Participants.Count; i++)
            {
                if (Participants[i].ClientId != clientId) continue;
                var p = Participants[i];
                p.ToolMask = mask;
                Participants[i] = p;
                InteractionLog.Instance?.ServerWrite(clientId, "tools_set_by_researcher", "", ToolNames(mask));
            }
        }

        public void SetAutoAssign(bool value)
        {
            if (!IsServer) return;
            autoAssignTools = value;
            if (value) AssignDefaultTools();
        }

        public void SetGroupCode(string code)
        {
            if (!IsServer || string.IsNullOrWhiteSpace(code)) return;
            GroupCode.Value = new FixedString32Bytes(code.Trim());
        }

        [Rpc(SendTo.Server)]
        public void ReportCalibrationRpc(bool calibrated, float measuredDistance, RpcParams rpcParams = default)
        {
            var sender = rpcParams.Receive.SenderClientId;
            bool changed = false;
            for (int i = 0; i < Participants.Count; i++)
            {
                if (Participants[i].ClientId != sender) continue;
                var p = Participants[i];
                changed = p.Calibrated != calibrated;
                p.Calibrated = calibrated;
                Participants[i] = p;
            }
            if (!changed) return; // e.g. the initial "not calibrated yet" report on join
            InteractionLog.Instance?.ServerWrite(sender, calibrated ? "calibrated" : "calibration_lost", "table",
                measuredDistance.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
