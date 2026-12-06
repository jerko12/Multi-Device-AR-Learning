using System;
using System.Collections.Generic;

namespace CircuitAR
{
    /// <summary>Result of one solve: a voltage per node and a current per part.</summary>
    public sealed class Solution
    {
        /// <summary>Volts relative to IN-.</summary>
        public readonly double[] V = new double[Grid.NodeCount];
        /// <summary>Nodes with the same number are electrically connected (through parts, the input or the output).</summary>
        public readonly int[] Component = new int[Grid.NodeCount];
        /// <summary>Amps through each part by id, positive from A to B.</summary>
        public readonly Dictionary<ushort, double> Current = new Dictionary<ushort, double>();

        /// <summary>There is a path from IN+ through the parts and the output back to IN-.</summary>
        public bool LoopClosed;
        /// <summary>V(OUT+) - V(OUT-). Only meaningful when <see cref="LoopClosed"/>.</summary>
        public double Output;
        /// <summary>A source is (nearly) shorted.</summary>
        public bool Short;
        /// <summary>The loop is open only because a diode points against the current.</summary>
        public bool Blocked;
        /// <summary>Amps out of IN+ into the circuit: the battery's current.</summary>
        public double SourceAmps;
        public double InputVoltage;
        public double MaxAbsV;

        public bool Connected(int a, int b) => Component[a] == Component[b];
        public double Between(int a, int b) => V[a] - V[b];
        public double CurrentOf(ushort id) => Current.TryGetValue(id, out var i) ? i : 0;
    }

    /// <summary>
    /// Node-voltage solver. Every part is a conductance, batteries add a voltage, IN- is 0 V. A diode is ideal with a
    /// 0.7 V drop: it conducts (as a 0.7 V step) or blocks, found by a few rounds of solving.
    /// The output is measured across a large load resistor, so readings match the "unloaded" school maths.
    /// Wires and sources get a tiny resistance: nothing is ever singular, and a shorted source shows up as a huge current.
    /// </summary>
    public static class Solver
    {
        public const double WireOhms = 1e-3;
        public const double SourceOhms = 0.05;
        public const double DefaultLoadOhms = 1e6;
        public const double LeakSiemens = 1e-9;
        public const double ShortAmps = 3.0;
        /// <summary>Currents below this count as "no current" (leak level).</summary>
        public const double FlowAmps = 1e-7;
        /// <summary>A conducting diode takes this much voltage (silicon, as in school books).</summary>
        public const double DiodeDrop = 0.7;
        public const double DiodeOhms = 0.5;

        const int N = Grid.NodeCount;
        const int Ground = Grid.InMinus;

        public static Solution Solve(IReadOnlyList<Part> parts, double inputVoltage, double loadOhms = DefaultLoadOhms)
        {
            // Diodes: guess they all conduct, solve, then switch off the ones that carry current backwards and switch on the
            // ones with more than the drop across them in their direction. A few rounds settle every circuit on this board.
            bool[] on = null;
            for (int i = 0; i < parts.Count; i++)
                if (parts[i].Type == PartType.Diode) { on ??= new bool[parts.Count]; on[i] = true; }

            var s = SolveOnce(parts, inputVoltage, loadOhms, on);
            for (int round = 0; on != null && round < 12; round++)
            {
                bool changed = false;
                for (int i = 0; i < parts.Count; i++)
                {
                    var p = parts[i];
                    if (p.Type != PartType.Diode) continue;
                    double forwardVolts = p.Flag ? s.V[p.B] - s.V[p.A] : s.V[p.A] - s.V[p.B];
                    double forwardAmps = p.Flag ? -s.CurrentOf(p.Id) : s.CurrentOf(p.Id);
                    bool want = on[i] ? forwardAmps > -1e-9 : forwardVolts > DiodeDrop + 1e-6;
                    if (want != on[i]) { on[i] = want; changed = true; }
                }
                if (!changed) break;
                s = SolveOnce(parts, inputVoltage, loadOhms, on);
            }

            // A diode turned the wrong way: the loop would be closed if it conducted. Say so, instead of "no closed loop".
            if (on != null && !s.LoopClosed)
            {
                bool anyOff = false;
                for (int i = 0; i < on.Length; i++) anyOff |= parts[i].Type == PartType.Diode && !on[i];
                if (anyOff)
                {
                    var all = new bool[parts.Count];
                    for (int i = 0; i < all.Length; i++) all[i] = true;
                    s.Blocked = Connectivity(parts, all, out _);
                }
            }
            return s;
        }

