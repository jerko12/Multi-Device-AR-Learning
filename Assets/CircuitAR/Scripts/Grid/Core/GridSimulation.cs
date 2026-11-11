using System;
using System.Collections.Generic;
using UnityEngine;

namespace CircuitAR.Grid
{
    /// <summary>
    /// Deterministic, tick-based ("redstone-like") grid simulation. No networking or visuals in here.
    ///
    /// Model:
    ///  * Components (batteries, gates, level inputs/outputs) compute their outputs once per tick from their inputs.
    ///  * Conductors (wires) carry a signal one cell per tick. A component input that is reached through N wire cells
    ///    sees the driver's output from N+1 ticks ago. Directly adjacent components have a delay of 1 tick.
    ///  * Several drivers on the same wires: the highest level wins.
    ///  * Every read uses values from earlier ticks, so the order in which tiles are processed never matters,
    ///    and wire loops cannot "latch" (a loop only carries what a driver emitted in the past).
    /// </summary>
    public sealed class GridSimulation
    {
        /// <summary>Ticks of output history kept per component port. Must exceed the longest wire path.</summary>
        public const int HistoryLength = 256;

        public int Width { get; }
        public int Height { get; }
        public int MaxLevel { get; }
        public int Tick { get; private set; }

        /// <summary>(inputIndex, tick) → level. Feeds level input tiles (their Config is the input index).</summary>
        public Func<int, int, int> InputLevel;

        struct Link
        {
            public Placed Driver;
            public Side DriverSide;
            public int Delay;
        }

        sealed class Placed
        {
            public TileDefinition Def;
            public Vector2Int Cell;
            public int Rotation;
            public int Config;
            public int[] Memory;
            public TileIO IO;
            public byte[,] History;              // components: [world side, tick % HistoryLength]
            public readonly List<Link>[] InLinks = new List<Link>[4];  // components: per world input side
            public List<Link>[] ChannelLinks;    // conductors: per channel
            public readonly int[] LastInputs = new int[4]; // per world side, as of the last tick
        }

        readonly Placed[] m_Cells;
        readonly List<Placed> m_Components = new();
        readonly List<Placed> m_Conductors = new();
        bool m_TopologyDirty = true;

        public GridSimulation(int width, int height, int maxLevel = 4)
        {
            if (width * height > 225) throw new ArgumentException("Grid too large (max 225 cells).");
            Width = width;
            Height = height;
            MaxLevel = maxLevel;
            m_Cells = new Placed[width * height];
        }

        // ------------------------------------------------------------------ Editing

        public bool InBounds(Vector2Int c) => c.x >= 0 && c.y >= 0 && c.x < Width && c.y < Height;

        public void SetTile(Vector2Int cell, TileDefinition def, int rotation, int config)
        {
            if (!InBounds(cell)) return;
            if (def == null) { RemoveTile(cell); return; }
            var p = new Placed
            {
                Def = def,
                Cell = cell,
                Rotation = def.Rotatable ? rotation & 3 : 0,
                // Level tiles use Config as their input/output index, so it is never clamped for them.
                Config = def.IsLevelTile ? config : Mathf.Clamp(config, 0, Mathf.Max(0, def.ConfigOptions - 1)),
                Memory = new int[Mathf.Max(0, def.MemorySize)],
                IO = new TileIO { MaxLevel = MaxLevel },
            };
            if (!def.IsConductor) p.History = new byte[4, HistoryLength];
            m_Cells[Index(cell)] = p;
            m_TopologyDirty = true;
        }

        public void RemoveTile(Vector2Int cell)
        {
            if (!InBounds(cell) || m_Cells[Index(cell)] == null) return;
            m_Cells[Index(cell)] = null;
            m_TopologyDirty = true;
        }

        public void Clear()
        {
            Array.Clear(m_Cells, 0, m_Cells.Length);
            m_TopologyDirty = true;
            Tick = 0;
        }

        public bool TryGetTile(Vector2Int cell, out TileDefinition def, out int rotation, out int config)
        {
            var p = InBounds(cell) ? m_Cells[Index(cell)] : null;
            def = p?.Def;
            rotation = p?.Rotation ?? 0;
            config = p?.Config ?? 0;
            return p != null;
        }

        /// <summary>Back to tick 0: clears all signal history and tile memory (e.g. toggle states).</summary>
        public void Reset()
        {
            Tick = 0;
            foreach (var p in m_Cells)
            {
                if (p == null) continue;
                if (p.History != null) Array.Clear(p.History, 0, p.History.Length);
                Array.Clear(p.Memory, 0, p.Memory.Length);
                Array.Clear(p.LastInputs, 0, 4);
            }
        }

        // ------------------------------------------------------------------ Stepping

        public void Step()
        {
            if (m_TopologyDirty) RebuildTopology();
            Tick++;
            int t = Tick;
            int slot = t % HistoryLength;

            foreach (var c in m_Components)
            {
                var io = c.IO;
                for (int i = 0; i < 4; i++) io.Inputs[i] = 0;

                foreach (var s in Sides.All)
                {
                    int max = 0;
                    var links = c.InLinks[(int)s];
                    if (links != null)
                        foreach (var l in links)
                            max = Mathf.Max(max, Read(l, t));
                    c.LastInputs[(int)s] = max;
                    io.Inputs[(int)Sides.ToLocal(s, c.Rotation)] = max;
                }

                io.Tick = t;
                io.Config = c.Config;
                io.Memory = c.Memory;
                io.External = c.Def.IsLevelTile && InputLevel != null ? InputLevel(c.Config, t) : 0;
                io.ClearOutputs();
                c.Def.Tick(io);

                foreach (var s in Sides.All)
                {
                    var local = Sides.ToLocal(s, c.Rotation);
                    c.History[(int)s, slot] = c.Def.GetPort(local) == PortRole.Output ? (byte)io.Outputs[(int)local] : (byte)0;
                }
            }
        }

