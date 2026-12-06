using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// Each player places their own copy of the board: it starts floating in front of them, they grab it to move, turn and
    /// raise it, and a pin button locks it. No room scanning, anchors or online services, and the position is never saved
    /// or sent: only "pinned yes/no" goes to the host.
    /// </summary>
    public class BoardPlacement : MonoBehaviour
    {
        public HandInput input;
        [Tooltip("Where the board first appears, relative to the head: metres forward and down.")]
        public float startForward = 0.5f, startDown = 0.38f;

        public bool Pinned { get; private set; }
        public bool Dragging { get; private set; }

        Transform m_Board;
        BoardHud m_Hud;
        bool m_Placed, m_Reported, m_ReportedValue;
        float m_Waited;
        Vector3 m_Offset, m_TargetPos;
        float m_YawOffset, m_TargetYaw, m_RayDistance;
        bool m_Direct;

        void Update()
        {
            if (m_Board == null)
            {
                if (BoardState.Instance == null) return;
                m_Board = BoardState.Instance.transform;
                m_Hud = m_Board.GetComponent<BoardHud>();
            }

            if (!m_Placed)
            {
                // Wait until the headset reports a pose, so "in front of you" is right.
                m_Waited += Time.unscaledDeltaTime;
                bool headReady = input.Desktop || input.head.localPosition.sqrMagnitude > 0.0001f || m_Waited > 2f;
                if (!headReady) return;
                PlaceInFront();
                m_Placed = true;
                if (input.Desktop) SetPinned(true);
            }

            if (m_Hud != null)
            {
                m_Hud.SetPinned(Pinned);
                m_Hud.LocalBanner = Pinned ? "" : "Move mode: pinch (or grip) the board and move it. Press Pin when it sits right.";
            }

            if (Dragging)
            {
                float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 18f);
                m_Board.position = Vector3.Lerp(m_Board.position, m_TargetPos, k);
                m_Board.rotation = Quaternion.Slerp(m_Board.rotation, Quaternion.Euler(0f, m_TargetYaw, 0f), k);
            }

            // Tell the host once connected (and again after a reconnect).
            var session = SessionManager.Instance;
            bool online = session != null && session.IsSpawned && !session.IsServer;
            if (!online) m_Reported = false;
            else if (!m_Reported || m_ReportedValue != Pinned)
            {
                m_Reported = true;
                m_ReportedValue = Pinned;
                session.ReportPinnedRpc(Pinned);
            }
        }

        /// <summary>Puts the board in front of the player, level, at a height that works seated.</summary>
        public void PlaceInFront()
        {
            if (m_Board == null || input == null || input.head == null) return;
            var head = input.head;
            if (input.Desktop)
            {
                // No headset: look down at the board like a seated player would.
                head.localRotation = Quaternion.Euler(42f, 0f, 0f);
                m_Board.position = head.position + new Vector3(0f, -0.46f, 0.40f);
                m_Board.rotation = Quaternion.identity;
                return;
            }
            var forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            forward = forward.sqrMagnitude < 0.001f ? Vector3.forward : forward.normalized;
            m_Board.position = head.position + forward * startForward + Vector3.down * startDown;
            m_Board.rotation = Quaternion.LookRotation(forward, Vector3.up);
        }

        public void TogglePin() => SetPinned(!Pinned);

        void SetPinned(bool pinned)
        {
            Pinned = pinned;
            if (pinned) EndDrag();
        }

        static float Yaw(PointerInput p) => (p.IsHand ? p.Rotation : Quaternion.LookRotation(Vector3.ProjectOnPlane(p.Ray.direction, Vector3.up) + Vector3.forward * 1e-4f)).eulerAngles.y;

        Vector3 Anchor(PointerInput p) => m_Direct ? p.HoldPoint : p.Ray.GetPoint(m_RayDistance);

        /// <param name="direct">The hand or controller touches the board; otherwise it holds it at the end of its ray.</param>
        public void BeginDrag(PointerInput p, bool direct, float rayDistance)
        {
            if (Pinned || m_Board == null) return;
            Dragging = true;
            m_Direct = direct;
            m_RayDistance = Mathf.Clamp(rayDistance, 0.1f, 1.5f);
            float yaw = Yaw(p);
            m_Offset = Quaternion.Euler(0f, -yaw, 0f) * (m_Board.position - Anchor(p));
            m_YawOffset = Mathf.DeltaAngle(yaw, m_Board.eulerAngles.y);
            m_TargetPos = m_Board.position;
            m_TargetYaw = m_Board.eulerAngles.y;
        }

        public void Drag(PointerInput p)
        {
            if (!Dragging) return;
            float yaw = Yaw(p);
            m_TargetPos = Anchor(p) + Quaternion.Euler(0f, yaw, 0f) * m_Offset;
            m_TargetYaw = yaw + m_YawOffset;
        }

        public void EndDrag() => Dragging = false;
    }
}
