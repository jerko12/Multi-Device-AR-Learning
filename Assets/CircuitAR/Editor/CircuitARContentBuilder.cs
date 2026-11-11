using System;
using System.Collections.Generic;
using System.IO;
using CircuitAR.Grid;
using CircuitAR.Grid.Tiles;
using UnityEditor;
using UnityEngine;

namespace CircuitAR.EditorTools
{
    /// <summary>
    /// Menu: CircuitAR / Create Default Content.
    /// Creates the default tiles, tools, tool split, levels and the content root in Assets/CircuitAR/Content.
    /// SAFE TO RE-RUN: existing assets are kept as they are (your manual edits survive); only missing ones are created
    /// and missing references are added to the content root.
    /// </summary>
    public static class CircuitARContentBuilder
    {
        public const string Root = "Assets/CircuitAR/Content";
        public const string ContentPath = Root + "/CircuitARContent.asset";

        static readonly Color Grey = new(0.78f, 0.79f, 0.82f);
        static readonly Color Power = new(1f, 0.86f, 0.45f);
        static readonly Color Logic = new(0.62f, 0.8f, 1f);

        [MenuItem("CircuitAR/Create Default Content")]
        public static void CreateMenu()
        {
            var content = EnsureContent();
            Selection.activeObject = content;
            Debug.Log($"[CircuitAR] Content ready: {ContentPath}");
        }

