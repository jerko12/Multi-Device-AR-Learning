using System;
using UnityEngine;

namespace CircuitAR.Grid
{
    public enum OutputStatus : byte { Unknown, Correct, Wrong, TooLow, TooHigh }

    /// <summary>
    /// Checks the outputs against their rules while the simulation runs.
    ///
    /// Because power needs time to travel, outputs are only judged at CHECKPOINTS: ticks where every input has
    /// been stable for at least <see cref="LevelDefinition.settleTicks"/>. The level is solved when every checkpoint
    /// has been correct for <see cref="LevelDefinition.requiredCycles"/> full input cycles in a row.
    /// </summary>
    public sealed class LevelChecker
    {
        LevelDefinition m_Level;
        bool[] m_Normal, m_Flipped, m_Expected;
        int[] m_Actual;
        OutputStatus[] m_Status;

        public int StreakStart { get; private set; } = -1;
        public int LastCheckpoint { get; private set; } = -1;
        public bool Solved { get; private set; }
        public int SolvedAtTick { get; private set; }
        public int RequiredTicks => m_Level == null ? 1 : m_Level.requiredCycles * m_Level.CycleTicks;

        public float Progress => StreakStart < 0 ? 0f : Mathf.Clamp01((LastCheckpoint - StreakStart) / (float)RequiredTicks);

        public void Reset(LevelDefinition level)
        {
            m_Level = level;
            int n = level.outputs.Count;
            m_Normal = new bool[n];
            m_Flipped = new bool[n];
            m_Expected = new bool[n];
            m_Actual = new int[n];
            m_Status = new OutputStatus[n];
            for (int i = 0; i < n; i++)
            {
                m_Normal[i] = m_Flipped[i] = true;
                level.outputs[i].rule?.Reset();
            }
            StreakStart = LastCheckpoint = -1;
            Solved = false;
            SolvedAtTick = 0;
        }

        /// <summary>Should output i be on right now (taking a chosen start state into account)?</summary>
        public bool ExpectedNow(int i)
        {
            if (m_Expected == null || i >= m_Expected.Length) return false;
            bool flippedOnly = !m_Normal[i] && m_Flipped[i];
            return flippedOnly ? !m_Expected[i] : m_Expected[i];
        }

        public OutputStatus Status(int i) => m_Status != null && i < m_Status.Length ? m_Status[i] : OutputStatus.Unknown;
        public int Actual(int i) => m_Actual != null && i < m_Actual.Length ? m_Actual[i] : 0;

        /// <summary>Call once per simulation tick (from tick 1, in order).</summary>
        public void Step(int tick, Func<int, int> actualLevelOfOutput)
        {
            if (m_Level == null) return;
            int n = m_Level.outputs.Count;
            for (int i = 0; i < n; i++)
            {
                var rule = m_Level.outputs[i].rule;
                m_Expected[i] = rule != null && rule.Step(m_Level, tick);
                m_Actual[i] = actualLevelOfOutput(i);
            }
            if (!IsCheckpoint(tick)) return;
            LastCheckpoint = tick;

            bool all = true, allCurrent = true;
            var cn = new bool[n];
            var cf = new bool[n];
            for (int i = 0; i < n; i++)
            {
                var o = m_Level.outputs[i];
                cn[i] = Matches(m_Expected[i], m_Actual[i], o.requiredLevel);
                cf[i] = o.rule != null && o.rule.AnyStartState && Matches(!m_Expected[i], m_Actual[i], o.requiredLevel);
                if (!(m_Normal[i] && cn[i]) && !(m_Flipped[i] && cf[i])) all = false;
                if (!cn[i] && !cf[i]) allCurrent = false;
            }

            for (int i = 0; i < n; i++)
            {
                if (all)
                {
                    m_Normal[i] &= cn[i];
                    m_Flipped[i] &= cf[i];
                }
                else
                {
                    m_Normal[i] = cn[i];
                    m_Flipped[i] = cf[i];
                }
                m_Status[i] = cn[i] || cf[i] ? OutputStatus.Correct : Classify(m_Expected[i], m_Actual[i], m_Level.outputs[i].requiredLevel);
            }

            if (all) { if (StreakStart < 0) StreakStart = tick; }
            else StreakStart = allCurrent ? tick : -1;

            if (!Solved && StreakStart >= 0 && tick - StreakStart >= RequiredTicks)
            {
                Solved = true;
                SolvedAtTick = tick;
            }
        }

        bool IsCheckpoint(int tick)
        {
            int settle = m_Level.settleTicks;
            if (tick <= settle) return false;
            foreach (var input in m_Level.inputs)
            {
                bool on = input.IsOn(tick);
                for (int k = 1; k <= settle; k++)
                    if (input.IsOn(tick - k) != on) return false;
            }
            return true;
        }

        static bool Matches(bool expectedOn, int actual, int required) => expectedOn ? actual == required : actual == 0;

        static OutputStatus Classify(bool expectedOn, int actual, int required)
        {
            if (actual > required) return OutputStatus.TooHigh;
            if (expectedOn && actual > 0 && actual < required) return OutputStatus.TooLow;
            return OutputStatus.Wrong;
        }
    }
}
