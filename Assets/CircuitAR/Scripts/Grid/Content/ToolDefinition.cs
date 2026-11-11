using System;
using System.Collections.Generic;
using UnityEngine;

namespace CircuitAR.Grid
{
    /// <summary>Extra things a tool can do besides placing its tiles.</summary>
    [Flags]
    public enum ToolAbility
    {
        None = 0,
        /// <summary>Point at a cell to show its voltage to everyone.</summary>
        Measure = 1 << 0,
        /// <summary>Play / pause / step / reset the simulation (when the "only time tool controls time" rule is on).</summary>
        TimeControl = 1 << 1,
        /// <summary>Start an official test run.</summary>
        Test = 1 << 2,
    }

    /// <summary>
    /// One jigsaw tool: the tiles it may place/rotate/remove and its extra abilities.
    /// Create via Assets → Create → CircuitAR → Tool, then add to CircuitARContent.tools and to the ToolSetup.
    /// </summary>
    [CreateAssetMenu(menuName = "CircuitAR/Tool", fileName = "Tool")]
    public class ToolDefinition : ScriptableObject
    {
        [SerializeField] string displayName;
        [TextArea(2, 4)] [SerializeField] string description;
        [SerializeField] Sprite icon;
        [SerializeField] List<TileDefinition> tiles = new();
        [SerializeField] ToolAbility abilities;

        public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
        public string Description => description;
        public Sprite Icon => icon;
        public IReadOnlyList<TileDefinition> Tiles => tiles;
        public ToolAbility Abilities => abilities;

        public bool Owns(TileDefinition tile) => tile != null && tiles.Contains(tile);
        public bool Has(ToolAbility ability) => (abilities & ability) != 0;

#if UNITY_EDITOR
        public void EditorSetup(string newName, string newDescription, IEnumerable<TileDefinition> newTiles, ToolAbility newAbilities)
        {
            displayName = newName;
            description = newDescription;
            tiles = new List<TileDefinition>(newTiles);
            abilities = newAbilities;
        }
#endif
    }
}
