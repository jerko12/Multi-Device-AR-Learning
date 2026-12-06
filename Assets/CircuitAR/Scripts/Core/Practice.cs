using System;
using System.Collections.Generic;

namespace CircuitAR
{
    /// <summary>One thing a player does in a practice task: put the part down, or change it with a poke.</summary>
    public enum PracticeStep : byte { Place, Adjust }

    /// <summary>
    /// A practice task for one tool, on the player's private board: a few parts already in place, the ghost of the part to add,
    /// and one or two steps. The goal is the gesture itself, not the electricity.
    /// </summary>
    public class PracticeTask
    {
        public PartType Tool;
        public readonly List<Part> Setup = new List<Part>();
        public Part Ghost;
        public bool HasGhost;
        public PracticeStep[] Steps;
    }

    /// <summary>
    /// The practice layouts and when a step counts as done. Pure data and checks, so the tests can play every task.
    /// Board names: columns A..F, rows 1 (far) .. 4 (near); IN+/IN- on the left, OUT+/OUT- on the right.
    /// </summary>
    public static class Practice
    {
        public const float CellVolts = 1.5f;

        static Part P(PartType type, string a, string b, sbyte owner = -1, float value = 0f, bool flag = false)
        {
            var part = new Part { Type = type, A = (byte)Grid.Parse(a), B = (byte)Grid.Parse(b), Owner = owner, Value = value, Flag = flag };
            if (Tools.NeedsAdjacent(type)) Grid.Order(ref part.A, ref part.B);
            return part;
        }

        /// <summary>Tasks for the tools this player holds, in the order of the tool demos.</summary>
        public static List<PracticeTask> For(int toolMask, int seat, float resistorValue)
        {
            var list = new List<PracticeTask>();
            for (int t = 0; t < Tools.Count; t++)
                if (Tools.Has(toolMask, (PartType)t)) list.Add(Task((PartType)t, seat, resistorValue));
            return list;
        }

        public static PracticeTask Task(PartType tool, int seat, float resistorValue)
        {
            var task = new PracticeTask { Tool = tool };
            var s = task.Setup;
            switch (tool)
            {
                case PartType.Wire:
                    // Close the loop: one short wire is missing at the front.
                    s.Add(P(PartType.Wire, "IN+", "OUT+"));
                    s.Add(P(PartType.Wire, "IN-", "C4"));
                    s.Add(P(PartType.Wire, "D4", "OUT-"));
                    task.Ghost = P(PartType.Wire, "C4", "D4");
                    task.Steps = new[] { PracticeStep.Place };
                    break;

                case PartType.Resistor:
                case PartType.Battery:
                    // A gap in the + path for the part, then one poke to change it.
                    s.Add(P(PartType.Wire, "IN+", "C1"));
                    s.Add(P(PartType.Wire, "D1", "OUT+"));
                    s.Add(P(PartType.Wire, "IN-", "OUT-"));
                    task.Ghost = P(tool, "C1", "D1", -1, tool == PartType.Battery ? CellVolts : resistorValue);
                    task.Steps = new[] { PracticeStep.Place, PracticeStep.Adjust };
                    break;

                case PartType.Switch:
                    // The loop is there but the switch (yours) is open: close it.
                    s.Add(P(PartType.Wire, "IN+", "C1"));
                    s.Add(P(PartType.Switch, "C1", "D1", (sbyte)seat));
                    s.Add(P(PartType.Wire, "D1", "OUT+"));
                    s.Add(P(PartType.Wire, "IN-", "OUT-"));
                    task.Steps = new[] { PracticeStep.Adjust };
                    break;

                case PartType.Voltmeter:
                    // A closed loop with the output brought to two neighbouring points: measure across them.
                    s.Add(P(PartType.Wire, "IN+", "OUT+"));
                    s.Add(P(PartType.Wire, "IN-", "OUT-"));
                    s.Add(P(PartType.Wire, "F1", "F2"));
                    s.Add(P(PartType.Wire, "F4", "F3"));
                    task.Ghost = P(PartType.Voltmeter, "F2", "F3");
                    task.Steps = new[] { PracticeStep.Place };
                    break;

                case PartType.Ammeter:
                    // A resistor down to the way back, and a gap in the + path for the ammeter: it shows the current (mA).
                    s.Add(P(PartType.Wire, "IN+", "C1"));
                    s.Add(P(PartType.Wire, "D1", "OUT+"));
                    s.Add(P(PartType.Wire, "IN-", "OUT-"));
                    s.Add(P(PartType.Resistor, "D1", "D2", -1, 1000f));
                    s.Add(P(PartType.Wire, "D2", "D3"));
                    s.Add(P(PartType.Wire, "D3", "IN-"));
                    task.Ghost = P(PartType.Ammeter, "C1", "D1");
                    task.Steps = new[] { PracticeStep.Place };
                    break;

                case PartType.Diode:
                    // A gap in the + path: the diode lets the current through, then one poke turns it round and it blocks.
                    s.Add(P(PartType.Wire, "IN+", "C1"));
                    s.Add(P(PartType.Wire, "D1", "OUT+"));
                    s.Add(P(PartType.Wire, "IN-", "OUT-"));
                    task.Ghost = P(PartType.Diode, "C1", "D1");
                    task.Steps = new[] { PracticeStep.Place, PracticeStep.Adjust };
                    break;
            }
            task.HasGhost = tool != PartType.Switch;
            return task;
        }

