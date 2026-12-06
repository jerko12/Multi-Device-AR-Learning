using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Netcode;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// Anonymous action log for RQ1, written only on the researcher laptop as CSV.
    /// One row per action: time, player (P1..P4 only), action, tool, board position (grid cells, never room positions), puzzle number.
    /// It never stores names, voice, video or headset account data.
    /// </summary>
    public class InteractionLog : NetworkBehaviour
    {
        [Tooltip("Leave empty to use <persistentDataPath>/Logs")]
        [SerializeField] string folderOverride = "";
        [SerializeField] int recentLinesKept = 14;

        public static InteractionLog Instance { get; private set; }

        public string CurrentFilePath { get; private set; } = "";
        public string Folder => string.IsNullOrWhiteSpace(folderOverride)
            ? Path.Combine(Application.persistentDataPath, "Logs")
            : folderOverride;
        public IReadOnlyList<string> RecentLines => m_Recent;
        public int RowCount { get; private set; }

        const string Header = "utc_time,t_seconds,group,puzzle,player,action,tool,position,value";

        StreamWriter m_Writer;
        float m_StartTime;
        readonly List<string> m_Recent = new List<string>();

        void Awake() => Instance = this;

        public override void OnNetworkSpawn()
        {
            if (IsServer) StartNewFile();
        }

        public override void OnNetworkDespawn() => Close();
        void OnApplicationQuit() => Close();

        /// <summary>Log something a headset knows and the host does not (guide opened, asked for help, ...).</summary>
        public static void Record(string action, string tool = "", string position = "", string value = "")
        {
            var log = Instance;
            if (log == null || !log.IsSpawned) return;
            if (log.IsServer) log.ServerWrite(log.NetworkManager.LocalClientId, action, tool, position, value);
            else log.RecordRpc(action, tool, position, value);
        }

        [Rpc(SendTo.Server)]
        void RecordRpc(string action, string tool, string position, string value, RpcParams rpcParams = default) =>
            ServerWrite(rpcParams.Receive.SenderClientId, Limit(action), Limit(tool), Limit(position), Limit(value));

        static string Limit(string s) => s == null ? "" : s.Length > 80 ? s.Substring(0, 80) : s;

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

        public void ServerWrite(ulong clientId, string action, string tool = "", string position = "", string value = "")
        {
            string code = "R";
            var session = SessionManager.Instance;
            if (NetworkManager != null && clientId != NetworkManager.ServerClientId && session != null && session.TryGetParticipant(clientId, out var p))
                code = p.Code;
            ServerWriteAs(code, action, tool, position, value);
        }

        /// <summary>Write a row for a seat (or "R" for the researcher / the app itself).</summary>
        public void ServerWriteAs(string playerCode, string action, string tool = "", string position = "", string value = "")
        {
            if (!IsServer || m_Writer == null) return;

            var session = SessionManager.Instance;
            var group = session != null ? session.GroupCode.Value.ToString() : "";
            var puzzle = GameFlow.Instance != null ? GameFlow.Instance.PuzzleLabel : "";
            var t = (Time.realtimeSinceStartup - m_StartTime).ToString("0.000", CultureInfo.InvariantCulture);

            m_Writer.WriteLine(string.Join(",",
                DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), t, Csv(group), Csv(puzzle), playerCode,
                Csv(action), Csv(tool), Csv(position), Csv(value)));
            RowCount++;

            m_Recent.Add($"{t}s {playerCode} {action} {tool} {position} {value}".TrimEnd());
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
