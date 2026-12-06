using System.Collections;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// A see-through hand that shows how each action is done: touch a dot and draw a wire, pinch a part from the shelf
    /// and let go on the board, tap a part to change it, pinch a part and drop it off the board.
    /// Players on controllers see a controller instead, with the trigger or grip lighting up.
    /// Local only: the tutorial sends each step to every headset (<see cref="GameFlow"/>), the personal
    /// "How to use" replay and the first-placement tip call it directly. Nothing about the hand is synced or logged.
    /// The tool guide puts a second one on its mini board (any transform laid out in board coordinates works).
    /// </summary>
    public class DemoHand : MonoBehaviour
    {
        // Gesture timing, in seconds. The part appears at the end of the lead (see LeadTime).
        const float Approach = 0.8f, Press = 0.3f, Drag = 1.1f, Lift = 0.25f, Grip = 0.35f, Carry = 1.1f, Lower = 0.35f;
        const float Hover = 0.05f;

        static readonly Color Skin = new Color(0.78f, 0.85f, 0.97f, 0.58f); // see-through, but visible on the light board
        static readonly Color SkinTip = new Color(1f, 0.93f, 0.72f, 0.75f);
        static readonly Color Body = new Color(0.22f, 0.23f, 0.26f, 0.55f);
        static readonly Color ButtonIdle = new Color(0.62f, 0.64f, 0.67f, 0.7f);
        static readonly Vector3 DefaultPark = new Vector3(0.38f, 0.1f, -0.08f); // beside the board on the right, in board coordinates

        /// <summary>Where the hand rests between gestures, in board coordinates.</summary>
        [System.NonSerialized] public Vector3 Park = DefaultPark;
        /// <summary>Where it picks up a part when there is no tool shelf (the guide's mini board).</summary>
        [System.NonSerialized] public Vector2 PickSpot = new Vector2(0f, -0.26f);
        /// <summary>Size of the hand (around the index fingertip). Larger on the guide's small board, so it is easy to see.</summary>
        [System.NonSerialized] public float HandScale = 1f;

        /// <summary>Seconds from the start of a step's gesture until the moment the step takes effect on the board.</summary>
        public static float LeadTime(DemoStep step)
        {
            switch (step.op)
            {
                case DemoOp.Place: return step.type == PartType.Wire ? Approach + Press + Drag + Lift : Approach + Grip + Carry + Lower;
                case DemoOp.Adjust: return Approach + Press;
                case DemoOp.Remove: return Approach + Grip;
                default: return 0f;
            }
        }

        BoardState m_Board;
        HandInput m_Input;
        ToolShelf m_Shelf;
        Transform m_Root, m_Hand, m_HandModel, m_Controller, m_Carry;
        Renderer m_Trigger, m_GripButton;
        LineRenderer m_Line;
        Coroutine m_Run;
        float m_IdleSince;
        bool m_UseController;

        // Hand rig: index, middle, ring, little; three joints each. Thumb: two joints aimed at a target.
        readonly Transform[][] m_Fingers = new Transform[4][];
        static readonly float[] Splay = { -4f, 0f, 4f, 9f };
        Transform m_IndexTip, m_ThumbRoot, m_ThumbMid, m_ThumbTip;
        Transform m_ThumbSeg1, m_ThumbSeg2;
        const float Thumb1 = 0.034f, Thumb2 = 0.03f;
        Pose m_Pose = Pose.Rest, m_PoseFrom = Pose.Rest, m_PoseTo = Pose.Rest;
        float m_PoseBlend = 1f, m_PoseSpeed = 4f;

        struct Pose
        {
            public float Index, Middle, Ring, Little; // curl 0..1
            public float Pinch;                        // thumb towards the index tip 0..1
            public float Tuck;                         // thumb tucked under the fingers (pointing) 0..1

            public static readonly Pose Rest = new Pose { Index = 0.15f, Middle = 0.25f, Ring = 0.3f, Little = 0.35f };
            public static readonly Pose Point = new Pose { Index = 0.03f, Middle = 0.85f, Ring = 0.9f, Little = 0.9f, Tuck = 1f };
            public static readonly Pose Open = new Pose { Index = 0.3f, Middle = 0.45f, Ring = 0.5f, Little = 0.55f, Pinch = 0.45f };
            public static readonly Pose Pinched = new Pose { Index = 0.42f, Middle = 0.55f, Ring = 0.6f, Little = 0.65f, Pinch = 1f };

            public static Pose Lerp(Pose a, Pose b, float t) => new Pose
            {
                Index = Mathf.Lerp(a.Index, b.Index, t), Middle = Mathf.Lerp(a.Middle, b.Middle, t),
                Ring = Mathf.Lerp(a.Ring, b.Ring, t), Little = Mathf.Lerp(a.Little, b.Little, t),
                Pinch = Mathf.Lerp(a.Pinch, b.Pinch, t), Tuck = Mathf.Lerp(a.Tuck, b.Tuck, t),
            };
        }

        public bool Playing => m_Run != null;

        void Awake() => m_Board = GetComponentInParent<BoardState>();

        void Start()
        {
            if (BoardView.IsObserver) { enabled = false; return; }
            m_Input = FindAnyObjectByType<HandInput>();
            m_Shelf = GetComponent<ToolShelf>();

            m_Root = new GameObject("Demo Hand").transform;
            m_Root.SetParent(transform, false);
            m_Hand = new GameObject("Pointer").transform;
            m_Hand.SetParent(m_Root, false);
            m_Hand.localRotation = Quaternion.Euler(42f, -18f, 0f); // fingers forward and down, coming from the right
            m_Carry = new GameObject("Carried").transform;
            m_Carry.SetParent(m_Root, false);

            BuildHand();
            BuildController();
            m_Hand.localScale = Vector3.one * HandScale;
            m_Line = Shapes.Line(m_Root, "Wire Preview", 0.006f, new Color(0.2f, 0.21f, 0.23f, 0.6f));
            m_Line.transform.localRotation = Shapes.OnSurface; // lies on the board, like the players' own wire preview
            m_Line.transform.localPosition = new Vector3(0f, 0.006f, 0f);
            m_Line.positionCount = 2;
            m_Line.enabled = false;
            m_Root.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ Build

        static GameObject Capsule(Transform parent, string name, float length, float diameter, Color color)
        {
            // A capsule from the parent's origin along +z.
            var go = Shapes.Primitive(PrimitiveType.Capsule, parent, name, new Vector3(0f, 0f, length * 0.5f),
                new Vector3(diameter, Mathf.Max(length, diameter) * 0.5f, diameter), color);
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            go.GetComponent<Renderer>().sortingOrder = 5;
            return go;
        }

        void BuildHand()
        {
            m_HandModel = new GameObject("Hand").transform;
            m_HandModel.SetParent(m_Hand, false);
            var palm = Shapes.Primitive(PrimitiveType.Sphere, m_HandModel, "Palm", new Vector3(0.004f, 0f, -0.042f), new Vector3(0.072f, 0.024f, 0.088f), Skin);
            palm.GetComponent<Renderer>().sortingOrder = 5;

            float[] x = { -0.024f, -0.007f, 0.01f, 0.026f };
            float[][] length = { new[] { 0.042f, 0.025f, 0.02f }, new[] { 0.046f, 0.028f, 0.021f }, new[] { 0.043f, 0.026f, 0.02f }, new[] { 0.034f, 0.02f, 0.018f } };
            float[] width = { 0.017f, 0.0175f, 0.016f, 0.014f };
            for (int f = 0; f < 4; f++)
            {
                var joints = new Transform[3];
                Transform parent = m_HandModel;
                var at = new Vector3(x[f], 0f, -0.004f);
                for (int j = 0; j < 3; j++)
                {
                    var joint = new GameObject("Joint").transform;
                    joint.SetParent(parent, false);
                    joint.localPosition = at;
                    if (j == 0) joint.localRotation = Quaternion.Euler(0f, Splay[f], 0f);
                    Capsule(joint, "Segment", length[f][j], width[f] * (1f - j * 0.08f), f == 0 && j == 2 ? SkinTip : Skin);
                    joints[j] = joint;
                    parent = joint;
                    at = new Vector3(0f, 0f, length[f][j]);
                }
                m_Fingers[f] = joints;
                if (f == 0)
                {
                    m_IndexTip = new GameObject("Index Tip").transform;
                    m_IndexTip.SetParent(joints[2], false);
                    m_IndexTip.localPosition = new Vector3(0f, -0.002f, length[0][2] + 0.004f);
                }
            }

            m_ThumbRoot = new GameObject("Thumb Root").transform;
            m_ThumbRoot.SetParent(m_HandModel, false);
            m_ThumbRoot.localPosition = new Vector3(-0.03f, -0.008f, -0.05f);
            var metacarpal = Shapes.Primitive(PrimitiveType.Sphere, m_ThumbRoot, "Thumb Base", Vector3.zero, Vector3.one * 0.024f, Skin);
            metacarpal.GetComponent<Renderer>().sortingOrder = 5;
            m_ThumbSeg1 = new GameObject("Thumb 1").transform;
            m_ThumbSeg1.SetParent(m_ThumbRoot, false);
            Capsule(m_ThumbSeg1, "Segment", Thumb1, 0.019f, Skin);
            m_ThumbMid = new GameObject("Thumb Mid").transform;
            m_ThumbMid.SetParent(m_ThumbSeg1, false);
            m_ThumbMid.localPosition = new Vector3(0f, 0f, Thumb1);
            m_ThumbSeg2 = m_ThumbMid;
            Capsule(m_ThumbSeg2, "Segment", Thumb2, 0.017f, Skin);
            m_ThumbTip = new GameObject("Thumb Tip").transform;
            m_ThumbTip.SetParent(m_ThumbSeg2, false);
            m_ThumbTip.localPosition = new Vector3(0f, 0f, Thumb2);
        }

        void BuildController()
        {
            m_Controller = new GameObject("Controller").transform;
            m_Controller.SetParent(m_Hand, false);
            // Tip of the controller at the origin, handle up and back towards the player.
            var body = Capsule(m_Controller, "Body", 0.11f, 0.034f, Body);
            body.transform.localPosition = new Vector3(0f, 0f, -0.055f);
            var ring = Shapes.Primitive(PrimitiveType.Cylinder, m_Controller, "Ring", new Vector3(0f, 0.022f, -0.095f), new Vector3(0.075f, 0.004f, 0.075f), Body);
            ring.transform.localRotation = Quaternion.Euler(-30f, 0f, 0f);
            m_Trigger = Shapes.Primitive(PrimitiveType.Cube, m_Controller, "Trigger", new Vector3(0f, -0.02f, -0.03f), new Vector3(0.012f, 0.012f, 0.02f), ButtonIdle).GetComponent<Renderer>();
            m_GripButton = Shapes.Primitive(PrimitiveType.Cube, m_Controller, "Grip", new Vector3(0.018f, -0.006f, -0.075f), new Vector3(0.008f, 0.02f, 0.03f), ButtonIdle).GetComponent<Renderer>();
            foreach (var r in m_Controller.GetComponentsInChildren<Renderer>()) r.sortingOrder = 5;
        }

        // ------------------------------------------------------------------ Public

        /// <summary>Shows one tutorial step with the hand. The step itself is applied by whoever runs the demo.</summary>
        public void Play(DemoOp op, PartType type, int a, int b, float value, bool flag)
        {
            if (!enabled || m_Root == null || a < 0 || LeadTime(new DemoStep { op = op, type = type }) <= 0f) return;
            if (b < 0) b = a;
            Begin(Gesture(op, type, a, b, new Part { Type = type, A = (byte)a, B = (byte)b, Value = value, Flag = flag, Owner = -1 }));
        }

        /// <summary>The first-placement tip: the hand taps this part once (nothing changes).</summary>
        public void PlayTap(Part part)
        {
            if (!enabled || m_Root == null) return;
            Begin(TapTwice(part));
        }

        public void Stop()
        {
            if (m_Run != null) StopCoroutine(m_Run);
            m_Run = null;
            ClearCarry();
            if (m_Line != null) m_Line.enabled = false;
            if (m_Root != null) m_Root.gameObject.SetActive(false);
        }

        void Begin(IEnumerator gesture)
        {
            if (m_Run != null) StopCoroutine(m_Run);
            ClearCarry();
            m_Line.enabled = false;
            m_UseController = UsesControllers();
            m_HandModel.gameObject.SetActive(!m_UseController);
            m_Controller.gameObject.SetActive(m_UseController);
            if (!m_Root.gameObject.activeSelf)
            {
                m_Root.gameObject.SetActive(true);
                m_Hand.localPosition = Park;
                SetPose(Pose.Rest, 100f);
                ApplyPose(Pose.Rest);
                Anim.Pop(m_Hand, 0.2f, 0.5f);
            }
            m_Run = StartCoroutine(Run(gesture));
        }

        IEnumerator Run(IEnumerator gesture)
        {
            yield return gesture;
            m_Run = null;
            m_IdleSince = Time.time;
        }

        bool UsesControllers()
        {
            if (m_Input == null || m_Input.Desktop) return false;
            var right = m_Input.Right;
            var left = m_Input.Left;
            if (right.Tracked) return !right.IsHand;
            if (left.Tracked) return !left.IsHand;
            return false;
        }

        // ------------------------------------------------------------------ Gestures

        IEnumerator Gesture(DemoOp op, PartType type, int a, int b, Part part)
        {
            Vector3 up = Vector3.up;
            Vector3 pa = BoardLayout.Local(BoardLayout.NodePos(a)), pb = BoardLayout.Local(BoardLayout.NodePos(b));
            Vector3 centre = type == PartType.Voltmeter && op == DemoOp.Remove ? BoardLayout.Local(BoardLayout.MeterBodyPos(a, b)) : (pa + pb) * 0.5f;
            switch (op)
            {
                case DemoOp.Place when type == PartType.Wire:
                    // Touch the first dot, slide to the second, lift.
                    yield return Move(pa + up * Hover, Approach, Pose.Point);
                    Button(m_Trigger, true);
                    yield return Move(pa + up * 0.003f, Press, Pose.Point);
                    m_Line.enabled = true;
                    yield return Move(pb + up * 0.003f, Drag, Pose.Point, () =>
                    {
                        var h = m_Hand.localPosition;
                        m_Line.SetPosition(0, new Vector3(pa.x, -pa.z, 0f));
                        m_Line.SetPosition(1, new Vector3(h.x, -h.z, 0f));
                    });
                    m_Line.enabled = false;
                    Button(m_Trigger, false);
                    yield return Move(pb + up * Hover, Lift, Pose.Point);
                    break;

                case DemoOp.Place:
                    // Pinch the part on the shelf, carry it over, let go just above its spot.
                    var shelf = m_Shelf != null && m_Shelf.ItemBoardPos(type, part.Value, out var s) ? s : BoardLayout.Local(PickSpot);
                    yield return Move(shelf + up * Hover, Approach, Pose.Open);
                    yield return Move(shelf + up * 0.014f, Grip * 0.5f, Pose.Open);
                    Button(m_GripButton, true);
                    yield return Move(shelf + up * 0.014f, Grip * 0.5f, Pose.Pinched);
                    Pick(part);
                    var spot = type == PartType.Voltmeter ? centre + new Vector3(0f, 0f, 0.03f) : centre;
                    yield return Move(spot + up * 0.06f, Carry, Pose.Pinched);
                    yield return Move(spot + up * 0.016f, Lower * 0.6f, Pose.Pinched);
                    Button(m_GripButton, false);
                    yield return Move(spot + up * 0.016f, Lower * 0.4f, Pose.Open);
                    ClearCarry();
                    break;

                case DemoOp.Adjust:
                    // Cells: poke the flip icon beside the body. Others: poke the part itself.
                    var touch = PokeSpot(part);
                    yield return Move(touch + up * Hover, Approach, Pose.Point);
                    Button(m_Trigger, true);
                    yield return Move(touch, Press, Pose.Point);
                    Button(m_Trigger, false);
                    yield return Move(touch + up * Hover, 0.25f, Pose.Point);
                    break;

                case DemoOp.Remove:
                    // Pinch it, carry it off the front edge, let go.
                    yield return Move(centre + up * Hover, Approach, Pose.Open);
                    Button(m_GripButton, true);
                    yield return Move(centre + up * 0.014f, Grip, Pose.Pinched);
                    Pick(part);
                    var off = new Vector3(Mathf.Clamp(centre.x, -0.2f, 0.2f) + 0.12f, 0.06f, -BoardLayout.Depth * 0.5f - 0.17f);
                    yield return Move(off, 1f, Pose.Pinched);
                    Button(m_GripButton, false);
                    yield return Move(off + up * 0.02f, 0.3f, Pose.Open);
                    ClearCarry();
                    break;
            }
            yield return Move(Park, 0.6f, Pose.Rest);
        }

        /// <summary>Where a poke changes this part: a cell's flip icon, otherwise the top of the body.</summary>
        static Vector3 PokeSpot(Part part) => PartView.HasFlipIcon(part.Type)
            ? BoardLayout.Local(PartView.FlipIconPos(part), 0.009f)
            : (BoardLayout.Local(BoardLayout.NodePos(part.A)) + BoardLayout.Local(BoardLayout.NodePos(part.B))) * 0.5f + Vector3.up * 0.02f;

        IEnumerator TapTwice(Part part)
        {
            Vector3 up = Vector3.up;
            var centre = PokeSpot(part);
            yield return Move(centre + up * Hover, Approach, Pose.Point);
            for (int i = 0; i < 2; i++)
            {
                Button(m_Trigger, true);
                yield return Move(centre, Press, Pose.Point);
                Button(m_Trigger, false);
                yield return Move(centre + up * 0.035f, 0.3f, Pose.Point);
            }
            yield return Move(Park, 0.6f, Pose.Rest);
        }

        IEnumerator Move(Vector3 to, float seconds, Pose pose, System.Action during = null)
        {
            var from = m_Hand.localPosition;
            SetPose(pose, 1f / Mathf.Max(0.05f, seconds * 0.8f));
            for (float t = 0f; t < seconds; t += Time.deltaTime)
            {
                float e = Mathf.SmoothStep(0f, 1f, t / seconds);
                m_Hand.localPosition = Vector3.Lerp(from, to, e);
                during?.Invoke();
                yield return null;
            }
            m_Hand.localPosition = to;
            during?.Invoke();
        }

        void Button(Renderer button, bool pressed)
        {
            if (button != null) Shapes.Tint(button.gameObject, pressed ? Palette.GlowBright : ButtonIdle);
        }

        void Pick(Part part)
        {
            ClearCarry();
            var view = new PartView(m_Carry, part, m_Board.Config, true, true);
            view.Root.transform.localScale = Vector3.one * 0.85f;
        }

        void ClearCarry()
        {
            if (m_Carry == null) return;
            for (int i = m_Carry.childCount - 1; i >= 0; i--) Destroy(m_Carry.GetChild(i).gameObject);
        }

        // ------------------------------------------------------------------ Pose

        void SetPose(Pose pose, float speed)
        {
            m_PoseFrom = m_Pose;
            m_PoseTo = pose;
            m_PoseBlend = 0f;
            m_PoseSpeed = speed;
        }

        void LateUpdate()
        {
            if (m_Root == null || !m_Root.gameObject.activeSelf) return;
            if (m_Run == null && Time.time - m_IdleSince > 1.5f) { m_Root.gameObject.SetActive(false); return; }

            m_PoseBlend = Mathf.Min(1f, m_PoseBlend + Time.deltaTime * m_PoseSpeed);
            m_Pose = Pose.Lerp(m_PoseFrom, m_PoseTo, Mathf.SmoothStep(0f, 1f, m_PoseBlend));
            if (!m_UseController) ApplyPose(m_Pose);
            // A carried part hangs below the pinch, level with the board.
            m_Carry.localPosition = m_Hand.localPosition + Vector3.down * 0.012f;
        }

        void ApplyPose(Pose pose)
        {
            float[] curls = { pose.Index, pose.Middle, pose.Ring, pose.Little };
            float[] max = { 62f, 95f, 65f };
            for (int f = 0; f < 4; f++)
                for (int j = 0; j < 3; j++)
                {
                    var joint = m_Fingers[f][j];
                    float yaw = j == 0 ? Splay[f] : 0f;
                    joint.localRotation = Quaternion.Euler(curls[f] * max[j], yaw, 0f);
                }

            // The thumb aims its tip at a target: out to the side at rest, under the middle finger when pointing,
            // at the index tip when pinching. Two segments, solved in the plane that bends towards the palm.
            m_HandModel.localPosition = Vector3.zero;
            var model = m_HandModel;
            var indexBase = model.InverseTransformPoint(m_Fingers[0][0].position);
            var indexTip = model.InverseTransformPoint(m_IndexTip.position);
            var rest = indexBase + new Vector3(-0.038f, -0.006f, 0.028f);
            var tuck = model.InverseTransformPoint(m_Fingers[1][1].position) + new Vector3(-0.004f, -0.016f, -0.004f);
            var target = Vector3.Lerp(rest, tuck, pose.Tuck);
            target = Vector3.Lerp(target, indexTip + new Vector3(-0.003f, -0.004f, 0f), pose.Pinch);
            SolveThumb(model, target);

            // Keep the index fingertip on the hand's origin: that is the point the gesture moves around.
            var tip = m_Hand.InverseTransformPoint(m_IndexTip.position);
            m_HandModel.localPosition = -tip;
        }

        void SolveThumb(Transform model, Vector3 target)
        {
            var root = model.InverseTransformPoint(m_ThumbRoot.position);
            var toTarget = target - root;
            float d = Mathf.Clamp(toTarget.magnitude, 0.01f, (Thumb1 + Thumb2) * 0.999f);
            var dir = toTarget.normalized;
            float cos = Mathf.Clamp((Thumb1 * Thumb1 + d * d - Thumb2 * Thumb2) / (2f * Thumb1 * d), -1f, 1f);
            float angle = Mathf.Acos(cos) * Mathf.Rad2Deg;
            // Bend outwards and down, away from the palm, like a real thumb.
            var pole = Vector3.ProjectOnPlane(new Vector3(-1f, -0.6f, 0f), dir).normalized;
            var axis = Vector3.Cross(dir, pole).normalized;
            var first = Quaternion.AngleAxis(-angle, axis) * dir;
            var mid = root + first * Thumb1;
            m_ThumbSeg1.rotation = model.rotation * Quaternion.LookRotation(first, Vector3.up);
            m_ThumbSeg2.rotation = model.rotation * Quaternion.LookRotation((target - mid).normalized, Vector3.up);
        }
    }
}
