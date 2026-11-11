using System;
using System.Linq;
using CircuitAR.Grid;
using UnityEditor;
using UnityEngine;

namespace CircuitAR.EditorTools
{
    /// <summary>Type dropdown for [SerializeReference] ExpectationRule fields. New rule classes appear automatically.</summary>
    [CustomPropertyDrawer(typeof(ExpectationRule), true)]
    public class ExpectationRuleDrawer : PropertyDrawer
    {
        static Type[] s_Types;
        static string[] s_Names;

        static void Init()
        {
            if (s_Types != null) return;
            s_Types = TypeCache.GetTypesDerivedFrom<ExpectationRule>().Where(t => !t.IsAbstract && !t.IsGenericType).OrderBy(t => t.Name).ToArray();
            s_Names = s_Types.Select(t => ObjectNames.NicifyVariableName(t.Name.Replace("Rule", ""))).ToArray();
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            float h = EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
            var it = property.Copy();
            var end = it.GetEndProperty();
            bool enter = true;
            while (it.NextVisible(enter) && !SerializedProperty.EqualContents(it, end))
            {
                enter = false;
                h += EditorGUI.GetPropertyHeight(it, true) + EditorGUIUtility.standardVerticalSpacing;
            }
            return h;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            Init();
            var current = property.managedReferenceValue?.GetType();
            int index = Array.IndexOf(s_Types, current);
            var row = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            int chosen = EditorGUI.Popup(row, label.text, index, s_Names);
            if (chosen != index && chosen >= 0)
            {
                property.managedReferenceValue = Activator.CreateInstance(s_Types[chosen]);
                property.serializedObject.ApplyModifiedProperties();
                return;
            }

            EditorGUI.indentLevel++;
            float y = row.yMax + EditorGUIUtility.standardVerticalSpacing;
            var it = property.Copy();
            var end = it.GetEndProperty();
            bool enter = true;
            while (it.NextVisible(enter) && !SerializedProperty.EqualContents(it, end))
            {
                enter = false;
                float h = EditorGUI.GetPropertyHeight(it, true);
                EditorGUI.PropertyField(new Rect(position.x, y, position.width, h), it, true);
                y += h + EditorGUIUtility.standardVerticalSpacing;
            }
            EditorGUI.indentLevel--;
        }
    }
}
