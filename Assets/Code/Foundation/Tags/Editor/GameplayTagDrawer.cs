using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SDC.Foundation.Tags.Editor
{
    // 为所有玩法标签字段提供目录选择、清空和多对象编辑。
    [CustomPropertyDrawer(typeof(GameplayTag))]
    internal sealed class GameplayTagDrawer : PropertyDrawer
    {
        // 显示序列化路径，目录改动时保留已有字段值供用户处理。
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            using (new EditorGUI.PropertyScope(position, label, property))
            {
                Rect field = EditorGUI.PrefixLabel(position, label);
                SerializedProperty path = property.FindPropertyRelative("path");
                string display = path.hasMultipleDifferentValues ? "—" : path.stringValue;
                if (string.IsNullOrEmpty(display)) display = "（未配置）";
                if (EditorGUI.DropdownButton(field, new GUIContent(display), FocusType.Keyboard))
                    ShowMenu(field, path);
            }
        }

        // 打开选择器时读取有效且唯一的路径，目录可直接从菜单进入编辑。
        private static void ShowMenu(Rect field, SerializedProperty path)
        {
            var menu = new GenericMenu();
            UnityEngine.Object[] targets = path.serializedObject.targetObjects;
            string propertyPath = path.propertyPath;
            string selected = path.hasMultipleDifferentValues ? null : path.stringValue;
            menu.AddItem(new GUIContent("（未配置）"), selected == string.Empty, () => Assign(targets, propertyPath, string.Empty));
            GameplayTagCatalog catalog = GameplayTagCatalogEditor.LoadCatalog();
            if (catalog)
            {
                var valid = new SortedSet<string>(StringComparer.Ordinal);
                foreach (string value in catalog.Paths)
                    if (GameplayTag.TryParse(value, out GameplayTag tag)) valid.Add(tag.Path);
                foreach (string value in valid)
                    menu.AddItem(new GUIContent(value), selected == value, () => Assign(targets, propertyPath, value));
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("编辑标签目录…"), false, () => Selection.activeObject = catalog);
            }
            else menu.AddDisabledItem(new GUIContent("未找到项目标签目录"));
            menu.DropDown(field);
        }

        // 回调执行时重新定位字段，通过序列化系统记录撤销和预制体覆盖。
        private static void Assign(UnityEngine.Object[] targets, string propertyPath, string value)
        {
            using var serialized = new SerializedObject(targets);
            SerializedProperty path = serialized.FindProperty(propertyPath);
            if (path == null) return;
            path.stringValue = value;
            serialized.ApplyModifiedProperties();
        }
    }
}
