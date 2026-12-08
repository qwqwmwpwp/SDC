using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// 为 GaspFix 片段的 Inspector 预览提供本目录角色骨架。
[InitializeOnLoad]
internal static class GaspAnimationPreview
{
    private const string AnimationFolder = "Assets/Art/GaspFix/";
    private const string MannequinGuid = "b77e3d17f175f794bba3dc0a36f28036";
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type ClipEditor = typeof(Editor).Assembly.GetType("UnityEditor.AnimationClipEditor");
    private static readonly FieldInfo Preview = ClipEditor?.GetField("m_AvatarPreview", PrivateInstance);
    private static readonly FieldInfo SourceAnimator = Preview?.FieldType.GetField("m_SourceScenePreviewAnimator", PrivateInstance);
    private static readonly FieldInfo IsValid = Preview?.FieldType.GetField("m_IsValid", PrivateInstance);
    private static readonly MethodInfo ResetModel = Preview?.FieldType.GetMethod("ResetPreviewInstance", Type.EmptyTypes);
    private static readonly MethodInfo RebindClip = ClipEditor?.GetMethod("SetPreviewAvatar", PrivateInstance);
    private static Animator mannequin;

    // Unity 2022.3 的 FBX 导入页和独立片段 Inspector 共用内置片段编辑器。
    static GaspAnimationPreview()
    {
        if (SourceAnimator != null && IsValid != null && ResetModel != null && RebindClip != null)
            Editor.finishedDefaultHeaderGUI += ApplyDefaultModel;
        else
            Debug.LogWarning("当前 Unity 版本缺少 GaspFix 动画预览所需的编辑器接口。");
    }

    // 只给当前预览实例补充默认 Animator，手动选择的模型仍由 Unity 优先使用。
    private static void ApplyDefaultModel(Editor editor)
    {
        if (Event.current.type != EventType.Layout || editor.GetType() != ClipEditor ||
            !(editor.target is AnimationClip clip) || clip.legacy || clip.humanMotion ||
            !AssetDatabase.GetAssetPath(clip).StartsWith(AnimationFolder, StringComparison.Ordinal) ||
            !editor.HasPreviewGUI())
            return;

        var preview = Preview.GetValue(editor);
        if (SourceAnimator.GetValue(preview) is Animator existing && existing)
            return;

        if (!mannequin)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(MannequinGuid));
            mannequin = model ? model.GetComponent<Animator>() : null;
        }
        if (!mannequin)
            return;

        SourceAnimator.SetValue(preview, mannequin);
        if ((bool)IsValid.GetValue(preview))
            return;

        // 空白预览已由 Unity 初始化，换入模型后让原预览控制器重新绑定动作。
        ResetModel.Invoke(preview, null);
        RebindClip.Invoke(editor, null);
        editor.Repaint();
    }
}
