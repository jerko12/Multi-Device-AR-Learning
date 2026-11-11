using System.Collections.Generic;
using System.Text;
using CircuitAR.Grid.Tiles;
using UnityEngine;

namespace CircuitAR.Grid
{
    /// <summary>
    /// The single root asset that holds all content. The index of a tile/tool in these lists is its network id,
    /// so ALWAYS APPEND new tiles/tools at the end (never reorder or remove while a build is in use).
    /// </summary>
    [CreateAssetMenu(menuName = "CircuitAR/Content Root", fileName = "CircuitARContent")]
    public class CircuitARContent : ScriptableObject
    {
        [Header("Content (append only)")]
        public List<TileDefinition> tiles = new();
        public List<ToolDefinition> tools = new();
        public ToolSetup toolSetup;
        public List<LevelDefinition> levels = new();
        public LevelInputTile inputTile;
        public LevelOutputTile outputTile;

        [Header("Simulation")]
        [Range(1, 6)] public int maxLevel = 4;
        public float voltsPerLevel = 1.5f;
        [Range(0.5f, 20f)] public float ticksPerSecond = 5f;

        [Header("Board")]
        public float cellSize = 0.05f;
        [Tooltip("Colour per voltage step: index 0 = off, 1 = 1.5 V, ...")]
        public Color[] levelColors =
        {
            new(0.20f, 0.21f, 0.24f),
            new(1.00f, 0.86f, 0.35f),
            new(1.00f, 0.60f, 0.15f),
            new(0.95f, 0.30f, 0.20f),
            new(0.85f, 0.25f, 0.70f),
            new(0.60f, 0.30f, 0.95f),
            new(1f, 1f, 1f),
        };

        [Header("Design elements (defaults)")]
        public SessionRules defaultRules = SessionRules.Default;

        public int TileId(TileDefinition t) => tiles.IndexOf(t);
        public TileDefinition Tile(int id) => id >= 0 && id < tiles.Count ? tiles[id] : null;
        public int ToolIndex(ToolDefinition t) => tools.IndexOf(t);
        public ToolDefinition Tool(int index) => index >= 0 && index < tools.Count ? tools[index] : null;
        public LevelDefinition Level(int index) => index >= 0 && index < levels.Count ? levels[index] : null;

        public string Volts(int level) => (level * voltsPerLevel).ToString("0.#") + " V";
        public Color LevelColor(int level) => levelColors.Length == 0 ? Color.white : levelColors[Mathf.Clamp(level, 0, levelColors.Length - 1)];

        /// <summary>Bit mask (bit i = tools[i]) → "Wiring + Power".</summary>
        public string ToolNames(int mask, string separator = " + ")
        {
            var sb = new StringBuilder();
            for (int i = 0; i < tools.Count; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                if (sb.Length > 0) sb.Append(separator);
                sb.Append(tools[i].DisplayName);
            }
            return sb.Length > 0 ? sb.ToString() : "no tool";
        }

        /// <summary>First tool in the mask that owns this tile, or null.</summary>
        public ToolDefinition ToolOwning(TileDefinition tile)
        {
            foreach (var t in tools) if (t.Owns(tile)) return t;
            return null;
        }

        public bool MaskOwns(int mask, TileDefinition tile)
        {
            for (int i = 0; i < tools.Count; i++)
                if ((mask & (1 << i)) != 0 && tools[i].Owns(tile)) return true;
            return false;
        }

        public bool MaskHas(int mask, ToolAbility ability)
        {
            for (int i = 0; i < tools.Count; i++)
                if ((mask & (1 << i)) != 0 && tools[i].Has(ability)) return true;
            return false;
        }
    }
}
