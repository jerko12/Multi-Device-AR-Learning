using System.Collections.Generic;
using CircuitAR.Grid;
using UnityEditor;
using UnityEngine;

namespace CircuitAR.EditorTools
{
    /// <summary>
    /// Level inspector with a clickable grid. Pick a paint mode, click cells.
    /// "Test reference solution" runs the real simulation + checker headless and reports whether the level is solvable.
    /// </summary>
    [CustomEditor(typeof(LevelDefinition))]
    public class LevelDefinitionEditor : Editor
    {
        enum Paint { Blocked, Input, Output, Solution, Prefilled, Erase }

        static readonly string[] k_RotArrows = { "→", "↓", "←", "↑" };
        Paint m_Mode = Paint.Solution;
        int m_Index;
        TileDefinition m_Tile;
        int m_Rotation;
        string m_TestMessage;
        MessageType m_TestType;

        public override void OnInspectorGUI()
        {
            var level = (LevelDefinition)target;

            EditorGUILayout.LabelField("Grid painter", EditorStyles.boldLabel);
            m_Mode = (Paint)GUILayout.Toolbar((int)m_Mode, System.Enum.GetNames(typeof(Paint)));
            switch (m_Mode)
            {
                case Paint.Input:
                    m_Index = EditorGUILayout.IntSlider("Input index", m_Index, 0, Mathf.Max(0, level.inputs.Count - 1));
                    if (level.inputs.Count == 0) EditorGUILayout.HelpBox("Add an input in the list below first.", MessageType.Info);
                    break;
                case Paint.Output:
                    m_Index = EditorGUILayout.IntSlider("Output index", m_Index, 0, Mathf.Max(0, level.outputs.Count - 1));
                    if (level.outputs.Count == 0) EditorGUILayout.HelpBox("Add an output in the list below first.", MessageType.Info);
                    break;
                case Paint.Solution:
                case Paint.Prefilled:
                    m_Tile = (TileDefinition)EditorGUILayout.ObjectField("Tile", m_Tile, typeof(TileDefinition), false);
                    m_Rotation = GUILayout.Toolbar(m_Rotation, new[] { "→ East", "↓ South", "← West", "↑ North" });
                    break;
            }

            DrawGrid(level);

            EditorGUILayout.Space();
            if (GUILayout.Button("Test reference solution")) TestSolution(level);
            if (!string.IsNullOrEmpty(m_TestMessage)) EditorGUILayout.HelpBox(m_TestMessage, m_TestType);

            foreach (var p in level.Validate()) EditorGUILayout.HelpBox(p, MessageType.Warning);
            EditorGUILayout.HelpBox($"Cycle: {level.CycleTicks} ticks. Solved after {level.requiredCycles} correct cycles. " +
                                    "Outputs are checked only when all inputs were stable for 'settle ticks'.", MessageType.None);

            EditorGUILayout.Space();
            DrawDefaultInspector();
        }

