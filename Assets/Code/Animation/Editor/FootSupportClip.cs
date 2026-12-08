using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

// 统一基础层片段的左右脚绑定，并按导入依赖定位用于生成的源片段。
internal static class FootSupportClip
{
    internal static readonly EditorCurveBinding Left = EditorCurveBinding.FloatCurve(
        "", typeof(FootSupportChannels), nameof(FootSupportChannels.leftSupport));
    internal static readonly EditorCurveBinding Right = EditorCurveBinding.FloatCurve(
        "", typeof(FootSupportChannels), nameof(FootSupportChannels.rightSupport));

    // 使用 GUID 和局部标识区分同一 FBX 中的不同动作，并跟踪导入结果。
    internal static AnimationClip LoadSource(AssetImportContext context, string guid, long clipId)
    {
        var path = AssetDatabase.GUIDToAssetPath(guid);
        if (string.IsNullOrEmpty(path))
            throw new FileNotFoundException("找不到源动画 " + guid);
        context.DependsOnArtifact(path);
        return AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Single(clip =>
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(clip, out string _, out long id) && id == clipId);
    }

    // 将秒制曲线绑定到模型 Animator 根节点，保持主片段的局部标识稳定。
    internal static void Publish(AssetImportContext context, AnimationClip clip, AnimationCurve left, AnimationCurve right)
    {
        clip.name = Path.GetFileNameWithoutExtension(context.assetPath);
        AnimationUtility.SetEditorCurves(clip, new[] { Left, Right }, new[] { left, right });
        context.AddObjectToAsset("motion", clip);
        context.SetMainObject(clip);
    }
}
