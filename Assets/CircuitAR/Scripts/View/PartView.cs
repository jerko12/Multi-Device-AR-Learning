using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// The 3D look of one part: rounded, matte, a little larger than the real thing, one colour per type.
    /// Built from code so there is no art to import. The same class draws board parts, ghosts, tray items and the guide's mini board.
    /// </summary>
    public class PartView
    {
        public const float BodyLength = 0.046f;
        const float LooseLength = 0.07f;
        const float GhostAlpha = 0.55f;

        public Part Part { get; private set; }
        public readonly GameObject Root;
        /// <summary>Distance between the two ends, in metres.</summary>
        public float Length { get; private set; }

        readonly GameConfig m_Config;
        readonly bool m_Ghost, m_Loose;
        readonly Color m_Mark;
        Transform m_Frame, m_Flip, m_Lever;
        TextMeshPro m_Label, m_Reading;
        // Voltmeter probes: grip and sign of the probe at A (0) and at B (1). The + marking follows the higher voltage.
        readonly GameObject[] m_ProbeGrip = new GameObject[2];
        readonly TextMeshPro[] m_ProbeSign = new TextMeshPro[2];
        bool m_ProbesSwapped;
        readonly List<Transform> m_Dots = new List<Transform>();

        /// <param name="ghost">Translucent preview.</param>
        /// <param name="loose">Not on the board (tray, in the hand): fixed size, positioned by the caller.</param>
        /// <param name="mark">Ghost on the board: colour of the outline and end rings (the player's colour). Default teal.</param>
        public PartView(Transform parent, Part part, GameConfig config, bool ghost = false, bool loose = false, Color? mark = null)
        {
            m_Config = config;
            m_Ghost = ghost;
            m_Loose = loose;
            m_Mark = mark ?? Palette.Teal;
            Part = part;
            Root = new GameObject(part.Type + (ghost ? " (ghost)" : ""));
            Root.transform.SetParent(parent, false);
            Build();
        }

        public Vector3 WorldCentre => Root.transform.position;

        /// <summary>Takes over a changed part. Rebuilds if it moved, animates if only its value changed.</summary>
        public void Apply(Part part, bool animate)
        {
            var old = Part;
            Part = part;
            if (old.Type != part.Type || old.A != part.A || old.B != part.B)
            {
                Build();
                if (animate) Anim.Pop(Root.transform, 0.18f, 0.8f);
                return;
            }
            if (old.Value.Equals(part.Value) && old.Flag == part.Flag) return;
            UpdateState(animate);
            if (animate) Anim.Punch(Root.transform);
        }

        public void SetPart(Part part)
        {
            Part = part;
            Build();
        }

        // ------------------------------------------------------------------ Build

        Color C(Color c) => m_Ghost ? new Color(c.r, c.g, c.b, GhostAlpha) : c;

        void Build()
        {
            var root = Root.transform;
            for (int i = root.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(root.GetChild(i).gameObject);
            m_Flip = m_Lever = null;
            m_Label = m_Reading = null;
            m_ProbeGrip[0] = m_ProbeGrip[1] = null;
            m_ProbeSign[0] = m_ProbeSign[1] = null;
            m_ProbesSwapped = false;
            m_Dots.Clear();

            Vector2 pa, pb;
            if (m_Loose)
            {
                float half = LooseLength * 0.5f;
                pa = new Vector2(-half, 0f);
                pb = new Vector2(half, 0f);
            }
            else
            {
                pa = BoardLayout.NodePos(Part.A);
                pb = BoardLayout.NodePos(Part.B);
            }

            var delta = pb - pa;
            Length = delta.magnitude;
            var dir = Length > 1e-5f ? delta / Length : Vector2.right;
            var rotation = Quaternion.Euler(0f, Mathf.Atan2(-dir.y, dir.x) * Mathf.Rad2Deg, 0f);
            if (!m_Loose)
            {
                root.localPosition = BoardLayout.Local((pa + pb) * 0.5f);
                root.localRotation = rotation;
            }

            // Children of the frame keep the board's orientation, whatever way the part points.
            m_Frame = new GameObject("Frame").transform;
            m_Frame.SetParent(root, false);
            m_Frame.localRotation = m_Loose ? Quaternion.identity : Quaternion.Inverse(rotation);
            bool vertical = Mathf.Abs(dir.y) > Mathf.Abs(dir.x);

            switch (Part.Type)
            {
                case PartType.Wire: BuildWire(); break;
                case PartType.Resistor: BuildResistor(); break;
                case PartType.Battery: BuildBattery(); break;
                case PartType.Switch: BuildSwitch(); break;
                case PartType.Voltmeter: BuildVoltmeter(pa, pb); break;
                case PartType.Ammeter: BuildAmmeter(); break;
                case PartType.Diode: BuildDiode(); break;
            }

            if (Tools.Tappable(Part.Type) && Part.Type != PartType.Diode && !m_Ghost)
            {
                m_Label = vertical
                    ? Shapes.Text(m_Frame, "Label", new Vector3(0.016f, 0.0012f, 0f), Shapes.Flat, Shapes.FontLabel, "", Palette.TextDark, TextAlignmentOptions.Left, 0.06f, true)
                    : Shapes.Text(m_Frame, "Label", new Vector3(HasFlipIcon(Part.Type) && !m_Loose ? -0.014f : 0f, 0.0012f, -0.021f), Shapes.Flat, Shapes.FontLabel, "", Palette.TextDark, TextAlignmentOptions.Center, 0.07f, true);
                if (vertical) m_Label.rectTransform.pivot = new Vector2(0f, 0.5f);
            }

            // Cells and diodes: a flip icon to poke. Resistors and switches: a small touch-point badge next to the value.
            if (Tools.Tappable(Part.Type) && !m_Ghost && !m_Loose)
            {
                Transform badge;
                if (HasFlipIcon(Part.Type)) badge = BuildFlipIcon(vertical);
                else
                {
                    badge = new GameObject("Tap Badge").transform;
                    badge.SetParent(m_Frame, false);
                    badge.localPosition = vertical ? new Vector3(0.024f, 0f, -0.017f) : new Vector3(0.031f, 0f, -0.021f);
                    Shapes.Disc(badge, "Ring", Vector3.zero, 0.011f, 0.0012f, Palette.Graphite);
                    Shapes.Disc(badge, "Face", new Vector3(0f, 0.0012f, 0f), 0.0076f, 0.0006f, Palette.White);
                    Shapes.Disc(badge, "Dot", new Vector3(0f, 0.0018f, 0f), 0.0032f, 0.0006f, Palette.Amber);
                }
                s_Badges.Add(badge.gameObject);
                if (s_BadgesHidden) badge.gameObject.SetActive(false);
            }

            // Thin tick in the colour of the player who placed it: "move my blue resistor".
            if (!m_Ghost && !m_Loose && Part.Owner >= 0)
            {
                // The ammeter's case covers the usual spot: its tick goes just beyond the case.
                float side = Part.Type == PartType.Ammeter ? (vertical ? 0.031f : 0.021f) : 0.016f;
                var tickPos = Part.Type == PartType.Voltmeter
                    ? BoardLayout.Local(BoardLayout.MeterBodyPos(Part.A, Part.B) - (pa + pb) * 0.5f + new Vector2(0f, 0.021f), 0.0008f)
                    : vertical ? new Vector3(-side, 0.0008f, 0f) : new Vector3(0f, 0.0008f, side);
                var tick = Shapes.Slab(m_Frame, "Owner Tick", tickPos, vertical && Part.Type != PartType.Voltmeter ? 0.004f : 0.016f,
                    vertical && Part.Type != PartType.Voltmeter ? 0.016f : 0.004f, 0.0012f, 0.002f, m_Config.SeatColor(Part.Owner), VisualKit.Instance.unlit);
                tick.name = "Owner Tick";
            }

            if (m_Ghost && !m_Loose) BuildGhostMarks(pa, pb, vertical);
            UpdateState(false);
        }

        // ------------------------------------------------------------------ Ghost: where the part will land

        /// <summary>
        /// A ghost alone was easy to miss (usability test 4 Dec, #9: parts were placed by accident). On the board it also gets
        /// a ring on each of its two dots and an outline round its footprint, in the player's colour, gently pulsing.
        /// </summary>
        void BuildGhostMarks(Vector2 pa, Vector2 pb, bool vertical)
        {
            var mid = (pa + pb) * 0.5f;
            var lines = new List<LineRenderer>();
            foreach (var end in new[] { pa, pb })
            {
                var ring = Shapes.Line(m_Frame, "Ghost Ring", 0.0028f, m_Mark, true);
                ring.transform.localRotation = Shapes.OnSurface;
                ring.transform.localPosition = BoardLayout.Local(end - mid, 0.0016f);
                const int points = 20;
                ring.positionCount = points;
                for (int i = 0; i < points; i++)
                {
                    float angle = i / (float)points * Mathf.PI * 2f;
                    ring.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * 0.0145f);
                }
                lines.Add(ring);
            }

            if (Tools.NeedsAdjacent(Part.Type))
            {
                // Footprint outline, along the part (the root is turned with it).
                float hx = Length * 0.5f + 0.017f, hz = 0.021f;
                var outline = Shapes.Line(Root.transform, "Ghost Outline", 0.0022f, m_Mark, true);
                outline.transform.localRotation = Shapes.OnSurface;
                outline.transform.localPosition = new Vector3(0f, 0.0014f, 0f);
                outline.positionCount = 4;
                outline.SetPosition(0, new Vector3(-hx, -hz, 0f));
                outline.SetPosition(1, new Vector3(hx, -hz, 0f));
                outline.SetPosition(2, new Vector3(hx, hz, 0f));
                outline.SetPosition(3, new Vector3(-hx, hz, 0f));
                lines.Add(outline);
            }
            else if (Part.Type == PartType.Wire)
            {
                var path = Shapes.Line(Root.transform, "Ghost Path", 0.0026f, m_Mark);
                path.transform.localRotation = Shapes.OnSurface;
                path.transform.localPosition = new Vector3(0f, 0.0014f, 0f);
                path.positionCount = 2;
                float half = Mathf.Max(0f, Length * 0.5f - 0.0145f);
                path.SetPosition(0, new Vector3(-half, 0f, 0f));
                path.SetPosition(1, new Vector3(half, 0f, 0f));
                lines.Add(path);
            }

            var pulse = Root.GetComponent<GhostPulse>();
            if (pulse == null) pulse = Root.AddComponent<GhostPulse>();
            pulse.Set(lines, m_Mark);
        }

        // ------------------------------------------------------------------ Tap badges and the flip icon

        static readonly List<GameObject> s_Badges = new List<GameObject>();
        static bool s_BadgesHidden;

        /// <summary>Hides every tap badge and flip icon, for example while the demo runs (nothing should invite a touch).</summary>
        public static void HideTapBadges(bool hide)
        {
            if (hide == s_BadgesHidden) return;
            s_BadgesHidden = hide;
            s_Badges.RemoveAll(b => b == null);
            foreach (var b in s_Badges) b.SetActive(!hide);
        }

        public static bool HasFlipIcon(PartType type) => type == PartType.Battery || type == PartType.Diode;

        public const float FlipIconRadius = 0.012f;

        /// <summary>Board position of a cell's flip icon: on the player's side of the body (or to its left), clear of the dots.</summary>
        public static Vector2 FlipIconPos(Part part)
        {
            Vector2 a = BoardLayout.NodePos(part.A), b = BoardLayout.NodePos(part.B);
            var delta = b - a;
            bool vertical = Mathf.Abs(delta.y) > Mathf.Abs(delta.x);
            return (a + b) * 0.5f + (vertical ? new Vector2(-0.032f, 0f) : new Vector2(0.02f, -0.027f));
        }

        /// <summary>A round button with two curved arrows: "poke here to turn it round".</summary>
        Transform BuildFlipIcon(bool vertical)
        {
            var icon = new GameObject("Flip Icon").transform;
            icon.SetParent(m_Frame, false);
            icon.localPosition = vertical ? new Vector3(-0.032f, 0f, 0f) : new Vector3(0.02f, 0f, -0.027f);
            Shapes.Shadow(icon, new Vector3(0f, 0.0004f, 0f), 0.03f, 0.03f, 0.22f);
            Shapes.Disc(icon, "Ring", Vector3.zero, FlipIconRadius * 2f, 0.002f, Palette.Graphite);
            Shapes.Disc(icon, "Face", new Vector3(0f, 0.002f, 0f), FlipIconRadius * 2f - 0.004f, 0.003f, Palette.Teal);
            for (int half = 0; half < 2; half++)
            {
                float start = half * Mathf.PI + 0.35f, end = start + Mathf.PI - 0.7f;
                const float r = 0.0058f;
                var arc = Shapes.Line(icon, "Arrow", 0.0014f, Palette.White);
                arc.transform.localRotation = Shapes.OnSurface;
                arc.transform.localPosition = new Vector3(0f, 0.0052f, 0f);
                arc.positionCount = 10;
                for (int i = 0; i < 10; i++)
                {
                    float angle = Mathf.Lerp(start, end, i / 9f);
                    arc.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * r);
                }
                // Arrowhead at the end, pointing along the turn.
                var tip = new Vector3(Mathf.Cos(end), Mathf.Sin(end), 0f) * r;
                var along = new Vector3(-Mathf.Sin(end), Mathf.Cos(end), 0f);
                var outward = tip.normalized;
                var head = Shapes.Line(icon, "Arrow Head", 0.0014f, Palette.White);
                head.transform.localRotation = Shapes.OnSurface;
                head.transform.localPosition = new Vector3(0f, 0.0052f, 0f);
                head.positionCount = 3;
                head.SetPosition(0, tip - along * 0.0028f + outward * 0.0024f);
                head.SetPosition(1, tip);
                head.SetPosition(2, tip - along * 0.0028f - outward * 0.0024f);
            }
            return icon;
        }

        void Shadow(float width, float depth)
        {
            if (!m_Ghost && !m_Loose) Shapes.Shadow(Root.transform, new Vector3(0f, 0.0005f, 0f), width, depth);
        }

        void EndCaps()
        {
            for (int side = -1; side <= 1; side += 2)
                Shapes.Disc(Root.transform, "End", new Vector3(side * Length * 0.5f, 0f, 0f), 0.013f, 0.005f, C(Palette.Graphite));
        }

        /// <summary>Thin leads from both snap points to the body.</summary>
        void Leads()
        {
            float lead = (Length - BodyLength) * 0.5f + 0.004f;
            if (lead > 0.003f)
                for (int side = -1; side <= 1; side += 2)
                {
                    float x = side * (Length * 0.5f - lead * 0.5f);
                    Shapes.Slab(Root.transform, "Lead", new Vector3(x, 0.0008f, 0f), lead, 0.005f, 0.004f, 0.002f, C(Palette.Graphite));
                }
            EndCaps();
        }

        void BuildWire()
        {
            Shadow(Length + 0.02f, 0.03f);
            Shapes.Slab(Root.transform, "Wire", new Vector3(0f, 0.0008f, 0f), Length, 0.008f, 0.006f, 0.003f, C(Palette.Graphite));
            EndCaps();
        }

        void BuildResistor()
        {
            Shadow(BodyLength + 0.03f, 0.045f);
            Leads();
            var body = Shapes.Primitive(PrimitiveType.Capsule, Root.transform, "Body", new Vector3(0f, 0.011f, 0f),
                new Vector3(0.02f, BodyLength * 0.5f, 0.02f), C(Palette.Amber));
            body.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            for (int side = -1; side <= 1; side += 2)
            {
                var band = Shapes.Primitive(PrimitiveType.Cylinder, Root.transform, "Band", new Vector3(side * 0.008f, 0.011f, 0f),
                    new Vector3(0.0206f, 0.0018f, 0.0206f), C(Palette.AmberDark));
                band.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            }
        }

        void BuildBattery()
        {
            Shadow(BodyLength + 0.03f, 0.048f);
            Leads();
            m_Flip = new GameObject("Flip").transform;
            m_Flip.SetParent(Root.transform, false);

            var body = Shapes.Primitive(PrimitiveType.Cylinder, m_Flip, "Cell", new Vector3(-0.002f, 0.012f, 0f), new Vector3(0.022f, 0.02f, 0.022f), C(Palette.Teal));
            body.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            var cap = Shapes.Primitive(PrimitiveType.Cylinder, m_Flip, "Plus End", new Vector3(0.016f, 0.012f, 0f), new Vector3(0.0224f, 0.003f, 0.0224f), C(Palette.White));
            cap.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            var nub = Shapes.Primitive(PrimitiveType.Cylinder, m_Flip, "Plus Nub", new Vector3(0.0205f, 0.012f, 0f), new Vector3(0.009f, 0.002f, 0.009f), C(Palette.White));
            nub.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);

            if (m_Ghost) return;
            // Shape and text, not colour alone, show which way round it is.
            Shapes.Text(m_Flip, "Plus", new Vector3(0.0085f, 0.0235f, 0f), Shapes.Flat, 0.12f, "+", Palette.TextLight, TextAlignmentOptions.Center, 0.02f, true);
            Shapes.Text(m_Flip, "Minus", new Vector3(-0.012f, 0.0235f, 0f), Shapes.Flat, 0.12f, "-", Palette.TextLight, TextAlignmentOptions.Center, 0.02f, true);
        }

        void BuildSwitch()
        {
            Shadow(BodyLength + 0.03f, 0.045f);
            Leads();
            Shapes.Slab(Root.transform, "Base", new Vector3(0f, 0.0008f, 0f), BodyLength, 0.02f, 0.007f, 0.006f, C(Palette.Slate));
            for (int side = -1; side <= 1; side += 2)
                Shapes.Disc(Root.transform, "Contact", new Vector3(side * 0.015f, 0.0078f, 0f), 0.008f, 0.003f, C(Palette.White));

            m_Lever = new GameObject("Lever Pivot").transform;
            m_Lever.SetParent(Root.transform, false);
            m_Lever.localPosition = new Vector3(-0.015f, 0.0108f, 0f);
            Shapes.Slab(m_Lever, "Lever", new Vector3(0.016f, 0f, 0f), 0.036f, 0.006f, 0.004f, 0.002f, C(Palette.White));
        }

        /// <summary>Sits in the loop like a piece of wire; a small meter on top shows the current through it.</summary>
        void BuildAmmeter()
        {
            Shadow(0.07f, 0.045f);
            Leads();
            // In the frame, so the display reads the right way up whichever way the part points.
            var body = new GameObject("Meter").transform;
            body.SetParent(m_Frame, false);
            Shapes.Slab(body, "Case", new Vector3(0f, 0.0008f, 0f), 0.05f, 0.032f, 0.012f, 0.008f, C(Palette.White));
            Shapes.Slab(body, "Display", new Vector3(0f, 0.0128f, 0f), 0.044f, 0.024f, 0.0008f, 0.005f, C(Palette.Display));
            if (!m_Ghost)
                m_Reading = Shapes.Text(body, "Reading", new Vector3(0f, 0.0142f, 0f), Shapes.Flat, 0.085f, m_Loose ? "mA" : "0 mA",
                    Palette.TextLight, TextAlignmentOptions.Center, 0.042f, true);
        }

        /// <summary>
        /// A plum body with a white band at the end the current comes out (B, unless turned round), and the diode symbol on top:
        /// the triangle points the way the current may flow. The whole body turns when it is flipped.
        /// </summary>
        void BuildDiode()
        {
            Shadow(BodyLength + 0.03f, 0.04f);
            Leads();
            m_Flip = new GameObject("Flip").transform;
            m_Flip.SetParent(Root.transform, false);
            Shapes.Slab(m_Flip, "Body", new Vector3(0f, 0.0008f, 0f), 0.036f, 0.018f, 0.012f, 0.006f, C(Palette.Plum));
            Shapes.Slab(m_Flip, "Band", new Vector3(0.0125f, 0.0008f, 0f), 0.005f, 0.0184f, 0.0124f, 0.001f, C(Palette.White));

            var symbol = new GameObject("Symbol").transform;
            symbol.SetParent(m_Flip, false);
            symbol.localPosition = new Vector3(-0.003f, 0.0132f, 0f);
            symbol.localRotation = Shapes.OnSurface;
            var color = C(Palette.White);
            var triangle = Shapes.Line(symbol, "Triangle", 0.0016f, color, true);
            triangle.transform.localRotation = Quaternion.identity;
            triangle.positionCount = 3;
            triangle.SetPosition(0, new Vector3(-0.0055f, -0.005f, 0f));
            triangle.SetPosition(1, new Vector3(0.0045f, 0f, 0f));
            triangle.SetPosition(2, new Vector3(-0.0055f, 0.005f, 0f));
            var bar = Shapes.Line(symbol, "Bar", 0.0016f, color);
            bar.transform.localRotation = Quaternion.identity;
            bar.positionCount = 2;
            bar.SetPosition(0, new Vector3(0.0045f, -0.005f, 0f));
            bar.SetPosition(1, new Vector3(0.0045f, 0.005f, 0f));
        }

        void BuildVoltmeter(Vector2 pa, Vector2 pb)
        {
            var mid = (pa + pb) * 0.5f;
            var bodyPos = m_Loose ? new Vector2(0f, -0.03f) : BoardLayout.MeterBodyPos(Part.A, Part.B) - mid;

            // Probes: the + probe (A) is light, the - probe (B) dark, each with its sign on top.
            for (int end = 0; end < 2; end++)
            {
                var p = (end == 0 ? pa : pb) - mid;
                var holder = new GameObject(end == 0 ? "Probe +" : "Probe -").transform;
                holder.SetParent(m_Frame, false);
                holder.localPosition = BoardLayout.Local(p);
                Shapes.Disc(holder, "Tip", Vector3.zero, 0.006f, 0.008f, C(Palette.Graphite));
                m_ProbeGrip[end] = Shapes.Disc(holder, "Grip", new Vector3(0f, 0.008f, 0f), 0.015f, 0.016f, C(end == 0 ? Palette.White : Palette.Graphite));
                if (!m_Ghost)
                    m_ProbeSign[end] = Shapes.Text(holder, "Sign", new Vector3(0f, 0.0245f, 0f), Shapes.Flat, 0.1f, end == 0 ? "+" : "-",
                        end == 0 ? Palette.TextDark : Palette.TextLight, TextAlignmentOptions.Center, 0.02f, true);

                var lead = Shapes.Line(m_Frame, "Lead", 0.0028f, C(Palette.Graphite));
                lead.transform.localRotation = Shapes.OnSurface;
                lead.transform.localPosition = new Vector3(0f, 0.012f, 0f);
                lead.positionCount = 2;
                lead.SetPosition(0, new Vector3(p.x, -p.y, 0f));
                lead.SetPosition(1, new Vector3(bodyPos.x, -bodyPos.y, 0f));
            }

            var body = new GameObject("Meter").transform;
            body.SetParent(m_Frame, false);
            body.localPosition = BoardLayout.Local(bodyPos);
            if (!m_Ghost && !m_Loose) Shapes.Shadow(body, new Vector3(0f, 0.0005f, 0f), 0.085f, 0.055f);
            Shapes.Slab(body, "Case", new Vector3(0f, 0.0008f, 0f), 0.066f, 0.034f, 0.012f, 0.008f, C(Palette.White));
            Shapes.Slab(body, "Display", new Vector3(0f, 0.0128f, 0f), 0.058f, 0.026f, 0.0008f, 0.005f, C(Palette.Display));
            if (!m_Ghost)
                m_Reading = Shapes.Text(body, "Reading", new Vector3(0f, 0.0142f, 0f), Shapes.Flat, 0.105f, m_Loose ? "V" : "- - -",
                    Palette.TextLight, TextAlignmentOptions.Center, 0.056f, true);
        }

        // ------------------------------------------------------------------ State

        void UpdateState(bool animate)
        {
            if (m_Label != null) m_Label.text = GameConfig.PartLabel(Part);

            if (m_Flip != null)
            {
                float to = Part.Flag ? 180f : 0f;
                if (animate)
                {
                    var flip = m_Flip;
                    float from = flip.localEulerAngles.y;
                    Anim.Run(flip, 0.22f, e => flip.localRotation = Quaternion.Euler(0f, Mathf.LerpAngle(from, to, e), 0f));
                }
                else m_Flip.localRotation = Quaternion.Euler(0f, to, 0f);
            }

            if (m_Lever != null)
            {
                float to = Part.Flag ? 0f : 32f; // open = lever up
                if (animate)
                {
                    var lever = m_Lever;
                    float from = lever.localEulerAngles.z;
                    Anim.Run(lever, 0.15f, e => lever.localRotation = Quaternion.Euler(0f, 0f, Mathf.LerpAngle(from, to, e)));
                }
                else m_Lever.localRotation = Quaternion.Euler(0f, 0f, to);
            }
        }

        /// <summary>Voltmeter reading from a fresh solve.</summary>
        public void SetSolution(Solution solution)
        {
            if (m_Reading == null || m_Loose) return;
            if (Part.Type == PartType.Ammeter) { m_Reading.text = GameConfig.Amps(solution.CurrentOf(Part.Id)); return; }
            if (!solution.Connected(Part.A, Part.B)) { m_Reading.text = "- - -"; return; }
            // Always a positive reading: the + marking moves to whichever probe touches the higher voltage,
            // so a correctly built circuit never reads negative because of the way the meter happened to be placed.
            double volts = solution.Between(Part.A, Part.B);
            m_Reading.text = GameConfig.Volts(Math.Abs(volts));
            if (volts < -0.005 != m_ProbesSwapped && Math.Abs(volts) > 0.005) SwapProbeMarks(volts < 0);
        }

        void SwapProbeMarks(bool swapped)
        {
            m_ProbesSwapped = swapped;
            for (int end = 0; end < 2; end++)
            {
                bool plus = (end == 0) != swapped;
                if (m_ProbeGrip[end] != null) Shapes.Tint(m_ProbeGrip[end], C(plus ? Palette.White : Palette.Graphite));
                if (m_ProbeSign[end] != null)
                {
                    m_ProbeSign[end].text = plus ? "+" : "-";
                    m_ProbeSign[end].color = plus ? Palette.TextDark : Palette.TextLight;
                }
            }

        }

        /// <summary>Small dots that run along the part in the direction of the current. direction 0 hides them.</summary>
        public void SetFlow(float phase, int direction)
        {
            if (direction == 0 || Length < 0.01f)
            {
                foreach (var dot in m_Dots) if (dot != null && dot.gameObject.activeSelf) dot.gameObject.SetActive(false);
                return;
            }

            int count = Mathf.Max(1, Mathf.RoundToInt(Length / 0.04f));
            while (m_Dots.Count < count)
                m_Dots.Add(Shapes.Primitive(PrimitiveType.Sphere, Root.transform, "Current Dot", Vector3.zero, Vector3.one * 0.007f,
                    Palette.GlowBright, VisualKit.Instance.unlit).transform);

            for (int i = 0; i < m_Dots.Count; i++)
            {
                var dot = m_Dots[i];
                if (dot == null) continue;
                bool used = i < count;
                if (dot.gameObject.activeSelf != used) dot.gameObject.SetActive(used);
                if (!used) continue;
                float t = Mathf.Repeat(phase + i / (float)count, 1f);
                if (direction < 0) t = 1f - t;
                dot.localPosition = new Vector3((t - 0.5f) * Length, Part.Type == PartType.Wire ? 0.011f : 0.027f, 0f);
            }
        }
    }

    /// <summary>Keeps a set of <see cref="PartView"/>s in step with a list of parts.</summary>
    public class CircuitRenderer
    {
        public readonly Transform Root;
        readonly GameConfig m_Config;
        readonly Dictionary<int, PartView> m_Views = new Dictionary<int, PartView>();
        readonly List<int> m_Scratch = new List<int>();
        readonly HashSet<int> m_Seen = new HashSet<int>();

        /// <summary>(part, world position) for sound.</summary>
        public event Action<Part, Vector3> Added, Removed, Adjusted;

        public CircuitRenderer(Transform root, GameConfig config)
        {
            Root = root;
            m_Config = config;
        }

        public IEnumerable<PartView> Views => m_Views.Values;
        public PartView Get(int id) => m_Views.TryGetValue(id, out var view) ? view : null;

        public void Sync(IReadOnlyList<Part> parts, Solution solution, bool animate = true)
        {
            m_Seen.Clear();
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                m_Seen.Add(part.Id);
                if (!m_Views.TryGetValue(part.Id, out var view))
                {
                    view = new PartView(Root, part, m_Config);
                    m_Views[part.Id] = view;
                    if (animate)
                    {
                        Anim.Pop(view.Root.transform);
                        Added?.Invoke(part, view.WorldCentre);
                    }
                }
                else if (!view.Part.Equals(part))
                {
                    view.Apply(part, animate);
                    if (animate) Adjusted?.Invoke(part, view.WorldCentre);
                }
                view.SetSolution(solution);
            }

            m_Scratch.Clear();
            foreach (var id in m_Views.Keys) if (!m_Seen.Contains(id)) m_Scratch.Add(id);
            foreach (int id in m_Scratch)
            {
                var view = m_Views[id];
                m_Views.Remove(id);
                if (animate) Removed?.Invoke(view.Part, view.WorldCentre);
                if (animate) Anim.Shrink(view.Root); else UnityEngine.Object.Destroy(view.Root);
            }
        }

        public void SetVisible(int id, bool visible)
        {
            var view = Get(id);
            if (view != null && view.Root.activeSelf != visible) view.Root.SetActive(visible);
        }
    }
}

namespace CircuitAR
{
    /// <summary>Lets a ghost's outline and rings breathe a little, so the eye finds where the part will land.</summary>
    public class GhostPulse : MonoBehaviour
    {
        readonly List<LineRenderer> m_Lines = new List<LineRenderer>();
        Color m_Color;

        public void Set(List<LineRenderer> lines, Color color)
        {
            m_Lines.Clear();
            m_Lines.AddRange(lines);
            m_Color = color;
        }

        void Update()
        {
            float k = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 5f);
            var c = new Color(m_Color.r, m_Color.g, m_Color.b, Mathf.Lerp(0.55f, 1f, k));
            foreach (var line in m_Lines)
                if (line != null) Shapes.Tint(line, c);
        }
    }
}