        void DrawGrid(LevelDefinition level)
        {
            const float cell = 40f;
            var size = level.size;
            for (int y = size.y - 1; y >= 0; y--)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(y.ToString(), GUILayout.Width(16));
                for (int x = 0; x < size.x; x++)
                {
                    var c = new Vector2Int(x, y);
                    var (text, color) = Describe(level, c);
                    var old = GUI.backgroundColor;
                    GUI.backgroundColor = color;
                    if (GUILayout.Button(text, GUILayout.Width(cell), GUILayout.Height(cell))) Apply(level, c);
                    GUI.backgroundColor = old;
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("", GUILayout.Width(16));
            for (int x = 0; x < size.x; x++) GUILayout.Label(x.ToString(), EditorStyles.centeredGreyMiniLabel, GUILayout.Width(cell));
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.LabelField("North (+Z) is up; the A-B calibration edge is the bottom.", EditorStyles.miniLabel);
        }

        static (string, Color) Describe(LevelDefinition level, Vector2Int c)
        {
            int i = level.InputAt(c);
            if (i >= 0) return ($"IN\n{level.inputs[i].label}", new Color(1f, 0.85f, 0.4f));
            int o = level.OutputAt(c);
            if (o >= 0) return ($"OUT\n{level.outputs[o].label}", new Color(0.5f, 0.9f, 0.6f));
            if (level.IsBlocked(c)) return ("###", new Color(0.35f, 0.35f, 0.35f));
            foreach (var p in level.prefilled)
                if (p.cell == c && p.tile != null) return ($"[{p.tile.ShortLabel}]\n{Arrow(p)}", new Color(0.7f, 0.7f, 0.9f));
            foreach (var p in level.referenceSolution)
                if (p.cell == c && p.tile != null) return ($"{p.tile.ShortLabel}\n{Arrow(p)}", new Color(0.6f, 0.85f, 1f));
            return ("", Color.white);
        }

        static string Arrow(PlacedTileData p) => p.tile.Rotatable ? k_RotArrows[p.rotation & 3] : "";

        void Apply(LevelDefinition level, Vector2Int c)
        {
            Undo.RecordObject(level, "Paint level");
            switch (m_Mode)
            {
                case Paint.Blocked:
                    if (!level.blocked.Remove(c)) level.blocked.Add(c);
                    break;
                case Paint.Input:
                    if (m_Index < level.inputs.Count) level.inputs[m_Index].cell = c;
                    break;
                case Paint.Output:
                    if (m_Index < level.outputs.Count) level.outputs[m_Index].cell = c;
                    break;
                case Paint.Solution:
                    Replace(level.referenceSolution, c);
                    break;
                case Paint.Prefilled:
                    Replace(level.prefilled, c);
                    break;
                case Paint.Erase:
                    level.blocked.Remove(c);
                    level.referenceSolution.RemoveAll(p => p.cell == c);
                    level.prefilled.RemoveAll(p => p.cell == c);
                    break;
            }
            EditorUtility.SetDirty(level);
        }

        void Replace(List<PlacedTileData> list, Vector2Int c)
        {
            bool sameTile = list.Exists(p => p.cell == c && p.tile == m_Tile);
            list.RemoveAll(p => p.cell == c);
            // Clicking the same tile again removes it; otherwise place/replace.
            if (m_Tile != null && !sameTile) list.Add(new PlacedTileData(m_Tile, c.x, c.y, m_Rotation));
        }

        void TestSolution(LevelDefinition level)
        {
            var content = FindContent();
            if (content == null) { m_TestMessage = "No CircuitARContent asset found."; m_TestType = MessageType.Error; return; }
            bool ok = LevelRunner.Solves(content, level, level.referenceSolution, out int tick);
            if (ok)
            {
                m_TestMessage = $"Solved at tick {tick} ({tick / content.ticksPerSecond:0.0} s at {content.ticksPerSecond} ticks/s).";
                m_TestType = MessageType.Info;
                return;
            }
            var runner = new LevelRunner(content, level);
            foreach (var t in level.referenceSolution) runner.Place(t);
            for (int i = 0; i < runner.MaxTestTicks; i++) runner.Step();
            var sb = new System.Text.StringBuilder("Not solved. Last checkpoint:");
            for (int o = 0; o < level.outputs.Count; o++)
                sb.Append($"\n{level.outputs[o].label}: level {runner.Checker.Actual(o)} (needs {level.outputs[o].requiredLevel}) → {runner.Checker.Status(o)}");
            m_TestMessage = sb.ToString();
            m_TestType = MessageType.Warning;
        }

        static CircuitARContent FindContent()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:CircuitARContent"))
            {
                var c = AssetDatabase.LoadAssetAtPath<CircuitARContent>(AssetDatabase.GUIDToAssetPath(guid));
                if (c != null) return c;
            }
            return null;
        }
    }
}
