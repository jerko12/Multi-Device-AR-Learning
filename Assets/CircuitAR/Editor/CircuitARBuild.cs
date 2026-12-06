using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace CircuitAR.EditorTools
{
    /// <summary>
    /// One-click builds. Menu: CircuitAR / Build.
    ///   Windows  -> Builds/Windows/CircuitCoopAR.exe   the researcher laptop (host, observer view, log)
    ///   Quest    -> Builds/Quest/CircuitCoopAR.apk     the headsets
    /// The same scene goes into both: the app picks its role from the device it runs on.
    /// </summary>
    public static class CircuitARBuild
    {
        const string ScenePath = "Assets/CircuitAR/Scenes/CircuitAR_Main.unity";
        const string ProductName = "Circuit Co-op AR";
        const string CompanyName = "CircuitAR";
        const string AndroidId = "com.circuitar.coop";
        public const string WindowsExe = "Builds/Windows/CircuitCoopAR.exe";
        public const string QuestApk = "Builds/Quest/CircuitCoopAR.apk";

        [MenuItem("CircuitAR/Build/Windows (researcher laptop)", priority = 100)]
        public static void BuildWindowsMenu() => Show(BuildWindows());

        [MenuItem("CircuitAR/Build/Quest (Android APK)", priority = 101)]
        public static void BuildQuestMenu() => Show(BuildQuest());

        [MenuItem("CircuitAR/Build/Both (Quest first, then Windows)", priority = 102)]
        public static void BuildBothMenu()
        {
            // Quest first, so the Editor ends on Windows again and Play mode keeps working as before.
            string quest = BuildQuest();
            Show(quest.StartsWith("OK") ? quest + "\n" + BuildWindows() : quest);
        }

        [MenuItem("CircuitAR/Build/Install APK on connected Quests", priority = 120)]
        public static void InstallMenu() => Show(InstallOnQuests());

        [MenuItem("CircuitAR/Build/Open Builds folder", priority = 121)]
        public static void OpenFolder()
        {
            Directory.CreateDirectory("Builds");
            EditorUtility.RevealInFinder(Path.GetFullPath("Builds"));
        }

        static void Show(string message)
        {
            Debug.Log("[CircuitAR Build] " + message);
            if (!Application.isBatchMode) EditorUtility.DisplayDialog("CircuitAR build", message, "OK");
        }

        // ------------------------------------------------------------------ Builds

        public static string BuildWindows()
        {
            Configure();
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.resizableWindow = true;
            return Build(BuildTarget.StandaloneWindows64, BuildTargetGroup.Standalone, WindowsExe);
        }

        public static string BuildQuest()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
                return "FAILED: Android Build Support is not installed for this Unity version (add it in Unity Hub > Installs > Add modules).";
            // The module can be on disk while this Editor has not loaded it (installed while Unity was open, or a broken install).
            // Unity then "builds" without writing an APK, so check before starting.
            if (!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "UnityEditor.Android.Extensions"))
                return "FAILED: this Editor has not loaded Android Build Support. Close Unity completely and open the project again. " +
                       "If it still fails: Unity Hub > Installs > 6000.6.8f1 > Add modules > Android Build Support (with OpenJDK and SDK & NDK Tools).";
            Configure();
            var android = NamedBuildTarget.Android;
            PlayerSettings.SetApplicationIdentifier(android, AndroidId);
            PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            // Quest 3 headsets on an older system version run Android 12L (API 32).
            if (PlayerSettings.Android.minSdkVersion > AndroidSdkVersions.AndroidApiLevel32)
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32;
            PlayerSettings.Android.forceInternetPermission = true;
            EditorUserBuildSettings.buildAppBundle = false; // a plain .apk to sideload
            return Build(BuildTarget.Android, BuildTargetGroup.Android, QuestApk);
        }

        static void Configure()
        {
            if (!File.Exists(ScenePath)) CircuitARSceneBuilder.Build();
            PlayerSettings.productName = ProductName;
            PlayerSettings.companyName = CompanyName;
            PlayerSettings.runInBackground = true;
            AssetDatabase.SaveAssets();
        }

        static string Build(BuildTarget target, BuildTargetGroup group, string path)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "FAILED: stop Play mode first.";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                target = target,
                targetGroup = group,
                locationPathName = path,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            if (summary.result == BuildResult.Succeeded && !File.Exists(path))
                return $"FAILED: Unity reported success but wrote no file at {path}. Check the Console for errors.";
            if (summary.result == BuildResult.Succeeded)
                return $"OK: {path}  ({summary.totalSize / (1024f * 1024f):0} MB, {summary.totalTime.TotalMinutes:0.0} min)";

            var errors = report.steps.SelectMany(s => s.messages).Where(m => m.type == LogType.Error || m.type == LogType.Exception)
                .Select(m => m.content).Distinct().Take(6);
            return $"FAILED ({summary.result}) {target}:\n" + string.Join("\n", errors);
        }

        // ------------------------------------------------------------------ Install over USB

        /// <summary>Installs the APK on every headset that is connected by USB and has allowed debugging.</summary>
        public static string InstallOnQuests()
        {
            if (!File.Exists(QuestApk)) return "No APK yet. Run CircuitAR > Build > Quest first.";
            string adb = FindAdb();
            if (!Run(adb, "devices", out string listing))
                return "Could not run adb. Is Android Build Support (with SDK tools) installed in Unity Hub?\n" + listing;

            var devices = new List<string>();
            var waiting = new List<string>();
            foreach (var line in listing.Split('\n').Skip(1))
            {
                var parts = line.Trim().Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                if (parts[1] == "device") devices.Add(parts[0]);
                else waiting.Add($"{parts[0]} ({parts[1]})");
            }
            if (devices.Count == 0)
                return "No headset found. Connect it by USB, put it on and choose 'Allow' on the USB debugging question." +
                       (waiting.Count > 0 ? "\nSeen but not ready: " + string.Join(", ", waiting) : "");

            var results = new List<string>();
            foreach (var device in devices)
            {
                bool ok = Run(adb, $"-s {device} install -r \"{Path.GetFullPath(QuestApk)}\"", out string output);
                results.Add($"{device}: {(ok && output.Contains("Success") ? "installed" : "FAILED " + output.Trim())}");
            }
            if (waiting.Count > 0) results.Add("Not ready: " + string.Join(", ", waiting));
            return string.Join("\n", results);
        }

        static string FindAdb()
        {
            // The Android SDK that ships with Unity. Looked up by name so this file also compiles without the Android module.
            try
            {
                var type = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("UnityEditor.Android.AndroidExternalToolsSettings")).FirstOrDefault(t => t != null);
                var sdk = type?.GetProperty("sdkRootPath")?.GetValue(null) as string;
                if (!string.IsNullOrEmpty(sdk))
                {
                    string candidate = Path.Combine(sdk, "platform-tools", Application.platform == RuntimePlatform.WindowsEditor ? "adb.exe" : "adb");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch (Exception) { }
            return "adb";
        }

        static bool Run(string file, string arguments, out string output)
        {
            try
            {
                var info = new ProcessStartInfo(file, arguments)
                {
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                };
                using (var process = Process.Start(info))
                {
                    output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                    process.WaitForExit(120000);
                    return process.ExitCode == 0;
                }
            }
            catch (Exception e)
            {
                output = e.Message;
                return false;
            }
        }
    }
}