        static int Read(in Link l, int tick)
        {
            int past = tick - l.Delay;
            if (past < 1) return 0;
            return l.Driver.History[(int)l.DriverSide, past % HistoryLength];
        }

        // ------------------------------------------------------------------ Topology

        void RebuildTopology()
        {
            m_Components.Clear();
            m_Conductors.Clear();
            foreach (var p in m_Cells)
            {
                if (p == null) continue;
                if (p.Def.IsConductor)
                {
                    m_Conductors.Add(p);
                    int n = Mathf.Max(1, p.Def.ChannelCount);
                    p.ChannelLinks = new List<Link>[n];
                    for (int i = 0; i < n; i++) p.ChannelLinks[i] = new List<Link>();
                }
                else
                {
                    m_Components.Add(p);
                    for (int i = 0; i < 4; i++) p.InLinks[i] = null;
                }
            }

            var visited = new HashSet<int>();
            var queue = new Queue<(Placed node, int channel, int dist)>();

            foreach (var driver in m_Components)
            {
                foreach (var side in Sides.All)
                {
                    if (Role(driver, side) != PortRole.Output) continue;
                    visited.Clear();
                    queue.Clear();
                    Visit(driver, side, driver.Cell + Sides.Offset(side), Sides.Opposite(side), 0, visited, queue);
                    while (queue.Count > 0)
                    {
                        var (node, ch, dist) = queue.Dequeue();
                        foreach (var s in Sides.All)
                            if (ChannelOf(node, s) == ch)
                                Visit(driver, side, node.Cell + Sides.Offset(s), Sides.Opposite(s), dist, visited, queue);
                    }
                }
            }
            m_TopologyDirty = false;
        }

        void Visit(Placed driver, Side driverSide, Vector2Int cell, Side entry, int dist,
                   HashSet<int> visited, Queue<(Placed, int, int)> queue)
        {
            if (!InBounds(cell)) return;
            var q = m_Cells[Index(cell)];
            if (q == null) return;
            var link = new Link { Driver = driver, DriverSide = driverSide, Delay = dist + 1 };

            if (q.Def.IsConductor)
            {
                int ch = ChannelOf(q, entry);
                if (ch < 0 || !visited.Add(Index(cell) * 4 + ch)) return;
                q.ChannelLinks[ch].Add(link);
                queue.Enqueue((q, ch, dist + 1));
            }
            else if (Role(q, entry) == PortRole.Input)
            {
                (q.InLinks[(int)entry] ??= new List<Link>()).Add(link);
            }
        }

        static PortRole Role(Placed p, Side worldSide) => p.Def.GetPort(Sides.ToLocal(worldSide, p.Rotation));
        static int ChannelOf(Placed p, Side worldSide) => p.Def.ChannelOf(Sides.ToLocal(worldSide, p.Rotation));
        int Index(Vector2Int c) => c.y * Width + c.x;

        // ------------------------------------------------------------------ Queries (for views, probe, checker)

        Placed At(Vector2Int c) => InBounds(c) ? m_Cells[Index(c)] : null;

        /// <summary>Signal level on a wire channel right now.</summary>
        public int ChannelLevel(Vector2Int cell, int channel)
        {
            var p = At(cell);
            if (p == null || !p.Def.IsConductor || p.ChannelLinks == null || channel >= p.ChannelLinks.Length) return 0;
            int max = 0;
            // A wire cell k steps from a driver shows what that driver emitted k ticks ago.
            foreach (var l in p.ChannelLinks[channel]) max = Mathf.Max(max, Read(l, Tick));
            return max;
        }

        /// <summary>Highest level a component is emitting right now.</summary>
        public int MaxOutputAt(Vector2Int cell)
        {
            var p = At(cell);
            if (p == null || p.History == null || Tick < 1) return 0;
            int slot = Tick % HistoryLength, max = 0;
            for (int s = 0; s < 4; s++) max = Mathf.Max(max, p.History[s, slot]);
            return max;
        }

        /// <summary>Highest level arriving at a component's inputs in the last tick (used for level outputs).</summary>
        public int MaxInputAt(Vector2Int cell)
        {
            var p = At(cell);
            if (p == null || p.Def.IsConductor) return 0;
            int max = 0;
            for (int s = 0; s < 4; s++) max = Mathf.Max(max, p.LastInputs[s]);
            return max;
        }

        /// <summary>Two display values per cell: wires → (channel 0, channel 1); components → (max out, max in).</summary>
        public void CellDisplay(Vector2Int cell, out int a, out int b)
        {
            var p = At(cell);
            a = b = 0;
            if (p == null) return;
            if (p.Def.IsConductor)
            {
                a = ChannelLevel(cell, 0);
                b = ChannelLevel(cell, 1);
            }
            else
            {
                a = MaxOutputAt(cell);
                b = MaxInputAt(cell);
            }
        }

        /// <summary>Does this wire cell connect towards a neighbour on that side? (for drawing wire arms)</summary>
        public bool ConductorConnects(Vector2Int cell, Side side)
        {
            var p = At(cell);
            if (p == null || !p.Def.IsConductor || ChannelOf(p, side) < 0) return false;
            var n = At(cell + Sides.Offset(side));
            if (n == null) return false;
            var entry = Sides.Opposite(side);
            return n.Def.IsConductor ? ChannelOf(n, entry) >= 0 : Role(n, entry) != PortRole.None;
        }
    }
}
