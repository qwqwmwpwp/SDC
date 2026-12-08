using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SDC.Foundation.Tags.Editor
{
    // 编辑统一标签目录，并在有问题的路径仍可修改时指出具体行。
    [CustomEditor(typeof(GameplayTagCatalog))]
    internal sealed class GameplayTagCatalogEditor : UnityEditor.Editor
    {
        // 以目录资源的 GUID 定位，允许在项目内移动或重命名目录。
        internal static GameplayTagCatalog LoadCatalog() =>
            AssetDatabase.LoadAssetAtPath<GameplayTagCatalog>(
                AssetDatabase.GUIDToAssetPath("b8f662bc5198473c9e136d928ec1657b"));

        // 支持 Unity 标准数组编辑和撤销，按运行时的解析规则给出反馈。
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("paths"), new GUIContent("标签路径"), true);
            serializedObject.ApplyModifiedProperties();

            var seen = new HashSet<GameplayTag>();
            var paths = ((GameplayTagCatalog)target).Paths;
            for (int i = 0; i < paths.Count; i++)
            {
                if (!GameplayTag.TryParse(paths[i], out GameplayTag tag))
                    EditorGUILayout.HelpBox($"第 {i + 1} 项路径无效。请以点分隔非空段，每段使用英文字母、数字或下划线。", MessageType.Error);
                else if (!seen.Add(tag))
                    EditorGUILayout.HelpBox($"第 {i + 1} 项重复：{tag.Path}", MessageType.Error);
            }
        }
    }
}
