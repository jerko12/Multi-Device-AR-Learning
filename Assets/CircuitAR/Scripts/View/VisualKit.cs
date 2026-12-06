using TMPro;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>Materials and fonts used by everything that is built from code. Filled in by the scene builder.</summary>
    public class VisualKit : MonoBehaviour
    {
        [Tooltip("Matte opaque (URP Lit, low metallic, medium roughness).")]
        public Material lit;
        [Tooltip("Opaque unlit, for glow and pointer dots.")]
        public Material unlit;
        [Tooltip("Transparent unlit, for panels, ghosts and contact shadows.")]
        public Material soft;
        [Tooltip("Unlit, two-sided, for outlines and rays.")]
        public Material line;
        public TMP_FontAsset font;

        static VisualKit s_Instance;
        Texture2D m_ShadowTexture;

        public static VisualKit Instance
        {
            get
            {
                if (s_Instance == null) s_Instance = FindAnyObjectByType<VisualKit>();
                if (s_Instance == null) s_Instance = new GameObject("Visual Kit (fallback)").AddComponent<VisualKit>();
                s_Instance.EnsureMaterials();
                return s_Instance;
            }
        }

        void Awake()
        {
            s_Instance = this;
            EnsureMaterials();
        }

        void EnsureMaterials()
        {
            // Only used if the scene was not built with CircuitAR > Build Main Scene. Shader.Find can fail in a build.
            if (lit == null) lit = Make("Universal Render Pipeline/Lit", "Standard");
            if (unlit == null) unlit = Make("Universal Render Pipeline/Unlit", "Unlit/Color");
            if (line == null) { line = new Material(unlit); if (line.HasProperty("_Cull")) line.SetFloat("_Cull", 0f); }
            if (soft == null) soft = new Material(unlit);
        }

        static Material Make(string shader, string fallback)
        {
            var s = Shader.Find(shader);
            if (s == null) s = Shader.Find(fallback);
            if (s == null) s = Shader.Find("Sprites/Default");
            return new Material(s);
        }

        /// <summary>Soft round blob for contact shadows.</summary>
        public Texture2D ShadowTexture
        {
            get
            {
                if (m_ShadowTexture != null) return m_ShadowTexture;
                const int size = 64;
                m_ShadowTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Contact Shadow" };
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                        float d = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                        float a = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.35f, 1f, d));
                        pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                    }
                m_ShadowTexture.SetPixels32(pixels);
                m_ShadowTexture.Apply();
                return m_ShadowTexture;
            }
        }
    }
}
