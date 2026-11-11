using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using CircuitAR.Session;
using Unity.Netcode;
using UnityEngine;

namespace CircuitAR.Logging
{
    /// <summary>
    /// "Who did what" log for RQ1. Written only on the researcher laptop as CSV.
    /// Contains anonymous codes only (group code + P1..P4), never names.
    /// Students call <see cref="Record"/>; the event is sent to the server, which stamps it with the sender's seat.
    /// </summary>
    public class InteractionLog : NetworkBehaviour
    {
        [Tooltip("Leave empty to use <persistentDataPath>/Logs")]
        [SerializeField] string folderOverride = "";
        [SerializeField] int recentLinesKept = 12;

        public static InteractionLog Instance { get; private set; }

        public string CurrentFilePath { get; private set; } = "";
        public string Folder => string.IsNullOrWhiteSpace(folderOverride)
            ? Path.Combine(Application.persistentDataPath, "Logs")
            : folderOverride;
        public IReadOnlyList<string> RecentLines => m_Recent;
        public int RowCount { get; private set; }

        const string Header = "utc_time,t_seconds,group,participant,seat,tools,event,target,value";

        StreamWriter m_Writer;
        float m_StartTime;
        readonly List<string> m_Recent = new();

        void Awake() => Instance = this;

        public override void OnNetworkSpawn()
        {
            if (IsServer) StartNewFile();
        }

        public override void OnNetworkDespawn() => Close();
        void OnApplicationQuit() => Close();

        /// <summary>Log an action from anywhere (student or researcher).</summary>
        public static void Record(string evt, string target = "", string value = "")
        {
            var log = Instance;
            if (log == null || !log.IsSpawned) return;
            if (log.IsServer) log.ServerWrite(log.NetworkManager.LocalClientId, evt, target, value);
            else log.RecordRpc(evt, target, value);
        }

        [Rpc(SendTo.Server)]
        void RecordRpc(string evt, string target, string value, RpcParams rpcParams = default) =>
            ServerWrite(rpcParams.Receive.SenderClientId, evt, target, value);

        public void StartNewFile()
        {
            if (!IsServer) return;
            Close();
            Directory.CreateDirectory(Folder);
            var group = SessionManager.Instance != null ? SessionManager.Instance.GroupCode.Value.ToString() : "G";
            CurrentFilePath = Path.Combine(Folder, $"{Sanitize(group)}_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            m_Writer = new StreamWriter(CurrentFilePath, false, new UTF8Encoding(false)) { AutoFlush = true };
            m_Writer.WriteLine(Header);
            m_StartTime = Time.realtimeSinceStartup;
            RowCount = 0;
            m_Recent.Clear();
            ServerWrite(NetworkManager.ServerClientId, "log_start");
            Debug.Log($"[InteractionLog] Writing to {CurrentFilePath}");
        }

        public void ServerWrite(ulong clientId, string evt, string target = "", string value = "")
        {
            if (!IsServer || m_Writer == null) return;

            string code = "R", seat = "", tools = "";
            var session = SessionManager.Instance;
            if (clientId != NetworkManager.ServerClientId && session != null && session.TryGetParticipant(clientId, out var p))
            {
                code = p.Code;
                seat = p.Seat.ToString(CultureInfo.InvariantCulture);
                tools = session.Content != null ? session.Content.ToolNames(p.ToolMask, "|") : p.ToolMask.ToString();
            }
            var group = session != null ? session.GroupCode.Value.ToString() : "";
            var t = (Time.realtimeSinceStartup - m_StartTime).ToString("0.000", CultureInfo.InvariantCulture);

            var line = string.Join(",",
                DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), t, Csv(group), code, seat,
                Csv(tools), Csv(evt), Csv(target), Csv(value));
            m_Writer.WriteLine(line);
            RowCount++;

            m_Recent.Add($"{t}s {code} {evt} {target} {value}".TrimEnd());
            if (m_Recent.Count > recentLinesKept) m_Recent.RemoveAt(0);
        }

        void Close()
        {
            if (m_Writer == null) return;
            m_Writer.Flush();
            m_Writer.Dispose();
            m_Writer = null;
        }

        static string Csv(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
        }

        static string Sanitize(string s)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return string.IsNullOrWhiteSpace(s) ? "G" : s;
        }
    }
}
