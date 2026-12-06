using System;
using System.Collections.Generic;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>Tiny tween runner: ease-out motion of 120-250 ms, a small bounce when something lands.</summary>
    public class Anim : MonoBehaviour
    {
        class Tween
        {
            public UnityEngine.Object Guard;
            public float Time, Duration;
            public Action<float> Step;
            public Action Done;
            public bool Bounce;
            /// <summary>Scale-tweens: the scale the object has at rest.</summary>
            public bool HasRest;
            public Vector3 Rest;
        }

        static Anim s_Runner;
        readonly List<Tween> m_Tweens = new List<Tween>();

        /// <summary>Runs step(0..1, eased). Stops silently if <paramref name="guard"/> is destroyed.</summary>
        public static void Run(UnityEngine.Object guard, float duration, Action<float> step, Action done = null, bool bounce = false)
        {
            if (!Application.isPlaying) { step(1f); done?.Invoke(); return; }
            if (s_Runner == null)
            {
                var go = new GameObject("Anim Runner") { hideFlags = HideFlags.HideInHierarchy };
                DontDestroyOnLoad(go);
                s_Runner = go.AddComponent<Anim>();
            }
            step(0f);
            s_Runner.m_Tweens.Add(new Tween { Guard = guard, Duration = Mathf.Max(0.01f, duration), Step = step, Done = done, Bounce = bounce });
        }

        /// <summary>
        /// The scale an object has at rest: its current scale, unless a pop or punch is already running on it.
        /// (Never assume 1: a junction dot is 2 cm wide because of its scale, and popping it to 1 made it a 1 m cylinder.)
        /// </summary>
        static Vector3 RestScale(Transform t)
        {
            if (s_Runner != null)
                foreach (var tween in s_Runner.m_Tweens)
                    if (tween.HasRest && tween.Guard == t) return tween.Rest;
            return t.localScale;
        }

        /// <summary>Appear: scale up to the object's own size with a small bounce.</summary>
        public static void Pop(Transform t, float duration = 0.22f, float from = 0.55f)
        {
            if (t == null) return;
            var rest = RestScale(t);
            Run(t, duration, e => t.localScale = rest * Mathf.LerpUnclamped(from, 1f, e), () => t.localScale = rest, true);
            MarkRest(t, rest);
        }

        /// <summary>Acknowledge a tap: a quick swell.</summary>
        public static void Punch(Transform t, float amount = 0.16f, float duration = 0.18f)
        {
            if (t == null) return;
            var rest = RestScale(t);
            Run(t, duration, e => t.localScale = rest * (1f + amount * (1f - e)), () => t.localScale = rest);
            MarkRest(t, rest);
        }

        static void MarkRest(Transform t, Vector3 rest)
        {
            if (s_Runner == null || s_Runner.m_Tweens.Count == 0) return;
            var last = s_Runner.m_Tweens[s_Runner.m_Tweens.Count - 1];
            if (last.Guard != t) return;
            last.HasRest = true;
            last.Rest = rest;
            // An older scale tween on the same object would fight this one: stop it.
            for (int i = s_Runner.m_Tweens.Count - 2; i >= 0; i--)
                if (s_Runner.m_Tweens[i].HasRest && s_Runner.m_Tweens[i].Guard == t) s_Runner.m_Tweens.RemoveAt(i);
        }

        /// <summary>Disappear: shrink, then destroy.</summary>
        public static void Shrink(GameObject go, float duration = 0.13f)
        {
            if (go == null) return;
            var t = go.transform;
            var start = t.localScale;
            Run(go, duration, e => t.localScale = start * (1f - e), () => { if (go != null) Destroy(go); });
        }

        public static float EaseOut(float t) { t = 1f - Mathf.Clamp01(t); return 1f - t * t * t; }

        public static float EaseOutBack(float t)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            t = Mathf.Clamp01(t) - 1f;
            return 1f + c3 * t * t * t + c1 * t * t;
        }

        void Update()
        {
            for (int i = m_Tweens.Count - 1; i >= 0; i--)
            {
                var tween = m_Tweens[i];
                if (tween.Guard == null) { m_Tweens.RemoveAt(i); continue; }
                tween.Time += Time.deltaTime;
                float t = Mathf.Clamp01(tween.Time / tween.Duration);
                tween.Step(tween.Bounce ? EaseOutBack(t) : EaseOut(t));
                if (t < 1f) continue;
                m_Tweens.RemoveAt(i);
                tween.Done?.Invoke();
            }
        }
    }
}
