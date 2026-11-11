using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using CircuitAR.Alignment;
using CircuitAR.Grid;
using CircuitAR.Grid.Interaction;
using CircuitAR.Grid.Network;
using CircuitAR.Grid.View;
using CircuitAR.Logging;
using CircuitAR.Networking;
using CircuitAR.Players;
using CircuitAR.Session;
using CircuitAR.UI;
using TMPro;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace CircuitAR.EditorTools
{
    /// <summary>
    /// Generates the main scene, player prefab and settings from code so the setup is reproducible.
    /// Menu: CircuitAR / Build Main Scene. Running it again overwrites the generated assets.
    /// </summary>
    public static class CircuitARSceneBuilder
    {
        const string Root = "Assets/CircuitAR";
        const string ScenePath = Root + "/Scenes/CircuitAR_Main.unity";
        const string PlayerPrefabPath = Root + "/Prefabs/NetworkPlayer.prefab";
        const string PrefabListPath = Root + "/Settings/CircuitARNetworkPrefabs.asset";
        const string XROriginPrefabPath = "Assets/Samples/XR Interaction Toolkit/3.5.1/Starter Assets/Prefabs/XR Origin (XR Rig).prefab";

        /// <summary>Board centre in the calibrated frame: halfway between table marks A (0,0,0) and B (0.4,0,0).</summary>
        static readonly Vector3 BoardCenter = new(0.20f, 0f, 0f);

        [MenuItem("CircuitAR/Build Main Scene")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            foreach (var dir in new[] { "Scenes", "Prefabs", "Settings", "Materials" })
                Directory.CreateDirectory(Path.Combine(Root, dir));

            // Create the scene FIRST: NewScene unloads unused assets, which would destroy assets loaded before it.
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var content = CircuitARContentBuilder.EnsureContent();

            var lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            var avatarMat = MakeMaterial("Avatar", lit, Color.white);
            var tileMat = MakeMaterial("TileLit", lit, Color.white);
            var signalMat = MakeMaterial("SignalUnlit", unlit, Color.white);
            var ghostMat = MakeMaterial("Ghost", unlit, new Color(1f, 1f, 1f, 0.5f));
            MakeTransparent(ghostMat);

            var player = BuildPlayerPrefab(avatarMat);
            var prefabList = BuildPrefabList(player);

            var light = new GameObject("Directional Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // ---- Student side: passthrough AR rig ----
            var arSession = new GameObject("AR Session", typeof(ARSession), typeof(ARInputManager));
            var xrOrigin = BuildXROrigin(out var rig, signalMat);

            // ---- Researcher side: observer camera + panel ----
            var observer = new GameObject("Researcher Observer");
            var obsCam = observer.AddComponent<Camera>();
            observer.tag = "MainCamera";
            observer.AddComponent<AudioListener>();
            obsCam.clearFlags = CameraClearFlags.SolidColor;
            obsCam.backgroundColor = new Color(0.08f, 0.08f, 0.1f);
            obsCam.nearClipPlane = 0.02f;
            observer.transform.position = BoardCenter + new Vector3(0.25f, 0.55f, -0.55f);
            observer.transform.LookAt(BoardCenter);
            observer.AddComponent<ResearcherPanel>();

            // ---- Networking ----
            var netGo = new GameObject("NetworkManager");
            var net = netGo.AddComponent<NetworkManager>();
            var utp = netGo.AddComponent<UnityTransport>();
            netGo.AddComponent<LanDiscovery>();
            var boot = netGo.AddComponent<SessionBootstrap>();
            net.NetworkConfig ??= new NetworkConfig();
            net.NetworkConfig.NetworkTransport = utp;
            net.NetworkConfig.PlayerPrefab = player;
            net.NetworkConfig.ConnectionApproval = true;
            // Scene management stays on so in-scene NetworkObjects (Session, Board) are matched on clients;
            // SessionBootstrap switches client sync to Additive so clients reuse their loaded scene (no reload, calibration kept).
            net.NetworkConfig.EnableSceneManagement = true;
            net.NetworkConfig.Prefabs ??= new NetworkPrefabs();
            if (!net.NetworkConfig.Prefabs.NetworkPrefabsLists.Contains(prefabList))
                net.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(prefabList);

            var bootSo = new SerializedObject(boot);
            SetArray(bootSo.FindProperty("researcherOnly"), observer);
            SetArray(bootSo.FindProperty("studentOnly"), xrOrigin, arSession);
            bootSo.ApplyModifiedPropertiesWithoutUndo();
            // Saved inactive: SessionBootstrap switches them on only on student devices,
            // so AR components never start (and warn) on the researcher laptop.
            xrOrigin.SetActive(false);
            arSession.SetActive(false);

            // ---- Session (in-scene network object) ----
            var sessionGo = new GameObject("Session", typeof(NetworkObject), typeof(SessionManager), typeof(InteractionLog));
            var sessionSo = new SerializedObject(sessionGo.GetComponent<SessionManager>());
            sessionSo.FindProperty("content").objectReferenceValue = content;
            sessionSo.ApplyModifiedPropertiesWithoutUndo();

            // ---- Shared grid board ----
            BuildBoard(content, tileMat, signalMat, ghostMat);

            EditorSceneManager.SaveScene(scene, ScenePath);
            RegenerateInSceneNetworkIds();
            EditorSceneManager.SaveScene(scene, ScenePath);

            ConfigureProject();
            Selection.activeGameObject = sessionGo;
            Debug.Log($"[CircuitAR] Built {ScenePath}");
        }

        // ------------------------------------------------------------------ XR rig

        static GameObject BuildXROrigin(out LocalRigReferences rig, Material unlitMat)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(XROriginPrefabPath);
            var origin = prefab != null
                ? (GameObject)PrefabUtility.InstantiatePrefab(prefab)
                : throw new FileNotFoundException("XR Interaction Toolkit Starter Assets sample not found", XROriginPrefabPath);
            origin.name = "XR Origin (AR)";

            // Seated, table-aligned AR: no locomotion or gravity, they would move users away from the calibrated frame.
            var locomotion = FindChild(origin.transform, "Locomotion");
            if (locomotion) locomotion.gameObject.SetActive(false);

            var cam = origin.GetComponentInChildren<Camera>(true);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f); // transparent = Quest passthrough shows through
            cam.nearClipPlane = 0.02f;
            if (!cam.GetComponent<ARCameraManager>()) cam.gameObject.AddComponent<ARCameraManager>();

            var left = FindChild(origin.transform, "Left Controller");
            var right = FindChild(origin.transform, "Right Controller");

            // The CircuitAR tool replaces XRI's rays/pokes/teleport: switch those interactors off so there is one clear ray.
            foreach (var controller in new[] { left, right })
                foreach (var b in controller.GetComponentsInChildren<Behaviour>(true))
                    if (b.gameObject != controller.gameObject && b.GetType().Name.Contains("Interactor") && !b.GetType().Name.Contains("Group"))
                        b.gameObject.SetActive(false);

            rig = origin.AddComponent<LocalRigReferences>();
            rig.head = cam.transform;
            rig.leftHand = left;
            rig.rightHand = right;

            // Visible calibration tip on the right controller so students see exactly which point touches the mark.
            var tip = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            tip.name = "Calibration Tip";
            Object.DestroyImmediate(tip.GetComponent<Collider>());
            tip.transform.SetParent(right, false);
            tip.transform.localScale = Vector3.one * 0.01f;

            var cal = origin.AddComponent<TableCalibration>();
            var calSo = new SerializedObject(cal);
            calSo.FindProperty("xrOrigin").objectReferenceValue = origin.transform;
            calSo.FindProperty("pointer").objectReferenceValue = tip.transform;
            calSo.ApplyModifiedPropertiesWithoutUndo();

            // Head-locked HUD text.
            var hudGo = new GameObject("Student HUD");
            hudGo.transform.SetParent(cam.transform, false);
            hudGo.transform.localPosition = new Vector3(0f, -0.12f, 0.6f);
            var hudText = hudGo.AddComponent<TextMeshPro>();
            hudText.fontSize = 0.25f;
            hudText.alignment = TextAlignmentOptions.Center;
            hudText.rectTransform.sizeDelta = new Vector2(0.6f, 0.2f);
            var hud = hudGo.AddComponent<StudentHud>();
            var hudSo = new SerializedObject(hud);
            hudSo.FindProperty("text").objectReferenceValue = hudText;
            hudSo.ApplyModifiedPropertiesWithoutUndo();

            // Tool controller + wrist palette.
            var paletteGo = new GameObject("Tool Palette");
            paletteGo.transform.SetParent(left, false);
            paletteGo.transform.localPosition = new Vector3(0f, 0.07f, 0.02f);
            paletteGo.transform.localRotation = Quaternion.Euler(35f, 0f, 0f);
            var paletteText = paletteGo.AddComponent<TextMeshPro>();
            paletteText.fontSize = 0.14f;
            paletteText.alignment = TextAlignmentOptions.BottomLeft;
            paletteText.textWrappingMode = TextWrappingModes.NoWrap;
            paletteText.rectTransform.sizeDelta = new Vector2(0.18f, 0.16f);
            paletteText.rectTransform.pivot = new Vector2(0.5f, 0f);

            var tool = origin.AddComponent<ToolController>();
            var toolSo = new SerializedObject(tool);
            toolSo.FindProperty("rayOrigin").objectReferenceValue = right;
            toolSo.FindProperty("paletteAnchor").objectReferenceValue = left;
            toolSo.FindProperty("paletteText").objectReferenceValue = paletteText;
            toolSo.ApplyModifiedPropertiesWithoutUndo();

            return origin;
        }

        // ------------------------------------------------------------------ Player prefab

        static GameObject BuildPlayerPrefab(Material mat)
        {
            var root = new GameObject("NetworkPlayer", typeof(NetworkObject));
            var renderers = new List<Renderer>();

            Transform Part(string name, PrimitiveType shape, Vector3 scale)
            {
                var holder = new GameObject(name, typeof(OwnerNetworkTransform));
                holder.transform.SetParent(root.transform, false);
                var visual = GameObject.CreatePrimitive(shape);
                visual.name = "Visual";
                Object.DestroyImmediate(visual.GetComponent<Collider>());
                visual.transform.SetParent(holder.transform, false);
                visual.transform.localScale = scale;
                var r = visual.GetComponent<Renderer>();
                r.sharedMaterial = mat;
                renderers.Add(r);
                return holder.transform;
            }

            var head = Part("Head", PrimitiveType.Sphere, new Vector3(0.17f, 0.2f, 0.17f));
            var visor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visor.name = "Visor";
            Object.DestroyImmediate(visor.GetComponent<Collider>());
            visor.transform.SetParent(head, false);
            visor.transform.localPosition = new Vector3(0f, 0.02f, 0.08f);
            visor.transform.localScale = new Vector3(0.16f, 0.06f, 0.04f);
            visor.GetComponent<Renderer>().sharedMaterial = mat;

            var left = Part("LeftHand", PrimitiveType.Sphere, Vector3.one * 0.06f);
            var right = Part("RightHand", PrimitiveType.Sphere, Vector3.one * 0.06f);

            var tagGo = new GameObject("NameTag");
            tagGo.transform.SetParent(root.transform, false);
            var tag = tagGo.AddComponent<TextMeshPro>();
            tag.fontSize = 0.6f;
            tag.alignment = TextAlignmentOptions.Center;
            tag.rectTransform.sizeDelta = new Vector2(0.6f, 0.1f);

            var avatar = root.AddComponent<NetworkPlayerAvatar>();
            var so = new SerializedObject(avatar);
            so.FindProperty("head").objectReferenceValue = head;
            so.FindProperty("leftHand").objectReferenceValue = left;
            so.FindProperty("rightHand").objectReferenceValue = right;
            so.FindProperty("nameTag").objectReferenceValue = tag;
            SetArray(so.FindProperty("tintRenderers"), renderers.Cast<Object>().ToArray());
            so.ApplyModifiedPropertiesWithoutUndo();

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        static NetworkPrefabsList BuildPrefabList(GameObject player)
        {
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(PrefabListPath);
            if (list == null)
            {
                list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
                AssetDatabase.CreateAsset(list, PrefabListPath);
            }
            if (!list.Contains(player)) list.Add(new NetworkPrefab { Prefab = player });
            EditorUtility.SetDirty(list);
            AssetDatabase.SaveAssets();
            return list;
        }

        // ------------------------------------------------------------------ Board

        static void BuildBoard(CircuitARContent content, Material tileMat, Material signalMat, Material ghostMat)
        {
            var board = new GameObject("Circuit Board", typeof(NetworkObject), typeof(BoardState), typeof(BoardView));
            board.transform.position = BoardCenter;

            var stateSo = new SerializedObject(board.GetComponent<BoardState>());
            stateSo.FindProperty("content").objectReferenceValue = content;
            stateSo.ApplyModifiedPropertiesWithoutUndo();

            var viewSo = new SerializedObject(board.GetComponent<BoardView>());
            viewSo.FindProperty("board").objectReferenceValue = board.GetComponent<BoardState>();
            viewSo.FindProperty("litMaterial").objectReferenceValue = tileMat;
            viewSo.FindProperty("unlitMaterial").objectReferenceValue = signalMat;
            viewSo.FindProperty("ghostMaterial").objectReferenceValue = ghostMat;
            viewSo.ApplyModifiedPropertiesWithoutUndo();
        }

        // ------------------------------------------------------------------ Helpers

        static Material MakeMaterial(string name, Shader shader, Color color)
        {
            var path = $"{Root}/Materials/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.color = color;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>URP Unlit, transparent, no depth write (for ghost previews).</summary>
        static void MakeTransparent(Material mat)
        {
            if (!mat.HasProperty("_Surface")) return;
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
        }

        static Transform FindChild(Transform root, string name) =>
            root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        static void SetArray(SerializedProperty prop, params Object[] values)
        {
            prop.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        /// <summary>In-scene NetworkObjects need a GlobalObjectIdHash, which can only be computed once the scene has a path.</summary>
        static void RegenerateInSceneNetworkIds()
        {
            var onValidate = typeof(NetworkObject).GetMethod("OnValidate", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            foreach (var no in Object.FindObjectsByType<NetworkObject>(FindObjectsInactive.Include))
            {
                onValidate?.Invoke(no, null);
                EditorUtility.SetDirty(no);
            }
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        }

        static void ConfigureProject()
        {
            var scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath)
                .Select(s => new EditorBuildSettingsScene(s.path, false)).ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();

            PlayerSettings.Android.forceInternetPermission = true; // Netcode needs network access on Quest
            PlayerSettings.runInBackground = true;                 // keep the laptop server running when unfocused
        }
    }
}