        static Solution SolveOnce(IReadOnlyList<Part> parts, double inputVoltage, double loadOhms, bool[] diodeOn)
        {
            var s = new Solution { InputVoltage = inputVoltage };
            var g = new double[N, N];
            var rhs = new double[N];
            var path = new List<int>();
            for (int i = 0; i < N; i++) g[i, i] = LeakSiemens;

            // Input source: IN+ sits inputVoltage above IN-.
            Stamp(g, rhs, Grid.InMinus, Grid.InPlus, 1.0 / SourceOhms, inputVoltage);
            // Output load.
            if (loadOhms > 0) Stamp(g, rhs, Grid.OutPlus, Grid.OutMinus, 1.0 / loadOhms, 0);

            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (!Element(p, diodeOn == null || diodeOn[i], out double cond, out double emf)) continue;
                // A wire is connected to every snap point it passes over, not only to its two ends.
                if (p.Type == PartType.Wire) Grid.Path(p.A, p.B, path);
                else { path.Clear(); path.Add(p.A); path.Add(p.B); }
                for (int k = 0; k + 1 < path.Count; k++) Stamp(g, rhs, path[k], path[k + 1], cond, emf);
            }

            SolveGrounded(g, rhs, s.V);

            s.LoopClosed = Connectivity(parts, diodeOn, out var components);
            for (int i = 0; i < N; i++)
            {
                s.Component[i] = components[i];
                if (Math.Abs(s.V[i]) > s.MaxAbsV) s.MaxAbsV = Math.Abs(s.V[i]);
            }
            s.Output = s.V[Grid.OutPlus] - s.V[Grid.OutMinus];

