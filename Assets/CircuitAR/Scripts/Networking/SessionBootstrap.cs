using System;
using System.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace CircuitAR.Networking
{
    public enum AppRole
    {
        /// <summary>Android (Quest) = Student, everything else (Windows laptop / Editor) = Researcher.</summary>
        Auto,
        /// <summary>Server only: hosts the session, observer view, writes the logs. Has no avatar.</summary>
        Researcher,
        /// <summary>Client: a headset wearer.</summary>
        Student,
    }

    /// <summary>
    /// Entry point: decides whether this device is the researcher (server) or a student (client),
    /// switches the matching scene objects on, and starts / keeps the local-network connection alive.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    [RequireComponent(typeof(LanDiscovery))]
    public class SessionBootstrap : MonoBehaviour
    {
        public const int MaxStudents = 4;

        [SerializeField] AppRole role = AppRole.Auto;
        [SerializeField] ushort port = 7777;
        [Tooltip("Used if discovery finds nothing. 192.168.137.1 is the laptop's address when it runs Windows Mobile Hotspot.")]
        [SerializeField] string fallbackHostAddress = "192.168.137.1";
        [SerializeField] float fallbackAfterSeconds = 8f;
        [SerializeField] float reconnectDelay = 2f;
        [SerializeField] bool autoStart = true;

        [Header("Role specific objects")]
        [SerializeField] GameObject[] researcherOnly = Array.Empty<GameObject>();
        [SerializeField] GameObject[] studentOnly = Array.Empty<GameObject>();

        public static SessionBootstrap Instance { get; private set; }
        public AppRole ResolvedRole { get; private set; }
        public string Status { get; private set; } = "Starting";
        public string HostAddress { get; private set; } = "";
        public ushort Port => port;
        public bool IsConnected => m_Net != null && m_Net.IsConnectedClient;

        NetworkManager m_Net;
        UnityTransport m_Transport;
        LanDiscovery m_Discovery;
        Coroutine m_ClientRoutine;
        bool m_Quitting;

        void Awake()
        {
            Instance = this;
            m_Net = GetComponent<NetworkManager>() ?? FindAnyObjectByType<NetworkManager>();
            m_Transport = m_Net.GetComponent<UnityTransport>();
            m_Discovery = GetComponent<LanDiscovery>();

            ResolvedRole = ResolveRole();
            foreach (var go in researcherOnly) if (go) go.SetActive(ResolvedRole == AppRole.Researcher);
            foreach (var go in studentOnly) if (go) go.SetActive(ResolvedRole == AppRole.Student);
            Debug.Log($"[Session] Running as {ResolvedRole}");
            if (ResolvedRole == AppRole.Researcher) StopXR();
        }

        /// <summary>The laptop is a flat-screen observer: never start rendering to a headset that happens to be plugged in.</summary>
        static void StopXR()
        {
            var settings = UnityEngine.XR.Management.XRGeneralSettings.Instance;
            var manager = settings != null ? settings.Manager : null;
            if (manager == null || !manager.isInitializationComplete || manager.activeLoader == null) return;
            manager.StopSubsystems();
            manager.DeinitializeLoader();
            Debug.Log("[Session] XR switched off on the researcher device");
        }

        void Start()
        {
            m_Net.ConnectionApprovalCallback = ApproveConnection;
            m_Net.OnClientDisconnectCallback += OnClientDisconnect;
            m_Net.OnClientConnectedCallback += OnClientConnected;
            if (autoStart) StartSession();
        }

        AppRole ResolveRole()
        {
            // Command line override for standalone builds: -role student | -role researcher
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i].Equals("-role", StringComparison.OrdinalIgnoreCase) &&
                    Enum.TryParse(args[i + 1], true, out AppRole parsed) && parsed != AppRole.Auto)
                    return parsed;

            if (role != AppRole.Auto) return role;

#if UNITY_EDITOR
            // Multiplayer Play Mode virtual players run from Library/VP/... : treat those as students for local testing.
            if (Application.dataPath.Replace('\\', '/').Contains("/Library/VP/")) return AppRole.Student;
#endif
            return Application.platform == RuntimePlatform.Android ? AppRole.Student : AppRole.Researcher;
        }

        public void StartSession()
        {
            if (ResolvedRole == AppRole.Researcher) StartResearcherServer();
            else StartStudentClient();
        }

        // ---------------- Researcher (server) ----------------

        void StartResearcherServer()
        {
            m_Transport.SetConnectionData("0.0.0.0", port, "0.0.0.0");
            if (!m_Net.StartServer())
            {
                Status = $"Could not start server on port {port}";
                Debug.LogError("[Session] " + Status);
                return;
            }
            // Clients already have this scene open: let them keep it instead of reloading it on join.
            m_Net.SceneManager?.SetClientSynchronizationMode(UnityEngine.SceneManagement.LoadSceneMode.Additive);
            m_Discovery.StartAdvertising(port);
            HostAddress = "this laptop";
            Status = $"Hosting on port {port}";
        }

        void ApproveConnection(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            // ConnectedClientsIds on a dedicated server only holds students.
            int students = m_Net.ConnectedClientsIds.Count;
            response.Approved = students < MaxStudents;
            response.CreatePlayerObject = false; // no avatars: no head or hand data is ever sent
            if (!response.Approved) response.Reason = "Session is full (4 students).";
        }

        // ---------------- Student (client) ----------------

        void StartStudentClient()
        {
            if (m_ClientRoutine != null) StopCoroutine(m_ClientRoutine);
            m_ClientRoutine = StartCoroutine(FindAndConnect());
        }

        IEnumerator FindAndConnect()
        {
            while (m_Net.ShutdownInProgress) yield return null;

            string foundIp = null;
            ushort foundPort = port;
            void OnFound(string ip, ushort p) { foundIp ??= ip; foundPort = p; }

            m_Discovery.HostFound += OnFound;
            m_Discovery.StartSearching();
            var own = LanDiscovery.LocalAddress();
            string me = own != null ? $" (this headset: {own})" : " (this headset has no Wi-Fi address)";
            Status = "Looking for the researcher laptop..." + me;

            float giveUpAt = Time.unscaledTime + fallbackAfterSeconds;
            while (foundIp == null && Time.unscaledTime < giveUpAt) yield return null;

            m_Discovery.HostFound -= OnFound;
            m_Discovery.Stop();

            var address = foundIp ?? fallbackHostAddress;
            HostAddress = address;
            Status = foundIp != null
                ? $"Connecting to {address}..."
                : $"No laptop answered{me}. Same Wi-Fi? Firewall allows the app? Trying the hotspot address {address}...";

            m_Transport.SetConnectionData(address, foundIp != null ? foundPort : port);
            if (!m_Net.StartClient())
            {
                Status = "Could not start client, retrying...";
                yield return new WaitForSecondsRealtime(reconnectDelay);
                StartStudentClient();
            }
            m_ClientRoutine = null;
        }

        void OnClientConnected(ulong clientId)
        {
            if (ResolvedRole == AppRole.Student && clientId == m_Net.LocalClientId)
                Status = $"Connected to {HostAddress}";
        }

        void OnClientDisconnect(ulong clientId)
        {
            if (m_Quitting || ResolvedRole != AppRole.Student) return;
            if (clientId != m_Net.LocalClientId && m_Net.IsConnectedClient) return; // someone else left

            var reason = string.IsNullOrEmpty(m_Net.DisconnectReason) ? "connection lost" : m_Net.DisconnectReason;
            Status = $"Disconnected ({reason}). Reconnecting...";
            StartCoroutine(ReconnectAfterDelay());
        }

        IEnumerator ReconnectAfterDelay()
        {
            if (m_Net.IsListening) m_Net.Shutdown();
            yield return new WaitForSecondsRealtime(reconnectDelay);
            StartStudentClient();
        }

        void OnApplicationQuit() => m_Quitting = true;

        void OnDestroy()
        {
            if (m_Net == null) return;
            m_Net.OnClientDisconnectCallback -= OnClientDisconnect;
            m_Net.OnClientConnectedCallback -= OnClientConnected;
        }
    }
}
