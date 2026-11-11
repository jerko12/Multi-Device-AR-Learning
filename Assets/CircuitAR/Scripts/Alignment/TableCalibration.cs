using System;
using System.Collections.Generic;
using CircuitAR.Session;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace CircuitAR.Alignment
{
    /// <summary>
    /// Puts every headset in the same coordinate frame without any cloud anchors.
    ///
    /// Two marks (e.g. tape) are placed on the real table, <see cref="expectedMarkDistance"/> apart.
    /// Each student touches mark A, presses the trigger, touches mark B, presses again.
    /// The XR Origin is then moved so that A becomes world (0,0,0) and B lies on +X, with "up" kept vertical.
    /// Because every headset does this with the same physical marks, the shared world frame lines up,
    /// so all networked objects (board, avatars) can simply sync world positions.
    /// </summary>
    public class TableCalibration : MonoBehaviour
    {
        public enum State { WaitingForA, WaitingForB, Calibrated }

        [SerializeField] Transform xrOrigin;
        [Tooltip("The point the student touches the marks with, e.g. a small tip under the right controller.")]
        [SerializeField] Transform pointer;
        [SerializeField] InputActionProperty confirmAction;
        [SerializeField] InputActionProperty recalibrateAction;
        [SerializeField] float expectedMarkDistance = 0.40f;
        [SerializeField] float distanceTolerance = 0.05f;
        [SerializeField] GameObject markerPrefab;

        [Header("Desktop fallback (no headset)")]
        [Tooltip("Without an active headset (Editor / Multiplayer Play Mode / Windows test build), skip calibration and look at the board from here.")]
        [SerializeField] bool desktopFallback = true;
        [SerializeField] Vector3 desktopCameraPosition = new(0.2f, 0.42f, -0.36f);
        [SerializeField] Vector3 desktopLookAt = new(0.2f, 0f, 0.02f);

        public static TableCalibration Instance { get; private set; }
        public State Current { get; private set; } = State.WaitingForA;
        public float LastMeasuredDistance { get; private set; }
        public string Instruction { get; private set; } = "";
        /// <summary>Time.time when calibration last completed (tools ignore the trigger press that finished it).</summary>
        public float CalibratedAt { get; private set; } = -1f;
        public bool IsDesktopMode { get; private set; }

        public event Action<State> StateChanged;

        Vector3 m_PointA;
        GameObject m_MarkerA, m_MarkerB;
        readonly List<XRInputSubsystem> m_InputSubsystems = new();
        InputAction m_DefaultConfirm, m_DefaultRecalibrate;

        void Awake()
        {
            Instance = this;
            if (xrOrigin == null) xrOrigin = transform;

            // Fallback bindings so the component works without extra setup:
            // right trigger to confirm, Y button on the left controller (or C) to restart.
            if (confirmAction.action == null || confirmAction.action.bindings.Count == 0)
            {
                m_DefaultConfirm = new InputAction("CalibrationConfirm", InputActionType.Button);
                m_DefaultConfirm.AddBinding("<XRController>{RightHand}/{TriggerButton}");
                m_DefaultConfirm.AddBinding("<Keyboard>/space");
                confirmAction = new InputActionProperty(m_DefaultConfirm);
            }
            if (recalibrateAction.action == null || recalibrateAction.action.bindings.Count == 0)
            {
                m_DefaultRecalibrate = new InputAction("CalibrationRestart", InputActionType.Button);
                m_DefaultRecalibrate.AddBinding("<XRController>{LeftHand}/{SecondaryButton}");
                m_DefaultRecalibrate.AddBinding("<Keyboard>/c");
                recalibrateAction = new InputActionProperty(m_DefaultRecalibrate);
            }
        }

        void OnEnable()
        {
            confirmAction.action.Enable();
            recalibrateAction.action.Enable();
            confirmAction.action.performed += OnConfirm;
            recalibrateAction.action.performed += OnRecalibrate;

            // A Quest "recenter" (holding the Meta button) shifts tracking space and breaks the alignment.
            SubsystemManager.GetSubsystems(m_InputSubsystems);
            foreach (var s in m_InputSubsystems) s.trackingOriginUpdated += OnTrackingOriginUpdated;

            SetState(State.WaitingForA);
        }

        void OnDisable()
        {
            confirmAction.action.performed -= OnConfirm;
            recalibrateAction.action.performed -= OnRecalibrate;
            foreach (var s in m_InputSubsystems) s.trackingOriginUpdated -= OnTrackingOriginUpdated;
        }

        void OnDestroy()
        {
            m_DefaultConfirm?.Dispose();
            m_DefaultRecalibrate?.Dispose();
        }

        void OnConfirm(InputAction.CallbackContext _)
        {
            if (pointer == null) return;
            var p = pointer.position;
            switch (Current)
            {
                case State.WaitingForA:
                    m_PointA = p;
                    PlaceMarker(ref m_MarkerA, p);
                    SetState(State.WaitingForB);
                    break;

                case State.WaitingForB:
                    LastMeasuredDistance = Vector3.Distance(Flat(m_PointA), Flat(p));
                    if (Mathf.Abs(LastMeasuredDistance - expectedMarkDistance) > distanceTolerance)
                    {
                        Instruction = $"Marks measured {LastMeasuredDistance * 100f:0} cm apart, expected {expectedMarkDistance * 100f:0} cm.\nTouch mark A again.";
                        ClearMarkers();
                        Current = State.WaitingForA;
                        StateChanged?.Invoke(Current);
                        return;
                    }
                    Apply(m_PointA, p);
                    ClearMarkers();
                    SetState(State.Calibrated);
                    break;
            }
        }

        void OnRecalibrate(InputAction.CallbackContext _)
        {
            if (!IsDesktopMode) SetState(State.WaitingForA);
        }

        void OnTrackingOriginUpdated(XRInputSubsystem _)
        {
            if (Current == State.Calibrated) SetState(State.WaitingForA);
        }

        /// <summary>Rigidly moves the XR Origin so that a -> (0,0,0) and b lies along +X (yaw only).</summary>
        void Apply(Vector3 a, Vector3 b)
        {
            var dir = b - a;
            dir.y = 0f;
            float yaw = Vector3.SignedAngle(dir.normalized, Vector3.right, Vector3.up);
            var rot = Quaternion.AngleAxis(yaw, Vector3.up);

            xrOrigin.SetPositionAndRotation(rot * (xrOrigin.position - a), rot * xrOrigin.rotation);
        }

        void SetState(State s)
        {
            Current = s;
            Instruction = s switch
            {
                State.WaitingForA => "Calibrate: touch table mark A with the tip and pull the trigger.",
                State.WaitingForB => "Now touch mark B and pull the trigger.",
                _ => "Calibrated. Press Y (left controller) to calibrate again.",
            };
            if (s == State.Calibrated) CalibratedAt = Time.time;
            if (s != State.WaitingForB) ClearMarkers();
            StateChanged?.Invoke(s);
        }

        // Tell the researcher whenever our calibration state differs from what the server last heard (also after reconnects).
        bool? m_Reported;
        bool m_WasSpawned;

        void Update()
        {
            if (desktopFallback && !IsDesktopMode && Time.timeSinceLevelLoad > 1.5f && !XRSettings.isDeviceActive) EnterDesktopMode();

            var session = SessionManager.Instance;
            bool spawned = session != null && session.IsSpawned && !session.IsServer && session.TryGetLocal(out _);
            if (!spawned) { m_WasSpawned = false; return; }
            if (!m_WasSpawned) { m_WasSpawned = true; m_Reported = null; }

            bool calibrated = Current == State.Calibrated;
            if (m_Reported == calibrated) return;
            m_Reported = calibrated;
            session.ReportCalibrationRpc(calibrated, LastMeasuredDistance);
        }

        /// <summary>No headset: point the rig camera at the board and treat the frame as calibrated.</summary>
        void EnterDesktopMode()
        {
            IsDesktopMode = true;
            var cam = GetComponentInChildren<Camera>();
            if (cam != null)
            {
                foreach (var b in cam.GetComponents<Behaviour>())
                    if (b.GetType().Name.Contains("TrackedPoseDriver")) b.enabled = false;
                cam.transform.SetPositionAndRotation(desktopCameraPosition, Quaternion.LookRotation(desktopLookAt - desktopCameraPosition));
            }
            SetState(State.Calibrated);
            Instruction = "Desktop mode (no headset).";
        }

        void PlaceMarker(ref GameObject marker, Vector3 position)
        {
            if (marker == null)
            {
                if (markerPrefab != null) marker = Instantiate(markerPrefab);
                else
                {
                    marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    marker.transform.localScale = Vector3.one * 0.015f;
                    Destroy(marker.GetComponent<Collider>());
                }
                marker.name = "CalibrationMarker";
            }
            marker.transform.position = position;
            marker.SetActive(true);
        }

        void ClearMarkers()
        {
            if (m_MarkerA) m_MarkerA.SetActive(false);
            if (m_MarkerB) m_MarkerB.SetActive(false);
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
    }
}
