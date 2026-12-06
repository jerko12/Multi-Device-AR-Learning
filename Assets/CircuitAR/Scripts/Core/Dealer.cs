using System;
using System.Collections.Generic;

namespace CircuitAR
{
    /// <summary>
    /// Random role dealing. Rules from the design document:
    ///  1. only the tools the puzzle needs, plus at most one extra;
    ///  2. each tool goes to exactly one player;
    ///  3. every player gets at least one tool;
    ///  4. nobody holds every tool the puzzle needs;
    ///  5. the deal changes every round, so players use most tools across a session.
    /// </summary>
    public static class Dealer
    {
        /// <param name="players">Number of players (1..4). One player gets everything (solo testing).</param>
        /// <param name="neededMask">Tools the puzzle needs.</param>
        /// <param name="extraMask">Tools that may be added as the one extra.</param>
        /// <param name="previous">Tool masks of the previous round per player, or null.</param>
        /// <param name="history">How often each player held each tool so far ([player, tool]), or null.</param>
        /// <returns>A tool mask per player.</returns>
        public static int[] Deal(int players, int neededMask, int extraMask, Random rng, int[] previous = null, int[,] history = null)
        {
            players = Math.Max(1, players);
            neededMask &= Tools.AllMask;
            extraMask &= Tools.AllMask & ~neededMask;

            var tools = new List<int>();
            for (int t = 0; t < Tools.Count; t++) if ((neededMask & (1 << t)) != 0) tools.Add(t);

            var extras = new List<int>();
            for (int t = 0; t < Tools.Count; t++) if ((extraMask & (1 << t)) != 0) extras.Add(t);
            Shuffle(extras, rng);

            // Rule 3 needs a tool per player. If the puzzle has too few, fill up from the extras, then from any other tool.
            bool addedExtra = false;
            while (tools.Count < players)
            {
                int pick = -1;
                if (extras.Count > 0) { pick = extras[0]; extras.RemoveAt(0); }
                else
                    for (int t = 0; t < Tools.Count && pick < 0; t++)
                        if (!tools.Contains(t)) pick = t;
                if (pick < 0) break;
                tools.Add(pick);
                addedExtra = true;
            }
            if (!addedExtra && extras.Count > 0 && rng.Next(2) == 0) tools.Add(extras[0]);

            if (players == 1)
            {
                int all = 0;
                foreach (int t in tools) all |= 1 << t;
                return new[] { all };
            }

            int[] best = null;
            int bestScore = int.MaxValue;
            for (int attempt = 0; attempt < 60; attempt++)
            {
                Shuffle(tools, rng);
                var deal = new int[players];
                int start = rng.Next(players);
                for (int i = 0; i < tools.Count; i++) deal[(start + i) % players] |= 1 << tools[i];

                bool valid = true;
                for (int p = 0; p < players; p++)
                    if ((deal[p] & neededMask) == neededMask && Tools.CountBits(neededMask) > 1) valid = false;
                if (!valid && attempt < 59 && best != null) continue;

                int score = valid ? 0 : 1000;
                for (int p = 0; p < players; p++)
                    for (int t = 0; t < Tools.Count; t++)
                    {
                        if ((deal[p] & (1 << t)) == 0) continue;
                        if (previous != null && p < previous.Length && (previous[p] & (1 << t)) != 0) score += 10;
                        if (history != null && p < history.GetLength(0)) score += history[p, t];
                    }
                if (score < bestScore) { bestScore = score; best = deal; }
                if (score == 0) break;
            }
            return best;
        }

        static void Shuffle(List<int> list, Random rng)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                int t = list[i]; list[i] = list[j]; list[j] = t;
            }
        }
    }
}
