using TMPro;
using UnityEngine;

namespace CircuitAR.Grid.View
{
    /// <summary>Small helpers for building the procedural board visuals.</summary>
    public static class Viz
    {
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int LegacyColor = Shader.PropertyToID("_Color");
        static MaterialPropertyBlock s_Block;

        public static GameObject Box(Transform parent, string name, Vector3 localPos, Vector3 size, Material mat, Color color)
            => Primitive(PrimitiveType.Cube, parent, name, localPos, size, mat, color);

        public static GameObject Primitive(PrimitiveType type, Transform parent, string name, Vector3 localPos, Vector3 size, Material mat, Color color)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Tint(r, color);
            return go;
        }

        public static void Tint(Renderer r, Color c)
        {
            if (!r) return;
            s_Block ??= new MaterialPropertyBlock();
            r.GetPropertyBlock(s_Block);
            s_Block.SetColor(BaseColor, c);
            s_Block.SetColor(LegacyColor, c);
            r.SetPropertyBlock(s_Block);
        }

        /// <summary>Flat text lying on the board, readable from the A-B (south) edge.</summary>
        public static TextMeshPro FlatText(Transform parent, string name, Vector3 localPos, float fontSize, string text,
                                           TextAlignmentOptions align = TextAlignmentOptions.Center, float width = 0.2f, float yaw = 0f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(90f, yaw, 0f);
            var t = go.AddComponent<TextMeshPro>();
            t.fontSize = fontSize;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.rectTransform.sizeDelta = new Vector2(width, fontSize * 0.15f);
            t.text = text;
            t.color = Color.white;
            return t;
        }

        public static void SetLayerRecursively(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursively(c.gameObject, layer);
        }
    }
}
