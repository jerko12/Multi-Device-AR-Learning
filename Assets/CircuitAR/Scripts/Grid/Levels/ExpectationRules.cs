using System;
using UnityEngine;

namespace CircuitAR.Grid
{
    /// <summary>
    /// What an output should do over time, in terms of the level inputs.
    ///
    /// TO ADD A RULE: write  [Serializable] public class MyRule : ExpectationRule  with Step() and Describe().
    /// It appears automatically in the rule dropdown of the level inspector.
    /// </summary>
    [Serializable]
    public abstract class ExpectationRule
    {
        /// <summary>Short text shown next to the output, e.g. "opposite of A".</summary>
        public abstract string Describe(LevelDefinition level);

        /// <summary>Called before tick 1.</summary>
        public virtual void Reset() { }

        /// <summary>Called once per tick, in order, starting at tick 1. Return whether the output should be ON.</summary>
        public abstract bool Step(LevelDefinition level, int tick);

        /// <summary>If true the output may also do the exact opposite (e.g. a toggle may start on or off).</summary>
        public virtual bool AnyStartState => false;

        protected static bool In(LevelDefinition level, int input, int tick) =>
            input >= 0 && input < level.inputs.Count && level.inputs[input].IsOn(tick);

        protected static string Name(LevelDefinition level, int input) =>
            input >= 0 && input < level.inputs.Count ? level.inputs[input].label : "?";
    }

    [Serializable]
    public class FollowRule : ExpectationRule
    {
        [Tooltip("Index in the level's input list.")] public int input;
        public override string Describe(LevelDefinition l) => $"same as {Name(l, input)}";
        public override bool Step(LevelDefinition l, int tick) => In(l, input, tick);
    }

    [Serializable]
    public class InvertRule : ExpectationRule
    {
        public int input;
        public override string Describe(LevelDefinition l) => $"opposite of {Name(l, input)}";
        public override bool Step(LevelDefinition l, int tick) => !In(l, input, tick);
    }

    [Serializable]
    public class ToggleRule : ExpectationRule
    {
        public int input;
        [Tooltip("Accept both 'starts on' and 'starts off' as long as it flips at the right moments.")]
        public bool anyStartState = true;

        bool m_State, m_Last;
        public override string Describe(LevelDefinition l) => $"flips each time {Name(l, input)} turns on";
        public override bool AnyStartState => anyStartState;
        public override void Reset() { m_State = false; m_Last = false; }

        public override bool Step(LevelDefinition l, int tick)
        {
            bool on = In(l, input, tick);
            if (on && !m_Last) m_State = !m_State;
            m_Last = on;
            return m_State;
        }
    }

    [Serializable]
    public class ConstantRule : ExpectationRule
    {
        public bool on = true;
        public override string Describe(LevelDefinition l) => on ? "always on" : "always off";
        public override bool Step(LevelDefinition l, int tick) => on;
    }

    [Serializable]
    public class AndRule : ExpectationRule
    {
        public int inputA;
        public int inputB = 1;
        public override string Describe(LevelDefinition l) => $"on when {Name(l, inputA)} AND {Name(l, inputB)} are on";
        public override bool Step(LevelDefinition l, int tick) => In(l, inputA, tick) && In(l, inputB, tick);
    }

    [Serializable]
    public class OrRule : ExpectationRule
    {
        public int inputA;
        public int inputB = 1;
        public override string Describe(LevelDefinition l) => $"on when {Name(l, inputA)} OR {Name(l, inputB)} is on";
        public override bool Step(LevelDefinition l, int tick) => In(l, inputA, tick) || In(l, inputB, tick);
    }

    [Serializable]
    public class XorRule : ExpectationRule
    {
        public int inputA;
        public int inputB = 1;
        public override string Describe(LevelDefinition l) => $"on when exactly one of {Name(l, inputA)}, {Name(l, inputB)} is on";
        public override bool Step(LevelDefinition l, int tick) => In(l, inputA, tick) ^ In(l, inputB, tick);
    }
}
