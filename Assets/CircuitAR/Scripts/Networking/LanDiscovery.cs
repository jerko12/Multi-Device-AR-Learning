using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace CircuitAR.Networking
{
    /// <summary>
    /// Finds the researcher laptop on the local network (e.g. a Windows Mobile Hotspot) without any cloud service.
    ///
    /// Protocol (request/reply, so Android never has to *receive* broadcasts, which needs a multicast lock):
    ///   student  --broadcast-->  "CIRCUITAR_DISCOVER_V1"                 to UDP discoveryPort
    ///   laptop   --unicast---->  "CIRCUITAR_HOST_V1|&lt;gamePort&gt;"    back to the sender
    /// The student then connects with Netcode to the sender's IP.
    /// </summary>
    public class LanDiscovery : MonoBehaviour
    {
        public const string RequestMessage = "CIRCUITAR_DISCOVER_V1";
        public const string ResponsePrefix = "CIRCUITAR_HOST_V1";

        [SerializeField] int discoveryPort = 47777;
        [SerializeField] float broadcastInterval = 1f;
        [Tooltip("Extra subnet broadcast addresses to try. 192.168.137.255 is the default Windows Mobile Hotspot subnet.")]
        [SerializeField] string[] extraBroadcastAddresses = { "192.168.137.255" };

        /// <summary>Raised on the main thread with (hostIp, gamePort).</summary>
        public event Action<string, ushort> HostFound;

        public bool IsRunning => m_Running;
        public bool IsAdvertising => m_Running && m_IsServer;

        /// <summary>Laptop: how many discovery requests arrived, and from where. Stays 0 if a firewall blocks this app.</summary>
        public int RequestsReceived => m_Requests;
        public string LastRequestFrom { get; private set; } = "";

        UdpClient m_Udp;
        Thread m_Thread;
        volatile bool m_Running;
        bool m_IsServer;
        ushort m_GamePort;
        float m_NextBroadcast;
        volatile int m_Requests;
        volatile string m_LastFrom = "";
        readonly ConcurrentQueue<(string ip, ushort port)> m_Found = new();

        public void StartAdvertising(ushort gamePort)
        {
            Stop();
            m_IsServer = true;
            m_GamePort = gamePort;
            try
            {
                m_Udp = new UdpClient();
                m_Udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                m_Udp.Client.Bind(new IPEndPoint(IPAddress.Any, discoveryPort));
                StartThread();
                Debug.Log($"[LanDiscovery] Advertising game port {gamePort} on UDP {discoveryPort}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[LanDiscovery] Could not open discovery port {discoveryPort}: {e.Message}");
                Stop();
            }
        }

        public void StartSearching()
        {
            Stop();
            m_IsServer = false;
            try
            {
                m_Udp = new UdpClient(0) { EnableBroadcast = true };
                m_NextBroadcast = 0f;
                StartThread();
                Debug.Log("[LanDiscovery] Searching for researcher host...");
            }
            catch (Exception e)
            {
                Debug.LogError($"[LanDiscovery] Could not open search socket: {e.Message}");
                Stop();
            }
        }

        public void Stop()
        {
            m_Running = false;
            try { m_Udp?.Close(); } catch { /* ignored */ }
            m_Udp = null;
            m_Thread = null;
        }

        void StartThread()
        {
            m_Running = true;
            var udp = m_Udp;
            var isServer = m_IsServer;
            m_Thread = new Thread(() => ReceiveLoop(udp, isServer)) { IsBackground = true, Name = "CircuitAR LAN Discovery" };
            m_Thread.Start();
        }

        void ReceiveLoop(UdpClient udp, bool isServer)
        {
            while (m_Running && udp == m_Udp)
            {
                try
                {
                    var remote = new IPEndPoint(IPAddress.Any, 0);
                    var data = udp.Receive(ref remote);
                    var msg = Encoding.UTF8.GetString(data);

                    if (isServer && msg == RequestMessage)
                    {
                        m_Requests++;
                        m_LastFrom = remote.Address.ToString();
                        var reply = Encoding.UTF8.GetBytes($"{ResponsePrefix}|{m_GamePort}");
                        udp.Send(reply, reply.Length, remote);
                    }
                    else if (!isServer && msg.StartsWith(ResponsePrefix, StringComparison.Ordinal))
                    {
                        var parts = msg.Split('|');
                        if (parts.Length >= 2 && ushort.TryParse(parts[1], out var port))
                            m_Found.Enqueue((remote.Address.ToString(), port));
                    }
                }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { if (!m_Running) break; }
            }
        }

        void Update()
        {
            if (!m_Running) return;

            if (!m_IsServer && Time.unscaledTime >= m_NextBroadcast)
            {
                m_NextBroadcast = Time.unscaledTime + broadcastInterval;
                SendDiscoveryRequest();
            }

            if (m_IsServer) LastRequestFrom = m_LastFrom;
            while (m_Found.TryDequeue(out var host))
                HostFound?.Invoke(host.ip, host.port);
        }

        void SendDiscoveryRequest()
        {
            var bytes = Encoding.UTF8.GetBytes(RequestMessage);
            TrySend(bytes, IPAddress.Broadcast);
            // Also the broadcast address of this device's own Wi-Fi subnet (assumes /24, as home routers and hotspots use).
            var own = LocalAddress();
            if (own != null)
            {
                var b = own.GetAddressBytes();
                b[3] = 255;
                TrySend(bytes, new IPAddress(b));
            }
            foreach (var address in extraBroadcastAddresses)
                if (IPAddress.TryParse(address, out var ip))
                    TrySend(bytes, ip);
        }

        void TrySend(byte[] bytes, IPAddress address)
        {
            try { m_Udp?.Send(bytes, bytes.Length, new IPEndPoint(address, discoveryPort)); }
            catch (Exception e) { Debug.LogWarning($"[LanDiscovery] Send to {address} failed: {e.Message}"); }
        }

        /// <summary>
        /// This device's address on the local network, or null. "Connecting" a UDP socket sends nothing;
        /// it only makes the system pick the interface it would use.
        /// </summary>
        public static IPAddress LocalAddress()
        {
            try
            {
                using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                probe.Connect(new IPEndPoint(IPAddress.Parse("10.255.255.255"), 9));
                var address = (probe.LocalEndPoint as IPEndPoint)?.Address;
                return address == null || IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) ? null : address;
            }
            catch (Exception) { return null; }
        }

        void OnDestroy() => Stop();
        void OnApplicationQuit() => Stop();
    }
}
