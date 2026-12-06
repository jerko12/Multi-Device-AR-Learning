using UnityEngine;

namespace CircuitAR
{
    public enum Sound { Click, Tick, Chime, Deal, Fail, Ping }

    /// <summary>
    /// Soft, short sounds made from code: a slightly woody click for snapping, a two-note chime for success.
    /// Volume stays low on purpose: students also need to hear each other.
    /// </summary>
    public static class Sfx
    {
        const int Rate = 44100;
        public static float MasterVolume = 0.5f;
        static readonly AudioClip[] s_Clips = new AudioClip[System.Enum.GetValues(typeof(Sound)).Length];

        public static void Play(Sound sound, Vector3 worldPosition, float volume = 1f)
        {
            if (!Application.isPlaying) return;
            var clip = Clip(sound);
            if (clip != null) AudioSource.PlayClipAtPoint(clip, worldPosition, Mathf.Clamp01(volume * MasterVolume));
        }

        public static AudioClip Clip(Sound sound)
        {
            int i = (int)sound;
            if (s_Clips[i] != null) return s_Clips[i];
            switch (sound)
            {
                case Sound.Click: s_Clips[i] = Make("Click", 0.07f, t => Knock(t, 820f, 60f) * 0.9f + Knock(t, 1650f, 95f) * 0.35f + Noise(t, 0.004f) * 0.25f); break;
                case Sound.Tick: s_Clips[i] = Make("Tick", 0.06f, t => Knock(t, 430f, 55f) * 0.6f); break;
                case Sound.Deal: s_Clips[i] = Make("Deal", 0.12f, t => Noise(t, 0.05f) * 0.2f + Knock(t, 300f, 40f) * 0.4f); break;
                case Sound.Fail: s_Clips[i] = Make("Fail", 0.35f, t => Knock(t, 300f, 9f) * 0.45f + Knock(Mathf.Max(0f, t - 0.12f), 250f, 9f) * (t > 0.12f ? 0.45f : 0f)); break;
                case Sound.Ping: s_Clips[i] = Make("Ping", 0.45f, t => Bell(t, 1046.5f) * 0.32f + (t > 0.07f ? Bell(t - 0.07f, 1568f) * 0.28f : 0f)); break;
                case Sound.Chime: s_Clips[i] = Make("Chime", 1.1f, t => Bell(t, 659.3f) * 0.5f + (t > 0.22f ? Bell(t - 0.22f, 880f) * 0.5f : 0f)); break;
            }
            return s_Clips[i];
        }

        /// <summary>One second of low hum that loops without a click (whole cycles).</summary>
        public static AudioClip Hum()
        {
            return Make("Hum", 1f, t => Mathf.Sin(2f * Mathf.PI * 100f * t) * 0.5f + Mathf.Sin(2f * Mathf.PI * 200f * t) * 0.18f + Mathf.Sin(2f * Mathf.PI * 300f * t) * 0.06f);
        }

        static float Knock(float t, float hz, float decay) => Mathf.Sin(2f * Mathf.PI * hz * t) * Mathf.Exp(-t * decay);
        static float Bell(float t, float hz) => (Mathf.Sin(2f * Mathf.PI * hz * t) + 0.3f * Mathf.Sin(2f * Mathf.PI * hz * 2.01f * t)) * Mathf.Exp(-t * 4.5f) * Mathf.Min(1f, t * 200f);
        static float Noise(float t, float length) => t < length ? (Random.value * 2f - 1f) * (1f - t / length) : 0f;

        static AudioClip Make(string name, float seconds, System.Func<float, float> wave)
        {
            int count = Mathf.CeilToInt(seconds * Rate);
            var data = new float[count];
            for (int i = 0; i < count; i++) data[i] = Mathf.Clamp(wave(i / (float)Rate), -1f, 1f);
            var clip = AudioClip.Create(name, count, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
