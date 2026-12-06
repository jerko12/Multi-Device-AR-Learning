using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;
using UnityEngine.XR.Hands;
using XRDevice = UnityEngine.XR.InputDevice;
using XRUsages = UnityEngine.XR.CommonUsages;

namespace CircuitAR
{
    /// <summary>
    /// One hand's input this frame, the same whether it comes from a tracked hand, a controller or (in the Editor) the mouse.
    /// Every action is built on these few fields, so each one is designed only once.
    /// </summary>
    public struct PointerInput
    {
        public bool Tracked, IsHand, IsMouse;
        /// <summary>Index fingertip (smoothed), or the front of the controller. Used for touching and poking.</summary>
        public Vector3 Tip;
        /// <summary>
        /// Where a pinch happens: always the point between thumb tip and index tip (smoothed), whether the fingers are open or closed,
        /// so it does not jump at the moment of the pinch. For a controller: the controller tip.
        /// </summary>
        public Vector3 HoldPoint;
        /// <summary>Distance between thumb tip and index tip (hands only).</summary>
        public float PinchGap;
        /// <summary>Thumb tip (hands only, raw): tells a poke (thumb held above the index tip) from a pinch (tips level).</summary>
        public Vector3 ThumbTip;
        /// <summary>Wrist or controller pose.</summary>
        public Vector3 WristPos;
        public Quaternion Rotation;
        /// <summary>Controller aim ray, finger ray (only while pointing) or mouse ray.</summary>
        public Ray Ray;
        public bool RayValid;

        /// <summary>Draw / click: pinch, trigger or left mouse button.</summary>
        public bool Primary, PrimaryDown, PrimaryUp;
        /// <summary>Pick up / hold: pinch, grip button or left mouse button.</summary>
        public bool Grab, GrabDown, GrabUp;

        public bool IndexExtended, PalmUp, ThumbsUp;
        /// <summary>A / X button, or the T key: confirm the test.</summary>
        public bool ConfirmDown;
        /// <summary>B / Y button, or the right mouse button: ping the spot the ray points at. (Hands ping with a pinch from a distance.)</summary>
        public bool PingDown;
    }

