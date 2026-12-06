using System;
using System.Collections.Generic;

namespace CircuitAR
{
    /// <summary>
    /// The dealt tools. A tool and the part it places are the same thing, so one enum covers both.
    /// New tools go at the end: the numbers are synced and stored in the config asset.
    /// </summary>
    public enum PartType : byte { Wire, Resistor, Battery, Switch, Voltmeter, Ammeter, Diode }

    public static class Tools
    {
        public const int Count = 7;
        public const int AllMask = (1 << Count) - 1;

        public static int Bit(PartType t) => 1 << (int)t;
        public static bool Has(int mask, PartType t) => (mask & Bit(t)) != 0;

        public static int Mask(IEnumerable<PartType> tools)
        {
            int m = 0;
            if (tools != null) foreach (var t in tools) m |= Bit(t);
            return m;
        }

        public static int CountBits(int mask)
        {
            int n = 0;
            for (int i = 0; i < Count; i++) if ((mask & (1 << i)) != 0) n++;
            return n;
        }

        /// <summary>Everything but the voltmeter carries current (the ammeter like a wire). The voltmeter only observes.</summary>
        public static bool IsElectrical(PartType t) => t != PartType.Voltmeter && (int)t < Count;

        /// <summary>Resistor, battery, switch, ammeter and diode sit between two neighbouring snap points.</summary>
        public static bool NeedsAdjacent(PartType t) =>
            t == PartType.Resistor || t == PartType.Battery || t == PartType.Switch || t == PartType.Ammeter || t == PartType.Diode;

        /// <summary>A poke changes it: resistor value, cell or diode turned round, switch opened or closed.</summary>
        public static bool Tappable(PartType t) => t == PartType.Resistor || t == PartType.Battery || t == PartType.Switch || t == PartType.Diode;
    }

    /// <summary>
    /// One part on the board: an edge between two nodes.
    /// Value: ohms for a resistor, volts for a battery. Flag: battery or diode turned round / switch closed.
    /// </summary>
    public partial struct Part
    {
        public ushort Id;
        public PartType Type;
        public byte A, B;
        public float Value;
        public bool Flag;
        /// <summary>Seat (0..3) of the player who placed it, -1 for the tutorial demo.</summary>
        public sbyte Owner;

        public bool SameSpot(int a, int b) => (A == a && B == b) || (A == b && B == a);
        public string Position => Grid.Name(A) + "-" + Grid.Name(B);
    }

    /// <summary>
    /// Board topology: a 6 x 4 grid of snap points (A1..F4, row 1 is the far side) plus the four terminals.
    /// 28 nodes in total. Everything that is synced uses these node numbers, never room positions.
    /// </summary>
    public static class Grid
    {
        public const int Cols = 6, Rows = 4;
        public const int GridNodes = Cols * Rows;
        public const int InPlus = 24, InMinus = 25, OutPlus = 26, OutMinus = 27;
        public const int NodeCount = 28;
        public const byte None = 255;

        public static int Node(int col, int row) => col + row * Cols;
        public static bool IsTerminal(int n) => n >= GridNodes && n < NodeCount;
        public static bool IsValid(int n) => n >= 0 && n < NodeCount;

        /// <summary>Column, with the input terminals at -1 and the output terminals at 6.</summary>
        public static int Col(int n) => n < GridNodes ? n % Cols : (n == InPlus || n == InMinus ? -1 : Cols);

        /// <summary>Row, 0 = far side. The + terminals are on row 0, the - terminals on the last row.</summary>
        public static int Row(int n) => n < GridNodes ? n / Cols : (n == InPlus || n == OutPlus ? 0 : Rows - 1);

        public static bool Adjacent(int a, int b)
        {
            if (!IsValid(a) || !IsValid(b) || a == b) return false;
            return Math.Abs(Col(a) - Col(b)) + Math.Abs(Row(a) - Row(b)) == 1;
        }

        /// <summary>The node at a column and row (terminals at column -1 and 6), or -1 if there is none.</summary>
        public static int NodeAt(int col, int row)
        {
            if (col >= 0 && col < Cols) return row >= 0 && row < Rows ? Node(col, row) : -1;
            if (col == -1) return row == 0 ? InPlus : row == Rows - 1 ? InMinus : -1;
            if (col == Cols) return row == 0 ? OutPlus : row == Rows - 1 ? OutMinus : -1;
            return -1;
        }

        /// <summary>
        /// Every node a straight wire from a to b touches, in order, including both ends.
        /// A long wire is connected to each snap point it passes over, so another wire can join it in the middle.
        /// </summary>
        public static void Path(int a, int b, List<int> nodes)
        {
            nodes.Clear();
            nodes.Add(a);
            if (a == b) return;
            int dc = Col(b) - Col(a), dr = Row(b) - Row(a);
            int steps = Gcd(Math.Abs(dc), Math.Abs(dr));
            for (int i = 1; i < steps; i++)
            {
                int n = NodeAt(Col(a) + dc / steps * i, Row(a) + dr / steps * i);
                if (n >= 0) nodes.Add(n);
            }
            nodes.Add(b);
        }

