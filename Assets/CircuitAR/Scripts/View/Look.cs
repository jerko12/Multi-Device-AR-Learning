using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace CircuitAR
{
    /// <summary>The whole colour set. One colour per part type, player colours only as thin accents.</summary>
    public static class Palette
    {
        public static readonly Color Board = new Color(0.93f, 0.91f, 0.87f);
        public static readonly Color Rim = new Color(0.36f, 0.34f, 0.32f);
        public static readonly Color Recess = new Color(0.74f, 0.72f, 0.68f);
        public static readonly Color Amber = new Color(0.93f, 0.64f, 0.20f);
        public static readonly Color AmberDark = new Color(0.70f, 0.44f, 0.12f);
        public static readonly Color Teal = new Color(0.16f, 0.58f, 0.56f);
        public static readonly Color Slate = new Color(0.38f, 0.44f, 0.52f);
        public static readonly Color Graphite = new Color(0.20f, 0.21f, 0.23f);
        public static readonly Color White = new Color(0.96f, 0.96f, 0.95f);
        public static readonly Color Display = new Color(0.09f, 0.10f, 0.12f);
        public static readonly Color Panel = new Color(0.12f, 0.13f, 0.15f, 0.92f);
        public static readonly Color PanelBox = new Color(0.22f, 0.24f, 0.27f, 0.96f);
        public static readonly Color TextLight = new Color(0.95f, 0.95f, 0.93f);
        public static readonly Color TextDark = new Color(0.17f, 0.18f, 0.20f);
        public static readonly Color TextDim = new Color(0.62f, 0.64f, 0.67f);
        public static readonly Color Good = new Color(0.30f, 0.70f, 0.45f);
        public static readonly Color Off = new Color(0.58f, 0.58f, 0.56f);
        public static readonly Color GlowDim = new Color(0.30f, 0.24f, 0.16f);
        public static readonly Color GlowBright = new Color(1.00f, 0.93f, 0.72f);
        public static readonly Color Warn = new Color(0.92f, 0.28f, 0.22f);
        public static readonly Color Glass = new Color(0.80f, 0.82f, 0.82f);
        public static readonly Color Plum = new Color(0.50f, 0.32f, 0.58f);

        public static Color PartColor(PartType type)
        {
            switch (type)
            {
                case PartType.Resistor: return Amber;
                case PartType.Battery: return Teal;
                case PartType.Switch: return Slate;
                case PartType.Wire: return Graphite;
                case PartType.Diode: return Plum;
                default: return White;
            }
        }
    }

    /// <summary>Builds the rounded, matte shapes that parts, the board and panels are made of.</summary>
    public static class Shapes
    {
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int LegacyColor = Shader.PropertyToID("_Color");
        static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        static readonly int MainTex = Shader.PropertyToID("_MainTex");
        static readonly Dictionary<long, Mesh> s_Slabs = new Dictionary<long, Mesh>();
        static MaterialPropertyBlock s_Block;

        public const float FontSmall = 0.085f, FontBody = 0.11f, FontLabel = 0.125f, FontBig = 0.17f;

        /// <summary>A slab with rounded corners (seen from above). Origin at the centre of its bottom face.</summary>
        public static GameObject Slab(Transform parent, string name, Vector3 localPos, float width, float depth, float height, float radius, Color color, Material material = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.AddComponent<MeshFilter>().sharedMesh = SlabMesh(width, depth, height, radius);
            var r = go.AddComponent<MeshRenderer>();
            Setup(r, material != null ? material : (color.a < 0.999f ? VisualKit.Instance.soft : VisualKit.Instance.lit), color);
            return go;
        }

        /// <summary>
        /// A rounded panel standing upright, facing -z (towards the reader), centred on <paramref name="centre"/>.
        /// Its front face is at centre.z - thickness. Higher <paramref name="order"/> draws on top.
        /// </summary>
        public static GameObject Upright(Transform parent, string name, Vector3 centre, float width, float height, float thickness, float radius, Color color, int order = 0)
        {
            var go = Slab(parent, name, centre, width, height, thickness, radius, color);
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            var r = go.GetComponent<Renderer>();
            r.sortingOrder = order;
            return go;
        }

        public static GameObject Primitive(PrimitiveType type, Transform parent, string name, Vector3 localPos, Vector3 scale, Color color, Material material = null)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var collider = go.GetComponent<Collider>();
            if (collider != null) UnityEngine.Object.Destroy(collider);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            Setup(go.GetComponent<Renderer>(), material != null ? material : (color.a < 0.999f ? VisualKit.Instance.soft : VisualKit.Instance.lit), color);
            return go;
        }

        /// <summary>A cylinder standing on the surface. Diameter and height in metres.</summary>
        public static GameObject Disc(Transform parent, string name, Vector3 localPos, float diameter, float height, Color color, Material material = null) =>
            Primitive(PrimitiveType.Cylinder, parent, name, localPos + new Vector3(0f, height * 0.5f, 0f), new Vector3(diameter, height * 0.5f, diameter), color, material);

        /// <summary>Soft dark blob lying on the surface below an object: the one detail that makes it sit on the table.</summary>
        public static GameObject Shadow(Transform parent, Vector3 localPos, float width, float depth, float strength = 0.28f)
        {
            var go = Primitive(PrimitiveType.Quad, parent, "Contact Shadow", localPos, new Vector3(width, depth, 1f), new Color(0f, 0f, 0f, strength), VisualKit.Instance.soft);
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var r = go.GetComponent<Renderer>();
            Block(r);
            s_Block.SetTexture(BaseMap, VisualKit.Instance.ShadowTexture);
            s_Block.SetTexture(MainTex, VisualKit.Instance.ShadowTexture);
            r.SetPropertyBlock(s_Block);
            r.sortingOrder = -2;
            return go;
        }

        public static TextMeshPro Text(Transform parent, string name, Vector3 localPos, Quaternion localRot, float size, string text, Color color,
                                       TextAlignmentOptions align = TextAlignmentOptions.Center, float width = 0.2f, bool bold = false, bool wrap = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            var t = go.AddComponent<TextMeshPro>();
            var kit = VisualKit.Instance;
            if (kit.font != null) t.font = kit.font;
            t.fontSize = size;
            t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            t.alignment = align;
            t.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.rectTransform.sizeDelta = new Vector2(width, size * 0.14f);
            t.color = color;
            t.text = text;
            t.sortingOrder = 2;
            return t;
        }

        /// <summary>Rotation for text lying flat on the board, readable from the player's side.</summary>
        public static readonly Quaternion Flat = Quaternion.Euler(90f, 0f, 0f);

        /// <summary>A flat line in the plane of its own transform (x right, y up). Use <see cref="OnSurface"/> to lay it on the board.</summary>
        public static LineRenderer Line(Transform parent, string name, float width, Color color, bool loop = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.alignment = LineAlignment.TransformZ;
            line.widthMultiplier = width;
            line.numCapVertices = 4;
            line.numCornerVertices = 3;
            line.loop = loop;
            line.positionCount = 0;
            Setup(line, VisualKit.Instance.line, color);
            return line;
        }

        /// <summary>Rotation that maps a line's (x, y) to the board's (x, -z), so the line lies on the surface.</summary>
        public static readonly Quaternion OnSurface = Quaternion.Euler(-90f, 0f, 0f);

        static void Setup(Renderer r, Material material, Color color)
        {
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            Tint(r, color);
        }

        static void Block(Renderer r)
        {
            if (s_Block == null) s_Block = new MaterialPropertyBlock();
            r.GetPropertyBlock(s_Block);
        }

        public static void Tint(Renderer r, Color color)
        {
            if (r == null) return;
            Block(r);
            s_Block.SetColor(BaseColor, color);
            s_Block.SetColor(LegacyColor, color);
            r.SetPropertyBlock(s_Block);
        }

        public static void Tint(GameObject go, Color color)
        {
            if (go != null) Tint(go.GetComponent<Renderer>(), color);
        }

        // ------------------------------------------------------------------ Rounded slab mesh

        static Mesh SlabMesh(float width, float depth, float height, float radius)
        {
            radius = Mathf.Clamp(radius, 0.0002f, Mathf.Min(width, depth) * 0.5f);
            long key = (long)Mathf.RoundToInt(width * 2000f) | ((long)Mathf.RoundToInt(depth * 2000f) << 14) |
                       ((long)Mathf.RoundToInt(height * 5000f) << 28) | ((long)Mathf.RoundToInt(radius * 5000f) << 42);
            if (s_Slabs.TryGetValue(key, out var cached) && cached != null) return cached;

            const int segments = 6;
            int ring = 4 * (segments + 1);
            var outline = new Vector2[ring];
            var outward = new Vector2[ring];
            float hx = width * 0.5f - radius, hz = depth * 0.5f - radius;
            var centres = new[] { new Vector2(hx, hz), new Vector2(-hx, hz), new Vector2(-hx, -hz), new Vector2(hx, -hz) };
            for (int c = 0; c < 4; c++)
                for (int s = 0; s <= segments; s++)
                {
                    float angle = (c + s / (float)segments) * Mathf.PI * 0.5f;
                    var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    outline[c * (segments + 1) + s] = centres[c] + dir * radius;
                    outward[c * (segments + 1) + s] = dir;
                }

            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();

            // Top and bottom faces (fans around the centre).
            for (int face = 0; face < 2; face++)
            {
                float y = face == 0 ? height : 0f;
                var normal = face == 0 ? Vector3.up : Vector3.down;
                int centre = vertices.Count;
                vertices.Add(new Vector3(0f, y, 0f));
                normals.Add(normal);
                for (int i = 0; i < ring; i++) { vertices.Add(new Vector3(outline[i].x, y, outline[i].y)); normals.Add(normal); }
                for (int i = 0; i < ring; i++)
                {
                    int a = centre + 1 + i, b = centre + 1 + (i + 1) % ring;
                    if (face == 0) { triangles.Add(centre); triangles.Add(b); triangles.Add(a); }
                    else { triangles.Add(centre); triangles.Add(a); triangles.Add(b); }
                }
            }

            // Side wall with smooth normals.
            int wall = vertices.Count;
            for (int i = 0; i < ring; i++)
            {
                var n = new Vector3(outward[i].x, 0f, outward[i].y);
                vertices.Add(new Vector3(outline[i].x, 0f, outline[i].y)); normals.Add(n);
                vertices.Add(new Vector3(outline[i].x, height, outline[i].y)); normals.Add(n);
            }
            for (int i = 0; i < ring; i++)
            {
                int b0 = wall + i * 2, t0 = b0 + 1, b1 = wall + ((i + 1) % ring) * 2, t1 = b1 + 1;
                triangles.Add(b0); triangles.Add(t0); triangles.Add(t1);
                triangles.Add(b0); triangles.Add(t1); triangles.Add(b1);
            }

            var mesh = new Mesh { name = "Rounded Slab" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            s_Slabs[key] = mesh;
            return mesh;
        }
    }
}