    /// <summary>
    /// Reads hands (XR Hands) and controllers, and switches between them the moment a player picks up or puts down a controller.
    /// Controllers are read straight from the devices, from two independent sources (Input System and the XR input API),
    /// so one quirky source cannot make them disappear. Without a headset it falls back to the mouse, for testing in the Editor.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class HandInput : MonoBehaviour
    {
        [Tooltip("The XR camera. Poses are relative to its parent (the camera offset).")]
        public Transform head;

        [System.NonSerialized] public PointerInput Left, Right;
        /// <summary>No headset: mouse and keyboard stand in.</summary>
        public bool Desktop { get; private set; }
        /// <summary>One line per hand with what the app sees: for the on-headset debug line.</summary>
        public string DebugText { get; private set; } = "";

        class Side
        {
            public bool Left;
            public bool Pinching, PrimaryHeld, GrabHeld, ConfirmHeld, PingHeld;
            public float ThumbsUpSince = -1f;
            public readonly OneEuro TipFilter = new OneEuro(), PinchFilter = new OneEuro();
            public string Source = "-";

            // Input System device and its controls, cached per device.
            public UnityEngine.InputSystem.InputDevice Device;
            public ButtonControl IsTracked, Trigger, Grip, Confirm, Ping;
            public IntegerControl TrackingState;
            public Vector3Control Position, AimPosition;
            public QuaternionControl Rotation, AimRotation;
        }

        readonly Side m_L = new Side { Left = true }, m_R = new Side();
        readonly List<XRHandSubsystem> m_Subsystems = new List<XRHandSubsystem>();
        readonly List<XRDevice> m_XRDevices = new List<XRDevice>();
        readonly List<InputAction> m_Actions = new List<InputAction>();
        readonly StringBuilder m_Debug = new StringBuilder();
        XRHandSubsystem m_Hands;
        InputAction m_MouseButton, m_ConfirmKey, m_PingButton;
        static readonly InputFeatureUsage<Vector3> PointerPosition = new InputFeatureUsage<Vector3>("PointerPosition");
        static readonly InputFeatureUsage<Quaternion> PointerRotation = new InputFeatureUsage<Quaternion>("PointerRotation");

        Transform Space => head != null && head.parent != null ? head.parent : transform;

        void Awake()
        {
            if (head == null && Camera.main != null) head = Camera.main.transform;
            m_MouseButton = Action("Mouse", "<Mouse>/leftButton");
            m_ConfirmKey = Action("Confirm Key", "<Keyboard>/t");
            m_PingButton = Action("Ping Mouse", "<Mouse>/rightButton");
        }

        InputAction Action(string name, string binding)
        {
            var action = new InputAction(name, InputActionType.Button, binding);
            action.Enable();
            m_Actions.Add(action);
            return action;
        }

        void OnDestroy()
        {
            foreach (var a in m_Actions) a.Dispose();
        }

        void Update()
        {
            Desktop = !XRSettings.isDeviceActive;
            if (m_Hands == null || !m_Hands.running)
            {
                SubsystemManager.GetSubsystems(m_Subsystems);
                m_Hands = null;
                foreach (var s in m_Subsystems) if (s.running) { m_Hands = s; break; }
            }

            if (Desktop)
            {
                Left = default;
                Right = ReadMouse();
                DebugText = "desktop: mouse";
                return;
            }
            m_Debug.Clear();
            Left = Read(m_L);
            m_Debug.Append("   ");
            Right = Read(m_R);
            DebugText = m_Debug.ToString();
        }

        // ------------------------------------------------------------------ Hand or controller?

        PointerInput Read(Side s)
        {
            bool handTracked = false;
            XRHand hand = default;
            if (m_Hands != null)
            {
                hand = s.Left ? m_Hands.leftHand : m_Hands.rightHand;
                handTracked = hand.isTracked;
            }

            // A controller in the hand wins over hand tracking, as in the XR Interaction Toolkit.
            bool controller = ReadController(s, out var p);
            if (!controller)
            {
                if (handTracked) p = ReadHand(s, hand);
                else
                {
                    s.Pinching = false;
                    s.ThumbsUpSince = -1f;
                    p = default;
                }
            }

            p.PrimaryDown = p.Primary && !s.PrimaryHeld;
            p.PrimaryUp = !p.Primary && s.PrimaryHeld;
            p.GrabDown = p.Grab && !s.GrabHeld;
            p.GrabUp = !p.Grab && s.GrabHeld;
            s.PrimaryHeld = p.Primary;
            s.GrabHeld = p.Grab;

            m_Debug.Append(s.Left ? "L " : "R ")
                .Append(controller ? "ctrl(" + s.Source + ")" : p.Tracked ? "hand" : "none (hand " + (m_Hands == null ? "no subsystem" : "not tracked") + ")");
            if (p.Tracked)
                m_Debug.Append(p.Primary ? " trig" : "").Append(p.Grab && !p.IsHand ? " grip" : "").Append(p.IsHand && s.Pinching ? " pinch" : "");
            return p;
        }

        // ------------------------------------------------------------------ Controllers

        bool ReadController(Side s, out PointerInput p)
        {
            p = default;
            s.Source = "";

            // Source 1: the Input System device (OpenXR Touch / Touch Plus controller).
            if (FindInputSystemController(s) && IsTrackedInputSystem(s))
            {
                s.Source = "IS";
                var aimPos = (s.AimPosition ?? s.Position).ReadValue();
                var aimRot = (s.AimRotation ?? s.Rotation)?.ReadValue() ?? Quaternion.identity;
                var gripPos = s.Position != null ? s.Position.ReadValue() : aimPos;
                Fill(ref p, gripPos, aimPos, aimRot,
                    s.Trigger != null && s.Trigger.isPressed, s.Grip != null && s.Grip.isPressed, s.Confirm != null && s.Confirm.isPressed, s,
                    s.Ping != null && s.Ping.isPressed);
                return true;
            }

            // Source 2: the XR input API (the same one the toolkit's controller models use).
            var characteristics = InputDeviceCharacteristics.Controller | (s.Left ? InputDeviceCharacteristics.Left : InputDeviceCharacteristics.Right);
            InputDevices.GetDevicesWithCharacteristics(characteristics, m_XRDevices);
            foreach (var device in m_XRDevices)
            {
                if (!device.isValid || (device.characteristics & InputDeviceCharacteristics.HandTracking) != 0) continue;
                bool tracked = device.TryGetFeatureValue(XRUsages.isTracked, out bool isTracked) && isTracked;
                if (!tracked && device.TryGetFeatureValue(XRUsages.trackingState, out InputTrackingState state))
                    tracked = (state & InputTrackingState.Position) != 0;
                if (!tracked) continue;

                device.TryGetFeatureValue(XRUsages.devicePosition, out var gripPos);
                device.TryGetFeatureValue(XRUsages.deviceRotation, out var gripRot);
                if (!device.TryGetFeatureValue(PointerPosition, out var aimPos)) aimPos = gripPos;
                if (!device.TryGetFeatureValue(PointerRotation, out var aimRot)) aimRot = gripRot * Quaternion.Euler(60f, 0f, 0f);
                device.TryGetFeatureValue(XRUsages.triggerButton, out bool trigger);
                device.TryGetFeatureValue(XRUsages.gripButton, out bool grip);
                device.TryGetFeatureValue(XRUsages.primaryButton, out bool confirm);
                device.TryGetFeatureValue(XRUsages.secondaryButton, out bool ping);
                s.Source = "XR";
                Fill(ref p, gripPos, aimPos, aimRot, trigger, grip, confirm, s, ping);
                return true;
            }
            return false;
        }

        void Fill(ref PointerInput p, Vector3 gripLocal, Vector3 aimLocal, Quaternion aimRotLocal, bool trigger, bool grip, bool confirm, Side s, bool ping = false)
        {
            if (aimRotLocal.x == 0f && aimRotLocal.y == 0f && aimRotLocal.z == 0f && aimRotLocal.w == 0f) aimRotLocal = Quaternion.identity;
            var pos = Space.TransformPoint(aimLocal);
            var rot = Space.rotation * aimRotLocal;
            var forward = rot * Vector3.forward;
            s.Pinching = false;
            s.ThumbsUpSince = -1f;

            p.Tracked = true;
            p.Tip = pos + forward * 0.02f;
            p.HoldPoint = p.Tip;
            p.WristPos = Space.TransformPoint(gripLocal);
            p.Rotation = rot;
            p.Ray = new Ray(pos, forward);
            p.RayValid = true;
            p.Primary = trigger;
            p.Grab = grip;
            p.ConfirmDown = confirm && !s.ConfirmHeld;
            p.IndexExtended = true;
            s.ConfirmHeld = confirm;
            p.PingDown = ping && !s.PingHeld;
            s.PingHeld = ping;
        }

        bool FindInputSystemController(Side s)
        {
            var usage = s.Left ? UnityEngine.InputSystem.CommonUsages.LeftHand : UnityEngine.InputSystem.CommonUsages.RightHand;
            if (s.Device != null && s.Device.added && HasUsage(s.Device, usage)) return true;

            s.Device = null;
            foreach (var device in InputSystem.devices)
            {
                // XRControllerWithRumble = real controllers; hand-tracking devices are plain XRControllers.
                if (!(device is XRControllerWithRumble) || !device.added || !HasUsage(device, usage)) continue;
                s.Device = device;
                s.IsTracked = Control<ButtonControl>(device, "IsTracked", "isTracked");
                s.TrackingState = Control<IntegerControl>(device, "TrackingState", "trackingState");
                s.Position = Control<Vector3Control>(device, null, "devicePosition");
                s.Rotation = Control<QuaternionControl>(device, null, "deviceRotation");
                s.AimPosition = Control<Vector3Control>(device, null, "pointerPosition");
                s.AimRotation = Control<QuaternionControl>(device, null, "pointerRotation");
                s.Trigger = Control<ButtonControl>(device, "TriggerButton", "triggerPressed");
                s.Grip = Control<ButtonControl>(device, "GripButton", "gripPressed");
                s.Confirm = Control<ButtonControl>(device, "PrimaryButton", "primaryButton");
                s.Ping = Control<ButtonControl>(device, "SecondaryButton", "secondaryButton");
                return true;
            }
            return false;
        }

        static bool IsTrackedInputSystem(Side s)
        {
            if (s.IsTracked != null && s.IsTracked.isPressed) return true;
            if (s.TrackingState != null && (s.TrackingState.ReadValue() & (int)InputTrackingState.Position) != 0) return true;
            return false;
        }

        static bool HasUsage(InputControl control, string usage)
        {
            foreach (var u in control.usages)
                if (string.Equals(u.ToString(), usage, System.StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>A control found by usage first, then by name.</summary>
        static T Control<T>(UnityEngine.InputSystem.InputDevice device, string usage, string name) where T : InputControl
        {
            if (!string.IsNullOrEmpty(usage))
                foreach (var control in device.allControls)
                    if (control is T typed && control.parent == device && HasUsage(control, usage)) return typed;
            return device.TryGetChildControl<T>(name);
        }

        // ------------------------------------------------------------------ Hand tracking

        bool Joint(XRHand hand, XRHandJointID id, out Vector3 world)
        {
            if (hand.GetJoint(id).TryGetPose(out var pose))
            {
                world = Space.TransformPoint(pose.position);
                return true;
            }
            world = default;
            return false;
        }

        PointerInput ReadHand(Side s, XRHand hand)
        {
            var p = new PointerInput { IsHand = true };
            if (!Joint(hand, XRHandJointID.IndexTip, out var indexTip) || !Joint(hand, XRHandJointID.ThumbTip, out var thumbTip) ||
                !Joint(hand, XRHandJointID.Wrist, out var wrist) || !Joint(hand, XRHandJointID.IndexProximal, out var indexBase) ||
                !Joint(hand, XRHandJointID.IndexIntermediate, out var indexMid) || !Joint(hand, XRHandJointID.LittleProximal, out var littleBase) ||
                !Joint(hand, XRHandJointID.Palm, out var palm))
                return p;

            p.Tracked = true;
            p.WristPos = wrist;

            // Pinch, with slack so it does not flicker at the threshold. Measured on the raw joints: smoothing would delay it.
            float gap = Vector3.Distance(indexTip, thumbTip);
            s.Pinching = s.Pinching ? gap < 0.035f : gap < 0.016f;
            p.Primary = p.Grab = s.Pinching;
            p.PinchGap = gap;
            p.ThumbTip = thumbTip;

            // Smoothed points: hand tracking jitters a few millimetres, enough to pick the wrong snap point.
            float t = Time.unscaledTime;
            p.Tip = s.TipFilter.Filter(indexTip, t);
            p.HoldPoint = s.PinchFilter.Filter((indexTip + thumbTip) * 0.5f, t);

            var fingerDir = (indexTip - indexMid).normalized;
            p.IndexExtended = Vector3.Dot((indexMid - indexBase).normalized, fingerDir) > 0.6f;
            var handForward = (indexBase - wrist).normalized;
            p.Rotation = Quaternion.LookRotation(handForward, Vector3.up);

            // Out of the palm. From joints, so it does not depend on a joint-orientation convention.
            var palmNormal = Vector3.Cross(indexBase - wrist, littleBase - wrist).normalized * (s.Left ? 1f : -1f);
            p.PalmUp = palmNormal.y > 0.6f;

            bool othersCurled = Curled(hand, XRHandJointID.MiddleTip, palm) && Curled(hand, XRHandJointID.RingTip, palm) && Curled(hand, XRHandJointID.LittleTip, palm);
            bool indexCurled = Vector3.Distance(indexTip, palm) < 0.075f;

            // Pointing: index out, not pinching. A short ray then shows near the board.
            p.RayValid = p.IndexExtended && !s.Pinching;
            p.Ray = new Ray(p.Tip, fingerDir);

            // Thumbs-up: thumb up, all fingers curled, held for a moment.
            bool thumbUp = false;
            if (Joint(hand, XRHandJointID.ThumbProximal, out var thumbBase))
                thumbUp = (thumbTip - thumbBase).normalized.y > 0.65f && Vector3.Distance(thumbTip, indexBase) > 0.045f;
            if (thumbUp && othersCurled && indexCurled)
            {
                if (s.ThumbsUpSince < 0f) s.ThumbsUpSince = Time.unscaledTime;
                p.ThumbsUp = Time.unscaledTime - s.ThumbsUpSince > 0.45f;
            }
            else s.ThumbsUpSince = -1f;

            return p;
        }

        bool Curled(XRHand hand, XRHandJointID tip, Vector3 palm) => Joint(hand, tip, out var pos) && Vector3.Distance(pos, palm) < 0.07f;

        // ------------------------------------------------------------------ Desktop fallback

        PointerInput ReadMouse()
        {
            var camera = head != null ? head.GetComponent<Camera>() : Camera.main;
            if (camera == null || Mouse.current == null) return default;
            var ray = camera.ScreenPointToRay(Mouse.current.position.ReadValue());
            bool held = m_MouseButton.IsPressed();
            var p = new PointerInput
            {
                Tracked = true, IsMouse = true,
                Tip = ray.origin, HoldPoint = ray.GetPoint(0.4f), WristPos = ray.origin,
                Rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(ray.direction, Vector3.up).normalized + Vector3.forward * 0.001f, Vector3.up),
                Ray = ray, RayValid = true,
                Primary = held, Grab = held,
                PrimaryDown = held && !m_R.PrimaryHeld, PrimaryUp = !held && m_R.PrimaryHeld,
                GrabDown = held && !m_R.GrabHeld, GrabUp = !held && m_R.GrabHeld,
                ConfirmDown = m_ConfirmKey.WasPressedThisFrame(),
                PingDown = m_PingButton.WasPressedThisFrame(),
                IndexExtended = true,
            };
            m_R.PrimaryHeld = m_R.GrabHeld = held;
            return p;
        }

        /// <summary>Plays a pattern from GameConfig.haptics on one controller (does nothing with bare hands).</summary>
        public void Buzz(bool left, HapticPattern pattern)
        {
            if (Desktop || pattern == null || pattern.amplitude <= 0f) return;
            if (pattern.pulses <= 1) { Buzz(left, pattern.amplitude, pattern.duration); return; }
            StartCoroutine(Pulses(left, pattern));
        }

        /// <summary>The same pattern on both controllers, for things that concern the whole group (test passed or failed).</summary>
        public void BuzzBoth(HapticPattern pattern)
        {
            Buzz(true, pattern);
            Buzz(false, pattern);
        }

        System.Collections.IEnumerator Pulses(bool left, HapticPattern pattern)
        {
            for (int i = 0; i < pattern.pulses; i++)
            {
                Buzz(left, Mathf.Clamp01(pattern.amplitude + pattern.rise * i), pattern.duration);
                yield return new WaitForSecondsRealtime(pattern.duration + pattern.gap);
            }
        }

        /// <summary>A short pulse on the controller (does nothing with bare hands).</summary>
        public void Buzz(bool left, float amplitude = 0.4f, float duration = 0.03f)
        {
            if (Desktop) return;
            var side = left ? m_L : m_R;
            if (side.Device is XRControllerWithRumble rumble && side.Source == "IS")
            {
                rumble.SendImpulse(amplitude, duration);
                return;
            }
            var device = InputDevices.GetDeviceAtXRNode(left ? XRNode.LeftHand : XRNode.RightHand);
            if (device.isValid) device.SendHapticImpulse(0, amplitude, duration);
        }
    }

    /// <summary>
    /// One Euro filter (Casiez et al. 2012): strong smoothing when the hand is still, little lag when it moves fast.
    /// </summary>
    public class OneEuro
    {
        public float MinCutoff = 1.2f, Beta = 6f, DerivativeCutoff = 1f;
        Vector3 m_Value, m_Speed;
        float m_Time = -1f;

        public Vector3 Filter(Vector3 value, float time)
        {
            float dt = time - m_Time;
            if (m_Time < 0f || dt <= 0f || dt > 0.25f)
            {
                m_Time = time;
                m_Value = value;
                m_Speed = Vector3.zero;
                return value;
            }
            m_Time = time;
            var speed = (value - m_Value) / dt;
            m_Speed = Vector3.Lerp(m_Speed, speed, Alpha(DerivativeCutoff, dt));
            float cutoff = MinCutoff + Beta * m_Speed.magnitude;
            m_Value = Vector3.Lerp(m_Value, value, Alpha(cutoff, dt));
            return m_Value;
        }

        static float Alpha(float cutoff, float dt)
        {
            float tau = 1f / (2f * Mathf.PI * cutoff);
            return 1f / (1f + tau / dt);
        }
    }
}
