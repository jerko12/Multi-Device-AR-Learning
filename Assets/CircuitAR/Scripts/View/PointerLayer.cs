using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// Shows where every player points: a small dot in their colour at the exact spot, and a soft outline around the
    /// part or snap point under it. Each board stands somewhere else, so a real finger cannot do this.
    /// Dots fade 0.5 s after a player stops pointing. Two players on the same target share the outline, half each.
    /// </summary>
    [RequireComponent(typeof(BoardState))]
    public class PointerLayer : MonoBehaviour
    {
        const int Seats = 4;
        const int OutlinePoints = 40;

        class Pointer
        {
            public Transform Dot;
            public LineRenderer Outline;
            public Vector2 Pos, ShownPos;
            public int PartId = -1, Node = -1;
            public float LastSeen = -10f, Visible;
            public long ShapeKey = -1;
        }

        BoardState m_Board;
        readonly Pointer[] m_Pointers = new Pointer[Seats];
        int m_LocalSeat = -1;

        void Awake() => m_Board = GetComponent<BoardState>();

        void Start()
        {
            var config = m_Board.Config;
            for (int seat = 0; seat < Seats; seat++)
            {
                var color = config.SeatColor(seat);
                var p = new Pointer();
                p.Dot = Shapes.Primitive(PrimitiveType.Sphere, transform, "Pointer Dot " + GameConfig.SeatCode(seat), Vector3.zero,
                    Vector3.one * 0.013f, color, VisualKit.Instance.unlit).transform;
                p.Outline = Shapes.Line(transform, "Pointer Outline " + GameConfig.SeatCode(seat), 0.0032f, color);
                p.Outline.transform.localRotation = Shapes.OnSurface;
                p.Outline.transform.localPosition = new Vector3(0f, 0.0016f, 0f);
                p.Dot.gameObject.SetActive(false);
                p.Outline.gameObject.SetActive(false);
                m_Pointers[seat] = p;
            }
            m_Board.PointerMoved += OnPointerMoved;
            m_Board.Pinged += OnPinged;
        }

        void OnDestroy()
        {
            if (m_Board != null) m_Board.PointerMoved -= OnPointerMoved;
            if (m_Board != null) m_Board.Pinged -= OnPinged;
        }

        // ------------------------------------------------------------------ Ping: "look here"

        float PingSeconds => Mathf.Max(0.3f, m_Board.Config.pingSeconds);

        /// <summary>
        /// Two rings in the pinger's colour grow out from the spot and fade, and a short upright marker with a ball
        /// rises and sinks, so the ping is visible from any angle. A soft two-note sound comes from the spot.
        /// </summary>
        void OnPinged(int seat, Vector2 pos)
        {
            var color = m_Board.Config.SeatColor(seat);
            var root = new GameObject("Ping " + GameConfig.SeatCode(seat)).transform;
            root.SetParent(transform, false);
            root.localPosition = BoardLayout.Local(pos, 0.002f);

            for (int k = 0; k < 2; k++)
            {
                var ring = Shapes.Line(root, "Ring", 0.004f, color, true);
                ring.transform.localRotation = Shapes.OnSurface;
                const int points = 40;
                ring.positionCount = points;
                for (int i = 0; i < points; i++)
                {
                    float angle = i / (float)points * Mathf.PI * 2f;
                    ring.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f));
                }
                float delay = k * 0.3f;
                ring.transform.localScale = Vector3.one * 0.005f;
                ring.widthMultiplier = 0f;
                float start = Time.unscaledTime + delay;
                StartCoroutine(GrowRing(ring, start, PingSeconds - delay));
            }

            var marker = new GameObject("Marker").transform;
            marker.SetParent(root, false);
            var stem = Shapes.Primitive(PrimitiveType.Cylinder, marker, "Stem", new Vector3(0f, 0.025f, 0f), new Vector3(0.003f, 0.025f, 0.003f), color, VisualKit.Instance.unlit);
            var ball = Shapes.Primitive(PrimitiveType.Sphere, marker, "Ball", new Vector3(0f, 0.052f, 0f), Vector3.one * 0.014f, color, VisualKit.Instance.unlit);
            marker.localScale = new Vector3(1f, 0.01f, 1f);
            Anim.Run(marker, PingSeconds, t =>
            {
                // Up quickly, hold, sink at the end.
                float up = Mathf.Clamp01(t * 5f) * (1f - Mathf.Clamp01((t - 0.75f) * 4f));
                marker.localScale = new Vector3(1f, Mathf.Max(0.01f, up), 1f);
            }, () => { if (root != null) Destroy(root.gameObject); });

            Sfx.Play(Sound.Ping, transform.TransformPoint(root.localPosition), 0.7f);
        }

        System.Collections.IEnumerator GrowRing(LineRenderer ring, float start, float duration)
        {
            while (ring != null)
            {
                float t = (Time.unscaledTime - start) / duration;
                if (t >= 1f) { ring.gameObject.SetActive(false); yield break; }
                if (t >= 0f)
                {
                    float e = Anim.EaseOut(t);
                    ring.transform.localScale = Vector3.one * Mathf.Lerp(0.008f, 0.07f, e);
                    ring.widthMultiplier = 0.005f * (1f - t);
                }
                yield return null;
            }
        }

        void OnPointerMoved(int seat, Vector2 pos, int partId, int node)
        {
            // Our own pointer is drawn straight away by ShowLocal; ignore the echo from the host.
            if (seat == m_LocalSeat && Time.unscaledTime - m_Pointers[seat].LastSeen < 0.3f) return;
            Set(seat, pos, partId, node);
        }

        /// <summary>Draw this player's own pointer without waiting for the network.</summary>
        public void ShowLocal(int seat, Vector2 pos, int partId, int node)
        {
            m_LocalSeat = seat;
            Set(seat, pos, partId, node);
        }

        void Set(int seat, Vector2 pos, int partId, int node)
        {
            if (seat < 0 || seat >= Seats || m_Pointers[seat] == null) return;
            var p = m_Pointers[seat];
            if (Time.unscaledTime - p.LastSeen > 1f) p.ShownPos = pos;
            p.Pos = pos;
            p.PartId = partId;
            p.Node = partId >= 0 ? -1 : node;
            p.LastSeen = Time.unscaledTime;
        }

        void LateUpdate()
        {
            float fade = m_Board.Config.pointerFadeSeconds;
            float now = Time.unscaledTime;

            for (int seat = 0; seat < Seats; seat++)
            {
                var p = m_Pointers[seat];
                if (p == null) continue;
                bool active = now - p.LastSeen < fade;
                p.Visible = Mathf.MoveTowards(p.Visible, active ? 1f : 0f, Time.unscaledDeltaTime / 0.15f);
                bool show = p.Visible > 0.01f;
                if (p.Dot.gameObject.activeSelf != show) p.Dot.gameObject.SetActive(show);

                bool hasTarget = show && (p.PartId >= 0 || p.Node >= 0) && (p.PartId < 0 || TryGetPart(p.PartId, out _));
                if (p.Outline.gameObject.activeSelf != hasTarget) p.Outline.gameObject.SetActive(hasTarget);
                if (!show) { p.ShapeKey = -1; continue; }

                // Network updates arrive 10 times per second: glide between them.
                p.ShownPos = Vector2.Lerp(p.ShownPos, p.Pos, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 25f));
                p.Dot.localPosition = BoardLayout.Local(p.ShownPos, 0.03f);
                p.Dot.localScale = Vector3.one * (0.013f * Anim.EaseOut(p.Visible));
                p.Outline.widthMultiplier = 0.0032f * p.Visible;
                if (hasTarget) UpdateOutline(seat, p);
            }
        }

        void UpdateOutline(int seat, Pointer p)
        {
            // How many players point at this same target, and which share is ours?
            int sharers = 0, index = 0;
            for (int other = 0; other < Seats; other++)
            {
                var q = m_Pointers[other];
                if (q == null || q.Visible <= 0.01f || q.PartId != p.PartId || q.Node != p.Node) continue;
                if (other < seat) index++;
                sharers++;
            }
            sharers = Mathf.Max(1, sharers);

            Part part = default;
            bool isPart = p.PartId >= 0 && TryGetPart(p.PartId, out part);
            long key = (isPart ? 1L : 0L) | ((long)(isPart ? part.A : p.Node) << 1) | ((long)(isPart ? part.B : 0) << 9) |
                       ((long)sharers << 17) | ((long)index << 21) | ((long)(isPart ? (int)part.Type : 0) << 25);
            if (key == p.ShapeKey) return;
            p.ShapeKey = key;

            Vector2 centre, axis;
            float halfLength, halfWidth;
            if (isPart)
            {
                Vector2 a = BoardLayout.NodePos(part.A), b = BoardLayout.NodePos(part.B);
                centre = (a + b) * 0.5f;
                axis = (b - a).normalized;
                float length = Vector2.Distance(a, b);
                halfLength = part.Type == PartType.Wire || part.Type == PartType.Voltmeter ? length * 0.5f + 0.012f : Mathf.Min(length * 0.5f, PartView.BodyLength * 0.5f + 0.01f);
                halfWidth = part.Type == PartType.Wire ? 0.012f : 0.019f;
            }
            else
            {
                centre = BoardLayout.NodePos(p.Node); axis = Vector2.right; halfLength = halfWidth = 0.017f;
            }

            // A rounded rectangle; each sharer draws its own stretch of the perimeter.
            var normal = new Vector2(-axis.y, axis.x);
            float from = index / (float)sharers, to = (index + 1) / (float)sharers;
            p.Outline.loop = sharers == 1;
            int count = sharers == 1 ? OutlinePoints : OutlinePoints / sharers + 1;
            p.Outline.positionCount = count;
            for (int i = 0; i < count; i++)
            {
                float t = sharers == 1 ? i / (float)count : Mathf.Lerp(from, to, i / (float)(count - 1));
                float angle = t * Mathf.PI * 2f;
                float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
                const float roundness = 0.4f;
                var point = centre + axis * (halfLength * Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), roundness))
                                   + normal * (halfWidth * Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), roundness));
                p.Outline.SetPosition(i, new Vector3(point.x, -point.y, 0f));
            }
        }

        /// <summary>During the practice the local pointer points at this player's private board.</summary>
        bool TryGetPart(int id, out Part part)
        {
            var practice = PracticeBoard.Instance;
            return practice != null && practice.Active ? practice.TryGet(id, out part) : m_Board.TryGet(id, out part);
        }
    }
}
