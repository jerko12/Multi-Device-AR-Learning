using System.IO;
using System.Linq;
using System.Reflection;
using CircuitAR.Networking;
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
    /// Generates the main scene, materials and the config asset from code, so the setup is reproducible.
    /// Menu: CircuitAR / Build Main Scene. Running it again rebuilds the scene but keeps your edited GameConfig.
    /// </summary>
    public static class CircuitARSceneBuilder
    {
        const string Root = "Assets/CircuitAR";
        const string ScenePath = Root + "/Scenes/CircuitAR_Main.unity";
        const string ConfigPath = Root + "/Content/GameConfig.asset";
        const string XROriginPrefabPath = "Assets/Samples/XR Interaction Toolkit/3.5.1/Starter Assets/Prefabs/XR Origin (XR Rig).prefab";
        const string FontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";

        [MenuItem("CircuitAR/Build Main Scene")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            foreach (var dir in new[] { "Scenes", "Materials", "Content" })
                Directory.CreateDirectory(Path.Combine(Root, dir));
            AssetDatabase.Refresh();

            // Create the scene FIRST: NewScene unloads unused assets, which would destroy assets loaded before it.
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var config = EnsureConfig();

            // One soft light, no harsh highlights. Contact shadows are drawn by the app itself.
            var light = new GameObject("Soft Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.05f;
            light.shadows = LightShadows.None;
            light.transform.rotation = Quaternion.Euler(58f, -25f, 0f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.62f, 0.62f, 0.64f);

            // ---- Student side: passthrough rig with hands and controllers
            var arSession = new GameObject("AR Session", typeof(ARSession), typeof(ARInputManager));
            var xrOrigin = BuildXROrigin();

            // ---- Researcher side: top-down observer camera + control panel
            var observer = new GameObject("Researcher Observer");
            var observerCamera = observer.AddComponent<Camera>();
            observer.tag = "MainCamera";
            observer.AddComponent<AudioListener>();
            observerCamera.clearFlags = CameraClearFlags.SolidColor;
            observerCamera.backgroundColor = new Color(0.16f, 0.17f, 0.19f);
            observerCamera.nearClipPlane = 0.05f;
            observerCamera.farClipPlane = 5f;
            observer.transform.SetPositionAndRotation(new Vector3(0.14f, 1f, 0f), Quaternion.Euler(90f, 0f, 0f));
            observer.AddComponent<ResearcherPanel>();

            // ---- Networking: laptop = server, headsets = clients, local network only
            var netGo = new GameObject("NetworkManager");
            var net = netGo.AddComponent<NetworkManager>();
            var transport = netGo.AddComponent<UnityTransport>();
            netGo.AddComponent<LanDiscovery>();
            var boot = netGo.AddComponent<SessionBootstrap>();
            net.NetworkConfig ??= new NetworkConfig();
            net.NetworkConfig.NetworkTransport = transport;
            net.NetworkConfig.PlayerPrefab = null; // no avatars: no head or hand data is sent
            net.NetworkConfig.ConnectionApproval = true;
            // Scene management stays on so the in-scene NetworkObjects (Session, Board) are matched on clients.
            // SessionBootstrap switches client sync to Additive, so clients keep their loaded scene and their board placement.
            net.NetworkConfig.EnableSceneManagement = true;

            var bootSo = new SerializedObject(boot);
            SetArray(bootSo.FindProperty("researcherOnly"), observer);
            SetArray(bootSo.FindProperty("studentOnly"), xrOrigin, arSession);
            bootSo.ApplyModifiedPropertiesWithoutUndo();
            // Saved inactive: SessionBootstrap switches them on only on student devices,
            // so AR components never start (and warn) on the researcher laptop.
            xrOrigin.SetActive(false);
            arSession.SetActive(false);

            // ---- Session (in-scene network object)
            var sessionGo = new GameObject("Session", typeof(NetworkObject), typeof(SessionManager), typeof(InteractionLog));
            SetReference(sessionGo.GetComponent<SessionManager>(), "config", config);

            // ---- The shared board. Its transform is NOT synced: every player places their own copy.
            var board = new GameObject("Circuit Board", typeof(NetworkObject), typeof(BoardState), // BoardState brings GameFlow with it
                typeof(VisualKit), typeof(BoardView), typeof(BoardHud), typeof(PointerLayer), typeof(GuidePanel), typeof(FlowView), typeof(ToolShelf), typeof(DemoHand), typeof(HowToDemo), typeof(PracticeBoard));
            SetReference(board.GetComponent<BoardState>(), "config", config);
            // Without this, joining would snap the board to where it stands on the laptop.
            board.GetComponent<NetworkObject>().SynchronizeTransform = false;
            var kit = board.GetComponent<VisualKit>();
            kit.lit = MakeMaterial("Matte", "Universal Render Pipeline/Lit", m =>
            {
                m.SetFloat("_Smoothness", 0.28f);
                m.SetFloat("_Metallic", 0f);
            });
            kit.unlit = MakeMaterial("Unlit", "Universal Render Pipeline/Unlit", _ => { });
            kit.line = MakeMaterial("Line", "Universal Render Pipeline/Unlit", m => m.SetFloat("_Cull", 0f));
            kit.soft = MakeMaterial("Soft", "Universal Render Pipeline/Unlit", MakeTransparent);
            kit.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            EditorUtility.SetDirty(kit);

            EditorSceneManager.SaveScene(scene, ScenePath);
            RegenerateInSceneNetworkIds();
            EditorSceneManager.SaveScene(scene, ScenePath);

            ConfigureProject();
            Selection.activeObject = config;
            Debug.Log($"[CircuitAR] Built {ScenePath}. Values to tune are in {ConfigPath}.");
        }

        [MenuItem("CircuitAR/Select Game Config")]
        public static void SelectConfig()
        {
            Selection.activeObject = EnsureConfig();
            EditorGUIUtility.PingObject(Selection.activeObject);
        }

        static GameConfig EnsureConfig()
        {
            var config = AssetDatabase.LoadAssetAtPath<GameConfig>(ConfigPath);
            if (config != null) return config;
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
            config = ScriptableObject.CreateInstance<GameConfig>();
            config.ResetToDefaults();
            AssetDatabase.CreateAsset(config, ConfigPath);
            AssetDatabase.SaveAssets();
            return config;
        }

        // ------------------------------------------------------------------ XR rig

        static GameObject BuildXROrigin()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(XROriginPrefabPath);
            if (prefab == null) throw new FileNotFoundException("XR Interaction Toolkit Starter Assets sample not found", XROriginPrefabPath);
            var origin = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            origin.name = "XR Origin (Passthrough)";

            // Seated: no locomotion, nothing moves the player's view.
            var locomotion = FindChild(origin.transform, "Locomotion");
            if (locomotion) locomotion.gameObject.SetActive(false);

            var camera = origin.GetComponentInChildren<Camera>(true);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0f, 0f, 0f, 0f); // transparent = Quest passthrough shows through
            camera.nearClipPlane = 0.02f;
            if (!camera.GetComponent<ARCameraManager>()) camera.gameObject.AddComponent<ARCameraManager>();

            // CircuitAR reads hands and controllers itself (HandInput), so every action is designed once for both.
            // Switch the toolkit's own rays, pokes and teleport off so there is one clear pointer.
            // ControllerInputActionManager switches the teleport and ray interactors back on (thumbstick), so it goes off too.
            foreach (var name in new[] { "Left Controller", "Right Controller" })
            {
                var controller = FindChild(origin.transform, name);
                if (controller == null) continue;
                foreach (var b in controller.GetComponentsInChildren<Behaviour>(true))
                {
                    string type = b.GetType().Name;
                    if (type == "ControllerInputActionManager") b.enabled = false;
                    else if (b.gameObject != controller.gameObject && type.Contains("Interactor") && !type.Contains("Group"))
                        b.gameObject.SetActive(false);
                }
            }

            AddHands(origin, camera.transform.parent);

            var input = origin.AddComponent<HandInput>();
            input.head = camera.transform;
            var placement = origin.AddComponent<BoardPlacement>();
            placement.input = input;
            var interaction = origin.AddComponent<PlayerInteraction>();
            interaction.input = input;
            interaction.placement = placement;
            return origin;
        }

        const string HandPrefabFolder = "Assets/Samples/XR Hands/1.9.0/HandVisualizer/Prefabs/";

        /// <summary>
        /// Soft see-through hands (XR Hands sample model) under the camera offset. The rig's XRInputModalityManager shows them
        /// while hands are tracked and shows the controller models while controllers are in use.
        /// </summary>
        static void AddHands(GameObject origin, Transform cameraOffset)
        {
            var handMaterial = MakeMaterial("Hand", "Universal Render Pipeline/Lit", m =>
            {
                MakeTransparent(m);
                m.SetFloat("_Smoothness", 0.35f);
                m.SetFloat("_Metallic", 0f);
                // Write depth so the fingers of a see-through hand do not show through each other.
                m.SetFloat("_ZWrite", 1f);
                if (m.HasProperty("_ZWriteControl")) m.SetFloat("_ZWriteControl", 1f);
                var colour = new Color(0.96f, 0.95f, 0.93f, 0.3f);
                m.color = colour;
                m.SetColor("_BaseColor", colour);
            });

            GameObject left = null, right = null;
            foreach (var side in new[] { "Left", "Right" })
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HandPrefabFolder + side + " Hand Tracking.prefab");
                if (prefab == null)
                {
                    Debug.LogWarning($"[CircuitAR] {HandPrefabFolder}{side} Hand Tracking.prefab not found: import the XR Hands 'HandVisualizer' sample to get hand visuals.");
                    continue;
                }
                var hand = (GameObject)PrefabUtility.InstantiatePrefab(prefab, cameraOffset);
                hand.name = side + " Hand (visual)";
                foreach (var r in hand.GetComponentsInChildren<Renderer>(true))
                {
                    r.sharedMaterial = handMaterial;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                if (side == "Left") left = hand; else right = hand;
            }

            var modality = origin.GetComponentsInChildren<MonoBehaviour>(true).FirstOrDefault(b => b != null && b.GetType().Name == "XRInputModalityManager");
            if (modality == null) return;
            var so = new SerializedObject(modality);
            so.FindProperty("m_LeftHand").objectReferenceValue = left;
            so.FindProperty("m_RightHand").objectReferenceValue = right;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ------------------------------------------------------------------ Helpers

        static Material MakeMaterial(string name, string shaderName, System.Action<Material> setup)
        {
            var path = $"{Root}/Materials/{name}.mat";
            var shader = Shader.Find(shaderName) ?? Shader.Find("Standard");
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            material.color = Color.white;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
            setup(material);
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>URP Unlit, alpha blended, no depth write: panels, ghosts and contact shadows.</summary>
        static void MakeTransparent(Material material)
        {
            if (!material.HasProperty("_Surface")) return;
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", 0f);
            material.SetFloat("_ZWrite", 0f);
            material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            material.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.SetOverrideTag("RenderType", "Transparent");
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }

        static Transform FindChild(Transform root, string name) =>
            root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        static void SetReference(Object target, string property, Object value)
        {
            var so = new SerializedObject(target);
            so.FindProperty(property).objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetArray(SerializedProperty property, params Object[] values)
        {
            property.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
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
            PlayerSettings.runInBackground = true;                 // keep the laptop host running when unfocused
        }
    }
}