        /// <summary>Is this step done on the player's board?</summary>
        public static bool StepDone(PracticeTask task, PracticeStep step, IReadOnlyList<Part> parts, Solution solution, float resistorValue)
        {
            bool closed = solution.LoopClosed && !solution.Short;
            switch (task.Tool)
            {
                case PartType.Wire:
                    return closed;
                case PartType.Battery:
                    return step == PracticeStep.Place ? closed && Any(parts, PartType.Battery, p => p.Owner >= 0)
                        : Any(parts, PartType.Battery, p => p.Flag);
                case PartType.Resistor:
                    return step == PracticeStep.Place ? closed && Any(parts, PartType.Resistor, p => p.Owner >= 0)
                        : Any(parts, PartType.Resistor, p => Math.Abs(p.Value - resistorValue) > 0.5f);
                case PartType.Switch:
                    return Any(parts, PartType.Switch, p => p.Flag);
                case PartType.Ammeter:
                    return closed && Any(parts, PartType.Ammeter, p => p.Owner >= 0 && Math.Abs(solution.CurrentOf(p.Id)) > 1e-4);
                case PartType.Diode:
                    return step == PracticeStep.Place ? closed && Any(parts, PartType.Diode, p => p.Owner >= 0)
                        : Any(parts, PartType.Diode, p => p.Owner >= 0 && p.Flag);
                case PartType.Voltmeter:
                    if (!closed || Math.Abs(solution.Output) < 0.1) return false;
                    return Any(parts, PartType.Voltmeter, p =>
                        solution.Connected(p.A, p.B) && Math.Abs(Math.Abs(solution.Between(p.A, p.B)) - Math.Abs(solution.Output)) < 0.05);
                default:
                    return true;
            }
        }

        /// <summary>The part a poke step is about (where the demo hand shows the poke), if it is on the board.</summary>
        public static bool AdjustTarget(PracticeTask task, IReadOnlyList<Part> parts, out Part part)
        {
            for (int i = 0; i < parts.Count; i++)
                if (parts[i].Type == task.Tool && (parts[i].Owner >= 0)) { part = parts[i]; return true; }
            part = default;
            return false;
        }

        static bool Any(IReadOnlyList<Part> parts, PartType type, Func<Part, bool> test)
        {
            for (int i = 0; i < parts.Count; i++)
                if (parts[i].Type == type && test(parts[i])) return true;
            return false;
        }
    }
}
