using System.IO;
using System.Xml;
using UnityEditor.Android;
using UnityEngine;

namespace CircuitAR.EditorTools
{
    /// <summary>
    /// Keeps the APK in line with the ethics application: no microphone, room scan, anchors, colocation, Bluetooth or billing.
    /// The VR template's packages (Vivox voice, Purchasing) and unused Meta OpenXR features (scene, anchors, colocation)
    /// add these permissions. The app never uses them, so they are removed from the merged manifest.
    /// Kept: network (LAN session), hand tracking, OpenXR and boundary visibility.
    /// Check a build with:  aapt dump permissions Builds/Quest/CircuitCoopAR.apk
    /// </summary>
    class AndroidPermissionFilter : IPostGenerateGradleAndroidProject
    {
        public static readonly string[] Removed =
        {
            "android.permission.RECORD_AUDIO",
            "android.permission.MODIFY_AUDIO_SETTINGS",
            "android.permission.BLUETOOTH",
            "android.permission.BLUETOOTH_CONNECT",
            "android.permission.BLUETOOTH_SCAN",
            "android.permission.BLUETOOTH_ADVERTISE",
            "com.oculus.permission.USE_SCENE",
            "com.oculus.permission.USE_ANCHOR_API",
            "com.oculus.permission.IMPORT_EXPORT_IOT_MAP_DATA",
            "com.oculus.permission.USE_COLOCATION_DISCOVERY_API",
            "com.android.vending.BILLING",
        };

        const string AndroidNs = "http://schemas.android.com/apk/res/android";
        const string ToolsNs = "http://schemas.android.com/tools";

        public int callbackOrder => 1000; // after Unity and the XR packages have written their entries

        public void OnPostGenerateGradleAndroidProject(string unityLibraryPath)
        {
            // The launcher is the app module: "remove" markers there also strip entries that libraries (AARs) bring in.
            Filter(Path.Combine(unityLibraryPath, "..", "launcher", "src", "main", "AndroidManifest.xml"), true);
            Filter(Path.Combine(unityLibraryPath, "src", "main", "AndroidManifest.xml"), false);
        }

        static void Filter(string path, bool addRemoveMarkers)
        {
            if (!File.Exists(path)) return;
            var doc = new XmlDocument();
            doc.Load(path);
            var manifest = doc.DocumentElement;
            if (manifest == null) return;
            var ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("android", AndroidNs);

            foreach (var permission in Removed)
            {
                foreach (XmlNode node in manifest.SelectNodes($"uses-permission[@android:name='{permission}']", ns))
                    manifest.RemoveChild(node);
                if (!addRemoveMarkers) continue;
                if (manifest.GetAttribute("xmlns:tools") == "") manifest.SetAttribute("xmlns:tools", ToolsNs);
                var marker = doc.CreateElement("uses-permission");
                marker.SetAttribute("name", AndroidNs, permission);
                marker.SetAttribute("node", ToolsNs, "remove");
                manifest.PrependChild(marker);
            }
            doc.Save(path);
            Debug.Log($"[CircuitAR] Removed {Removed.Length} unused permissions from {Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(path))))} manifest");
        }
    }
}
