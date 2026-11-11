using System;
using System.Collections.Generic;
using UnityEngine;

namespace CircuitAR.Grid
{
    /// <summary>
    /// Which tools each seat gets, per group size. Entry 0 = 1 student, entry 1 = 2 students, ... entry 3 = 4 students.
    /// Every tool should appear exactly once per group size so the group needs everyone (jigsaw).
    /// </summary>
    [CreateAssetMenu(menuName = "CircuitAR/Tool Setup", fileName = "ToolSetup")]
    public class ToolSetup : ScriptableObject
    {
        [Serializable]
        public class SeatTools
        {
            public List<ToolDefinition> tools = new();
        }

        [Serializable]
        public class GroupSplit
        {
            public string label;
            public List<SeatTools> seats = new();
        }

        public List<GroupSplit> splits = new();

        /// <summary>Tools for the student with the given rank (0-based, ordered by seat) in a group of size n.</summary>
        public IReadOnlyList<ToolDefinition> ToolsFor(int groupSize, int rank)
        {
            if (splits.Count == 0 || groupSize < 1) return Array.Empty<ToolDefinition>();
            var split = splits[Mathf.Clamp(groupSize - 1, 0, splits.Count - 1)];
            if (rank < 0 || rank >= split.seats.Count) return Array.Empty<ToolDefinition>();
            return split.seats[rank].tools;
        }
    }
}