        public static CircuitARContent EnsureContent()
        {
            foreach (var dir in new[] { Root, Root + "/Tiles", Root + "/Tools", Root + "/Levels" }) Directory.CreateDirectory(dir);

            // ---------------- Tiles (order = network id; append only) ----------------
            var wire = Tile<WireTile>("Wire", "Wire", "", "Carries power to every connected neighbour, one cell per tick. Draw by dragging.", Grey);
            var crossing = Tile<CrossingTile>("Crossing", "Crossing", "", "Two wires crossing without touching.", Grey);
            var battery = Tile<BatteryTile>("Battery", "Battery", "+1.5V", "Adds 1.5 V to a signal that is on. Points the way power flows.", Power);
            var resistor = Tile<ResistorTile>("Resistor", "Resistor", "-1.5V", "Takes 1.5 V off a signal.", Power);
            var not = Tile<NotTile>("NOT", "NOT", "NOT", "On (1.5 V) when its input is off, off when its input is on.", Logic);
            var and = Tile<AndTile>("AND", "AND", "AND", "On (1.5 V) when both side inputs are on.", Logic);
            var or = Tile<OrTile>("OR", "OR", "OR", "On (1.5 V) when at least one side input is on.", Logic);
            var toggle = Tile<ToggleTile>("Toggle", "Toggle", "TOGGLE", "Flips between on (1.5 V) and off every time its input turns on.", Logic);
            var delay = Tile<DelayTile>("Delay", "Delay", "DELAY", "Passes the signal on a few ticks later (A button changes how many).", Logic);
            var input = Tile<LevelInputTile>("LevelInput", "Input", "IN", "Power source of the level.", Grey);
            var output = Tile<LevelOutputTile>("LevelOutput", "Output", "OUT", "Lamp that must match its rule and voltage.", Grey);

            // ---------------- Tools ----------------
            var wiring = Tool("Wiring", "Wiring", "Connects things: draws wires and crossings.", new TileDefinition[] { wire, crossing }, ToolAbility.None);
            var powerTool = Tool("Power", "Power", "Decides how strong: batteries add voltage, resistors remove it.", new TileDefinition[] { battery, resistor }, ToolAbility.None);
            var logicTool = Tool("Logic", "Logic", "Decides when: NOT, AND, OR, Toggle and Delay.", new TileDefinition[] { not, and, or, toggle, delay }, ToolAbility.None);
            var meter = Tool("Multimeter", "Multimeter", "Knows what is happening: measures voltages, controls time and starts tests.",
                             Array.Empty<TileDefinition>(), ToolAbility.Measure | ToolAbility.TimeControl | ToolAbility.Test);

            // ---------------- Tool split per group size ----------------
            var setup = LoadOrCreate<ToolSetup>(Root + "/ToolSetup.asset", s =>
            {
                s.splits = new List<ToolSetup.GroupSplit>
                {
                    Split("1 student", new[] { wiring, powerTool, logicTool, meter }),
                    Split("2 students", new[] { wiring, powerTool }, new[] { logicTool, meter }),
                    Split("3 students", new[] { wiring }, new[] { powerTool, meter }, new[] { logicTool }),
                    Split("4 students", new[] { wiring }, new[] { powerTool }, new[] { logicTool }, new[] { meter }),
                };
            });

            // ---------------- Levels ----------------
            var levels = new List<LevelDefinition>
            {
                Level("01_Connect", l =>
                {
                    l.title = "1. Connect";
                    l.goal = "Bring power from A to lamp O1.";
                    l.inputs.Add(Input("A", 0, 2));
                    l.outputs.Add(Output("O1", 7, 2, 1, new FollowRule { input = 0 }));
                    l.inventory.Add(new InventoryEntry(wire, 10));
                    for (int x = 1; x <= 6; x++) l.referenceSolution.Add(new PlacedTileData(wire, x, 2));
                }),
                Level("02_Stronger", l =>
                {
                    l.title = "2. Stronger";
                    l.goal = "O1 needs 3 V, but A only gives 1.5 V.";
                    l.inputs.Add(Input("A", 0, 2));
                    l.outputs.Add(Output("O1", 7, 2, 2, new FollowRule { input = 0 }));
                    l.inventory.Add(new InventoryEntry(wire, 10));
                    l.inventory.Add(new InventoryEntry(battery, 2));
                    l.inventory.Add(new InventoryEntry(resistor, 1));
                    Row(l, wire, 2, 1, 2);
                    l.referenceSolution.Add(new PlacedTileData(battery, 3, 2));
                    Row(l, wire, 2, 4, 6);
                }),
                Level("03_Opposite", l =>
                {
                    l.title = "3. Opposite";
                    l.goal = "O1 must be on when A is off, and off when A is on. At 3 V.";
                    l.inputs.Add(Input("A", 0, 2));
                    l.outputs.Add(Output("O1", 7, 2, 2, new InvertRule { input = 0 }));
                    l.inventory.Add(new InventoryEntry(wire, 10));
                    l.inventory.Add(new InventoryEntry(battery, 2));
                    l.inventory.Add(new InventoryEntry(not, 1));
                    Row(l, wire, 2, 1, 2);
                    l.referenceSolution.Add(new PlacedTileData(not, 3, 2));
                    l.referenceSolution.Add(new PlacedTileData(battery, 4, 2));
                    Row(l, wire, 2, 5, 6);
                }),
                Level("04_FlipIt", l =>
                {
                    l.title = "4. Flip it";
                    l.goal = "Three lamps, all 3 V: one follows A, one does the opposite, one flips every time A turns on.";
                    l.inputs.Add(Input("A", 0, 3));
                    l.outputs.Add(Output("O1", 7, 5, 2, new FollowRule { input = 0 }));
                    l.outputs.Add(Output("O2", 7, 3, 2, new InvertRule { input = 0 }));
                    l.outputs.Add(Output("O3", 7, 1, 2, new ToggleRule { input = 0 }));
                    l.inventory.Add(new InventoryEntry(wire, 20));
                    l.inventory.Add(new InventoryEntry(battery, 3));
                    l.inventory.Add(new InventoryEntry(not, 1));
                    l.inventory.Add(new InventoryEntry(toggle, 1));
                    // Split A into three paths.
                    foreach (var (x, y) in new[] { (1, 3), (1, 4), (1, 5), (2, 3), (1, 2), (1, 1) }) l.referenceSolution.Add(new PlacedTileData(wire, x, y));
                    // O1: boost to 3 V.
                    l.referenceSolution.Add(new PlacedTileData(battery, 2, 5));
                    Row(l, wire, 5, 3, 6);
                    // O2: NOT then boost.
                    l.referenceSolution.Add(new PlacedTileData(not, 3, 3));
                    l.referenceSolution.Add(new PlacedTileData(battery, 4, 3));
                    Row(l, wire, 3, 5, 6);
                    // O3: Toggle then boost.
                    l.referenceSolution.Add(new PlacedTileData(toggle, 2, 1));
                    l.referenceSolution.Add(new PlacedTileData(battery, 3, 1));
                    Row(l, wire, 1, 4, 6);
                }),
                Level("05_Both", l =>
                {
                    l.title = "5. Both";
                    l.goal = "O1 (3 V) may only be on when A and B are both on.";
                    l.inputs.Add(Input("A", 0, 4));
                    l.inputs.Add(Input("B", 0, 1, 32, 32));
                    l.outputs.Add(Output("O1", 7, 3, 2, new AndRule { inputA = 0, inputB = 1 }));
                    l.inventory.Add(new InventoryEntry(wire, 14));
                    l.inventory.Add(new InventoryEntry(battery, 2));
                    l.inventory.Add(new InventoryEntry(and, 1));
                    l.inventory.Add(new InventoryEntry(or, 1));
                    Row(l, wire, 4, 1, 4);
                    Row(l, wire, 1, 1, 4);
                    l.referenceSolution.Add(new PlacedTileData(wire, 4, 2));
                    l.referenceSolution.Add(new PlacedTileData(and, 4, 3));
                    l.referenceSolution.Add(new PlacedTileData(battery, 5, 3));
                    l.referenceSolution.Add(new PlacedTileData(wire, 6, 3));
                }),
                Level("06_Mix", l =>
                {
                    l.title = "6. Mix";
                    l.goal = "O1 (3 V) is on when A or B is on. O2 (only 1.5 V!) is the opposite of B.";
                    l.inputs.Add(Input("A", 0, 4));
                    l.inputs.Add(Input("B", 0, 1, 32, 32));
                    l.outputs.Add(Output("O1", 7, 4, 2, new OrRule { inputA = 0, inputB = 1 }));
                    l.outputs.Add(Output("O2", 7, 1, 1, new InvertRule { input = 1 }));
                    l.inventory.Add(new InventoryEntry(wire, 20));
                    l.inventory.Add(new InventoryEntry(battery, 2));
                    l.inventory.Add(new InventoryEntry(resistor, 1));
                    l.inventory.Add(new InventoryEntry(not, 1));
                    l.inventory.Add(new InventoryEntry(and, 1));
                    l.inventory.Add(new InventoryEntry(or, 1));
                    Row(l, wire, 4, 1, 4);
                    l.referenceSolution.Add(new PlacedTileData(or, 4, 3));
                    l.referenceSolution.Add(new PlacedTileData(battery, 5, 3));
                    l.referenceSolution.Add(new PlacedTileData(wire, 6, 3));
                    l.referenceSolution.Add(new PlacedTileData(wire, 6, 4));
                    foreach (var (x, y) in new[] { (1, 1), (2, 1), (3, 1), (3, 2), (4, 2), (2, 0) }) l.referenceSolution.Add(new PlacedTileData(wire, x, y));
                    l.referenceSolution.Add(new PlacedTileData(not, 3, 0));
                    foreach (var (x, y) in new[] { (4, 0), (5, 0), (6, 0), (6, 1) }) l.referenceSolution.Add(new PlacedTileData(wire, x, y));
                }),
            };

            // ---------------- Content root ----------------
            var content = LoadOrCreate<CircuitARContent>(ContentPath, _ => { });
            AddMissing(content.tiles, wire, crossing, battery, resistor, not, and, or, toggle, delay, input, output);
            AddMissing(content.tools, wiring, powerTool, logicTool, meter);
            AddMissing(content.levels, levels.ToArray());
            if (content.toolSetup == null) content.toolSetup = setup;
            if (content.inputTile == null) content.inputTile = input;
            if (content.outputTile == null) content.outputTile = output;
            EditorUtility.SetDirty(content);
            AssetDatabase.SaveAssets();
            return content;
        }

