using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

// 按导入依赖定位和采样源片段，按需为基础层和移动各层绑定左右脚支撑。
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

    // 每次烘焙独占源骨架，避免关节修改污染其他片段。采样或烘焙失败时同样释放临时模型。
    internal static void WithFirstFrame(AnimationClip source, System.Action<Transform> bake)
    {
        var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GetAssetPath(source)));
        try
        {
            model.hideFlags = HideFlags.HideAndDontSave;
            source.SampleAnimation(model, 0f);
            bake(model.transform);
        }
        finally { Object.DestroyImmediate(model); }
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
