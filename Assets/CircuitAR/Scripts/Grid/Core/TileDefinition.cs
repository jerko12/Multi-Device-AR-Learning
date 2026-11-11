using UnityEngine;

namespace CircuitAR.Grid
{
    /// <summary>How the default (no prefab) visual of a tile is drawn.</summary>
    public enum TileShape { Block, Wire, Crossing, Lamp, Source }

    /// <summary>
    /// Base class for everything that can sit in a grid cell.
    ///
    /// TO ADD A NEW TILE:
    ///   1. Create a class   [CreateAssetMenu(menuName = "CircuitAR/Tiles/My Tile")] public class MyTile : TileDefinition
    ///   2. Override GetPort() to say which local sides are inputs / outputs, and Tick() for the behaviour.
    ///   3. Create the asset (Assets → Create → CircuitAR → Tiles), add it to CircuitARContent.tiles (append at the end!)
    ///      and to the ToolDefinition that should own it.
    /// Rotation, timing, networking, logging and visuals are handled for you.
    /// </summary>
    public abstract class TileDefinition : ScriptableObject
    {
        [SerializeField] string displayName;
        [Tooltip("Short text printed on the tile itself, e.g. NOT.")]
        [SerializeField] string shortLabel;
        [TextArea(2, 4)] [SerializeField] string description;
        [SerializeField] Sprite icon;
        [Tooltip("Optional custom model. Model its front along +X and its size for a 1×1 cell (cell size = 1). Leave empty for the default look.")]
        [SerializeField] GameObject visualPrefab;
        [SerializeField] Color bodyColor = new(0.85f, 0.85f, 0.88f);

        public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
        public string ShortLabel => string.IsNullOrEmpty(shortLabel) ? DisplayName : shortLabel;
        public string Description => description;
        public Sprite Icon => icon;
        public GameObject VisualPrefab => visualPrefab;
        public Color BodyColor => bodyColor;

        /// <summary>Role of a local side. Signals only enter through Input sides and leave through Output sides.</summary>
        public abstract PortRole GetPort(LocalSide side);

        /// <summary>The tile's behaviour, run once per tick. Read inputs with io.In(), write with io.Out().</summary>
        public virtual void Tick(TileIO io) { }

        // ---- Conductors (wires) -------------------------------------------------------------------------
        /// <summary>Conductors pass signals instantly per cell (1 tick per cell) and are not "components".</summary>
        public virtual bool IsConductor => false;
        /// <summary>For conductors: how many separate channels (a crossing has 2).</summary>
        public virtual int ChannelCount => 0;
        /// <summary>For conductors: the channel a local side belongs to, or -1 if that side is closed.</summary>
        public virtual int ChannelOf(LocalSide side) => -1;

        // ---- Options ------------------------------------------------------------------------------------
        public virtual bool Rotatable => true;
        /// <summary>Number of settings the configure button cycles through (1 = no settings).</summary>
        public virtual int ConfigOptions => 1;
        public virtual string ConfigLabel(int config) => null;
        /// <summary>Ints of memory each placed instance gets (e.g. toggle state).</summary>
        public virtual int MemorySize => 0;
        /// <summary>Level-owned tiles (inputs/outputs) can never be placed or removed by students.</summary>
        public virtual bool IsLevelTile => false;
        public virtual TileShape Shape => TileShape.Block;
    }
}