        // ------------------------------------------------------------------ Helpers

        static T LoadOrCreate<T>(string path, Action<T> init) where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null) return asset;
            asset = ScriptableObject.CreateInstance<T>();
            init(asset);
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        static T Tile<T>(string file, string displayName, string shortLabel, string description, Color color) where T : TileDefinition
        {
            return LoadOrCreate<T>($"{Root}/Tiles/{file}.asset", t =>
            {
                var so = new SerializedObject(t);
                so.FindProperty("displayName").stringValue = displayName;
                so.FindProperty("shortLabel").stringValue = shortLabel;
                so.FindProperty("description").stringValue = description;
                so.FindProperty("bodyColor").colorValue = color;
                so.ApplyModifiedPropertiesWithoutUndo();
            });
        }

        static ToolDefinition Tool(string file, string displayName, string description, IEnumerable<TileDefinition> tiles, ToolAbility abilities) =>
            LoadOrCreate<ToolDefinition>($"{Root}/Tools/{file}.asset", t => t.EditorSetup(displayName, description, tiles, abilities));

        static ToolSetup.GroupSplit Split(string label, params ToolDefinition[][] seats)
        {
            var split = new ToolSetup.GroupSplit { label = label };
            foreach (var s in seats) split.seats.Add(new ToolSetup.SeatTools { tools = new List<ToolDefinition>(s) });
            return split;
        }

        static LevelDefinition Level(string file, Action<LevelDefinition> init) =>
            LoadOrCreate<LevelDefinition>($"{Root}/Levels/{file}.asset", init);

        static LevelInput Input(string label, int x, int y, int on = 16, int off = 16) =>
            new() { label = label, cell = new Vector2Int(x, y), level = 1, onTicks = on, offTicks = off };

        static LevelOutput Output(string label, int x, int y, int required, ExpectationRule rule) =>
            new() { label = label, cell = new Vector2Int(x, y), requiredLevel = required, rule = rule };

        static void Row(LevelDefinition l, TileDefinition tile, int y, int fromX, int toX)
        {
            for (int x = fromX; x <= toX; x++) l.referenceSolution.Add(new PlacedTileData(tile, x, y));
        }

        static void AddMissing<T>(List<T> list, params T[] items) where T : UnityEngine.Object
        {
            foreach (var i in items) if (i != null && !list.Contains(i)) list.Add(i);
        }
    }
}