            // Out of IN+ into the circuit (positive when the battery drives current round the loop).
            s.SourceAmps = (s.V[Grid.InMinus] - s.V[Grid.InPlus] + inputVoltage) / SourceOhms;
            s.Short = Math.Abs(s.SourceAmps) > ShortAmps;
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (!Element(p, diodeOn == null || diodeOn[i], out double cond, out double emf)) { if (p.Type == PartType.Diode) s.Current[p.Id] = 0; continue; }
                double amps = cond * (s.V[p.A] - s.V[p.B] + emf);
                if (p.Type == PartType.Wire)
                {
                    // A wire with taps can carry a different current in each stretch: report the largest.
                    Grid.Path(p.A, p.B, path);
                    amps = 0;
                    for (int k = 0; k + 1 < path.Count; k++)
                    {
                        double stretch = cond * (s.V[path[k]] - s.V[path[k + 1]]);
                        if (Math.Abs(stretch) > Math.Abs(amps)) amps = stretch;
                    }
                }
                s.Current[p.Id] = amps;
                if (p.Type == PartType.Battery && Math.Abs(amps) > ShortAmps) s.Short = true;
            }
            return s;
        }

        /// <summary>
        /// Closed loop: current can leave IN+, pass through the output and come back to IN-. An open switch, a blocking diode
        /// or a missing return wire breaks it, even if both output terminals touch the circuit. Both output terminals must
        /// also be wired to the circuit themselves (not just to each other). Also returns the connected groups of nodes.
        /// </summary>
        static bool Connectivity(IReadOnlyList<Part> parts, bool[] diodeOn, out int[] components)
        {
            var all = new int[N];     // connectivity through parts + input + output
            var loop = new int[N];    // connectivity through parts + output, without the input source
            var bare = new int[N];    // connectivity through parts only
            var path = new List<int>();
            for (int i = 0; i < N; i++) { all[i] = i; loop[i] = i; bare[i] = i; }
            Union(all, Grid.InMinus, Grid.InPlus);
            Union(all, Grid.OutPlus, Grid.OutMinus);
            Union(loop, Grid.OutPlus, Grid.OutMinus);
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (!Element(p, diodeOn == null || diodeOn[i], out _, out _)) continue;
                if (p.Type == PartType.Wire) Grid.Path(p.A, p.B, path);
                else { path.Clear(); path.Add(p.A); path.Add(p.B); }
                for (int k = 0; k + 1 < path.Count; k++)
                {
                    Union(all, path[k], path[k + 1]);
                    Union(loop, path[k], path[k + 1]);
                    Union(bare, path[k], path[k + 1]);
                }
            }
            components = new int[N];
            for (int i = 0; i < N; i++) components[i] = Find(all, i);
            int root = Find(loop, Grid.InPlus), plus = Find(bare, Grid.InPlus), minus = Find(bare, Grid.InMinus);
            int outPlus = Find(bare, Grid.OutPlus), outMinus = Find(bare, Grid.OutMinus);
            return Find(loop, Grid.InMinus) == root && Find(loop, Grid.OutPlus) == root &&
                   (outPlus == plus || outPlus == minus) && (outMinus == plus || outMinus == minus);
        }

        /// <summary>Conductance and voltage rise (A to B) of a part. False if it carries no current at all.</summary>
        static bool Element(Part p, bool diodeOn, out double conductance, out double emf)
        {
            emf = 0;
            conductance = 0;
            if (p.A == p.B || !Grid.IsValid(p.A) || !Grid.IsValid(p.B)) return false;
            switch (p.Type)
            {
                case PartType.Wire:
                case PartType.Ammeter: // an ideal ammeter is a piece of wire with a display
                    conductance = 1.0 / WireOhms;
                    return true;
                case PartType.Switch:
                    if (!p.Flag) return false; // open
                    conductance = 1.0 / WireOhms;
                    return true;
                case PartType.Resistor:
                    conductance = 1.0 / Math.Max(p.Value, 0.01);
                    return true;
                case PartType.Battery:
                    conductance = 1.0 / SourceOhms;
                    emf = p.Flag ? -p.Value : p.Value; // + side at B, unless flipped
                    return true;
                case PartType.Diode:
                    if (!diodeOn) return false; // blocking
                    conductance = 1.0 / DiodeOhms;
                    emf = p.Flag ? DiodeDrop : -DiodeDrop; // conducts A to B (B is 0.7 V lower), unless turned round
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Element between a and b; with no current, V(b) = V(a) + emf.</summary>
        static void Stamp(double[,] g, double[] rhs, int a, int b, double cond, double emf)
        {
            g[a, a] += cond; g[b, b] += cond;
            g[a, b] -= cond; g[b, a] -= cond;
            rhs[a] -= cond * emf;
            rhs[b] += cond * emf;
        }

        /// <summary>Gaussian elimination with partial pivoting, with the ground node fixed at 0 V.</summary>
        static void SolveGrounded(double[,] g, double[] rhs, double[] v)
        {
            int n = N - 1;
            var map = new int[n];
            for (int i = 0, k = 0; i < N; i++) if (i != Ground) map[k++] = i;

            var m = new double[n, n + 1];
            for (int r = 0; r < n; r++)
            {
                for (int c = 0; c < n; c++) m[r, c] = g[map[r], map[c]];
                m[r, n] = rhs[map[r]];
            }

            for (int col = 0; col < n; col++)
            {
                int pivot = col;
                for (int r = col + 1; r < n; r++)
                    if (Math.Abs(m[r, col]) > Math.Abs(m[pivot, col])) pivot = r;
                if (Math.Abs(m[pivot, col]) < 1e-18) continue;
                if (pivot != col)
                    for (int c = col; c <= n; c++) { double t = m[col, c]; m[col, c] = m[pivot, c]; m[pivot, c] = t; }

                for (int r = col + 1; r < n; r++)
                {
                    double f = m[r, col] / m[col, col];
                    if (f == 0) continue;
                    for (int c = col; c <= n; c++) m[r, c] -= f * m[col, c];
                }
            }

            var x = new double[n];
            for (int r = n - 1; r >= 0; r--)
            {
                double sum = m[r, n];
                for (int c = r + 1; c < n; c++) sum -= m[r, c] * x[c];
                x[r] = Math.Abs(m[r, r]) < 1e-18 ? 0 : sum / m[r, r];
            }

            v[Ground] = 0;
            for (int k = 0; k < n; k++) v[map[k]] = x[k];
        }

        static int Find(int[] parent, int i)
        {
            while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; }
            return i;
        }

        static void Union(int[] parent, int a, int b)
        {
            a = Find(parent, a); b = Find(parent, b);
            if (a != b) parent[b] = a;
        }
    }

    public enum MilestoneKind : byte
    {
        /// <summary>There is a + path and a return path.</summary>
        LoopClosed,
        /// <summary>The output is clearly closer to the target than the plain input voltage is.</summary>
        RightDirection,
        /// <summary>The output is within tolerance.</summary>
        InRange,
        /// <summary>A closed switch carries the loop current.</summary>
        SwitchInLoop,
        /// <summary>An ammeter carries (nearly) all of the battery's current.</summary>
        AmmeterInLoop,
    }

    /// <summary>Checks done by the host on every change of the circuit.</summary>
    public static class Goals
    {
        public static bool SwitchInLoop(Solution s, IReadOnlyList<Part> parts)
        {
            for (int i = 0; i < parts.Count; i++)
                if (parts[i].Type == PartType.Switch && parts[i].Flag && Math.Abs(s.CurrentOf(parts[i].Id)) > Solver.FlowAmps)
                    return true;
            return false;
        }

        public static bool InRange(Solution s, double target, double tolerance) =>
            s.LoopClosed && !s.Short && Math.Abs(s.Output - target) <= tolerance + 1e-6;

        /// <summary>An ammeter sits where all the battery's current passes (within 5 %), so it measures that current.</summary>
        public static bool AmmeterMeasuresBattery(Solution s, IReadOnlyList<Part> parts)
        {
            double battery = Math.Abs(s.SourceAmps);
            if (!s.LoopClosed || battery <= Solver.FlowAmps) return false;
            for (int i = 0; i < parts.Count; i++)
                if (parts[i].Type == PartType.Ammeter && Math.Abs(Math.Abs(s.CurrentOf(parts[i].Id)) - battery) <= battery * 0.05 + 1e-9)
                    return true;
            return false;
        }

        /// <summary>No current limit, or the battery current is measured by an ammeter and is at most the limit.</summary>
        public static bool CurrentOk(Solution s, IReadOnlyList<Part> parts, double maxMilliamps) =>
            maxMilliamps <= 0 || (AmmeterMeasuresBattery(s, parts) && Math.Abs(s.SourceAmps) * 1000.0 <= maxMilliamps + 1e-6);

        public static bool Solved(Solution s, IReadOnlyList<Part> parts, double target, double tolerance, bool requireSwitch, double maxMilliamps = 0) =>
            InRange(s, target, tolerance) && (!requireSwitch || SwitchInLoop(s, parts)) && CurrentOk(s, parts, maxMilliamps);

        public static bool Reached(MilestoneKind kind, Solution s, IReadOnlyList<Part> parts, double target, double tolerance)
        {
            switch (kind)
            {
                case MilestoneKind.LoopClosed: return s.LoopClosed && !s.Short;
                case MilestoneKind.InRange: return InRange(s, target, tolerance);
                case MilestoneKind.SwitchInLoop: return s.LoopClosed && SwitchInLoop(s, parts);
                case MilestoneKind.AmmeterInLoop: return !s.Short && AmmeterMeasuresBattery(s, parts);
                case MilestoneKind.RightDirection:
                    double before = Math.Abs(target - s.InputVoltage), now = Math.Abs(target - s.Output);
                    return s.LoopClosed && !s.Short && before > tolerance && now < before * 0.75;
                default: return false;
            }
        }
    }
}
