using System.Collections.Generic;
using CircuitAR.Grid;
using NUnit.Framework;
using UnityEditor;

namespace CircuitAR.Tests
{
    /// <summary>Every level in the content root must be valid, solvable by its reference solution, and NOT solved by an empty board.</summary>
    public class LevelSolutionTests
    {
        const string ContentPath = "Assets/CircuitAR/Content/CircuitARContent.asset";

        static CircuitARContent Content => AssetDatabase.LoadAssetAtPath<CircuitARContent>(ContentPath);

        static IEnumerable<int> LevelIndices()
        {
            var c = Content;
            if (c == null) yield break;
            for (int i = 0; i < c.levels.Count; i++) yield return i;
        }

        [Test]
        public void ContentExists() => Assert.IsNotNull(Content, "Run CircuitAR → Create Default Content first.");

        [TestCaseSource(nameof(LevelIndices))]
        public void Level_IsValid(int index)
        {
            var problems = Content.levels[index].Validate();
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        [TestCaseSource(nameof(LevelIndices))]
        public void Level_ReferenceSolutionSolves(int index)
        {
            var level = Content.levels[index];
            Assert.IsTrue(LevelRunner.Solves(Content, level, level.referenceSolution, out _), $"{level.name} is not solved by its reference solution");
        }

        [TestCaseSource(nameof(LevelIndices))]
        public void Level_EmptyBoardDoesNotSolve(int index)
        {
            var level = Content.levels[index];
            Assert.IsFalse(LevelRunner.Solves(Content, level, new List<PlacedTileData>(), out _), $"{level.name} is solved without doing anything");
        }

        [TestCaseSource(nameof(LevelIndices))]
        public void Level_ReferenceSolutionFitsInventory(int index)
        {
            var level = Content.levels[index];
            var used = new Dictionary<TileDefinition, int>();
            foreach (var p in level.referenceSolution) used[p.tile] = used.TryGetValue(p.tile, out var n) ? n + 1 : 1;
            foreach (var kv in used)
            {
                int limit = level.InventoryCount(kv.Key);
                Assert.IsTrue(limit < 0 || kv.Value <= limit, $"{level.name}: solution uses {kv.Value}× {kv.Key.name}, inventory allows {limit}");
            }
        }
    }
}