        static int Gcd(int x, int y)
        {
            while (y != 0) { int t = x % y; x = y; y = t; }
            return x;
        }

        public static string Name(int n)
        {
            switch (n)
            {
                case InPlus: return "IN+";
                case InMinus: return "IN-";
                case OutPlus: return "OUT+";
                case OutMinus: return "OUT-";
            }
            if (n < 0 || n >= GridNodes) return "?";
            return ((char)('A' + n % Cols)).ToString() + (n / Cols + 1);
        }

        /// <summary>Reads "B3", "IN+", "OUT-" ... Returns -1 if it is not a node name.</summary>
        public static int Parse(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return -1;
            name = name.Trim().ToUpperInvariant();
            switch (name)
            {
                case "IN+": return InPlus;
                case "IN-": return InMinus;
                case "OUT+": return OutPlus;
                case "OUT-": return OutMinus;
            }
            if (name.Length != 2) return -1;
            int col = name[0] - 'A', row = name[1] - '1';
            return col >= 0 && col < Cols && row >= 0 && row < Rows ? Node(col, row) : -1;
        }

        /// <summary>Puts the left / far node first, so a part on a given spot always has the same A and B.</summary>
        public static void Order(ref byte a, ref byte b)
        {
            int ka = Col(a) * 10 + Row(a), kb = Col(b) * 10 + Row(b);
            if (kb < ka) { var t = a; a = b; b = t; }
        }
    }

    public enum PlaceError : byte { None, BadNode, NeedsTwoPoints, NotNeighbours, SpotTaken, TooMany }

    /// <summary>Where a part may go. Used by the host to decide and by the headsets for the ghost preview.</summary>
    public static class CircuitRules
    {
        public const int MaxParts = 60;
        public const int MaxVoltmeters = 2;

        public static PlaceError CanPlace(IReadOnlyList<Part> parts, PartType type, int a, int b, int ignoreId = -1)
        {
            if (!Grid.IsValid(a) || !Grid.IsValid(b)) return PlaceError.BadNode;

            if (a == b) return PlaceError.NeedsTwoPoints;
            if (Tools.NeedsAdjacent(type) && !Grid.Adjacent(a, b)) return PlaceError.NotNeighbours;

            // A wire covers every stretch between the points it passes; other electrical parts cover one stretch.
            // Two electrical parts may not share a stretch (a wire over a resistor would silently short it).
            List<int> mine = null, theirs = null;
            if (Tools.IsElectrical(type))
            {
                mine = new List<int>();
                theirs = new List<int>();
                Stretches(type, a, b, mine);
            }

            int count = 0, voltmeters = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (p.Id == ignoreId) continue;
                count++;
                if (p.Type == PartType.Voltmeter) voltmeters++;
                if (type == PartType.Voltmeter && p.Type == PartType.Voltmeter && p.SameSpot(a, b)) return PlaceError.SpotTaken;
                if (mine == null || !Tools.IsElectrical(p.Type)) continue;
                Stretches(p.Type, p.A, p.B, theirs);
                for (int m = 0; m < mine.Count; m += 2)
                    for (int t = 0; t < theirs.Count; t += 2)
                        if ((mine[m] == theirs[t] && mine[m + 1] == theirs[t + 1]) || (mine[m] == theirs[t + 1] && mine[m + 1] == theirs[t]))
                            return PlaceError.SpotTaken;
            }
            if (count >= MaxParts) return PlaceError.TooMany;
            if (type == PartType.Voltmeter && voltmeters >= MaxVoltmeters) return PlaceError.TooMany;
            return PlaceError.None;
        }

        /// <summary>Pairs of nodes (flat list: a0, b0, a1, b1 ...) that a part electrically joins.</summary>
        static void Stretches(PartType type, int a, int b, List<int> pairs)
        {
            pairs.Clear();
            if (type != PartType.Wire) { pairs.Add(a); pairs.Add(b); return; }
            var path = new List<int>();
            Grid.Path(a, b, path);
            for (int i = 0; i + 1 < path.Count; i++) { pairs.Add(path[i]); pairs.Add(path[i + 1]); }
        }

        public static string Describe(PlaceError e)
        {
            switch (e)
            {
                case PlaceError.NeedsTwoPoints: return "Needs two different points";
                case PlaceError.NotNeighbours: return "Fits between two neighbouring points";
                case PlaceError.SpotTaken: return "That spot is taken";
                case PlaceError.TooMany: return "No more of these";
                case PlaceError.BadNode: return "Not on the board";
                default: return "";
            }
        }
    }
}
