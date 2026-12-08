using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

// 在同一个片段内烘焙共享相位的骨骼姿势和双脚支撑曲线。
[ScriptedImporter(4, "gaitcycle")]
internal sealed class GaitCycleImporter : ScriptedImporter
{
    // 源片段以 GUID 和子资源编号定位，参考步态留空表示该文件定义公共相位。
    [Serializable]
    private sealed class Definition
    {
        public string sourceGuid, referenceGuid;
        public long sourceClipId;
        public GaitMarkers markers;
        public Vector2[] leftContact, rightContact; // x 为源循环相位，y 为支撑权重。
    }

    // 重新导入源 FBX 或调整参考标记时，用同一映射重新生成姿势和 IK。
    public override void OnImportAsset(AssetImportContext context)
    {
        var definition = ReadDefinition(context.assetPath);
        string referencePath = ReferencePath(context.assetPath, definition);
        if (referencePath != context.assetPath)
            context.DependsOnSourceAsset(referencePath);
        var reference = ReferenceMarkers(referencePath);

        var source = FootSupportClip.LoadSource(context, definition.sourceGuid, definition.sourceClipId);
        var map = new GaitPhaseMap(reference, definition.markers);
        var sampleTimes = GaitPoseBaker.SampleTimes(source, reference);
        var phases = sampleTimes.Select(t => map.SourcePhase(t / source.length)).ToArray();
        phases[phases.Length - 1] = phases[0];

        var clip = GaitPoseBaker.Bake(source, AssetDatabase.GetAssetPath(source), sampleTimes, phases);
        FootSupportClip.Publish(context, clip, BakeContacts(definition.leftContact, phases, sampleTimes),
            BakeContacts(definition.rightContact, phases, sampleTimes));
    }

    // 找回源资源的当前路径，避免资源移动后退回到错误片段。
    private static string ReferencePath(string path, Definition definition)
    {
        if (string.IsNullOrEmpty(definition.referenceGuid))
            return path;
        string reference = AssetDatabase.GUIDToAssetPath(definition.referenceGuid);
        return !string.IsNullOrEmpty(reference) ? reference : throw new FileNotFoundException("找不到公共参考步态。");
    }

    // 为控制器绑定检查定位该片段使用的公共步态源。
    internal static string ReferencePath(string path) => ReferencePath(path, ReadDefinition(path));

    // 读取公共步态源的标记，使播放起点与导入时的重定时共用同一来源。
    internal static GaitMarkers ReferenceMarkers(string path)
    {
        var reference = ReadDefinition(path);
        if (!string.IsNullOrEmpty(reference.referenceGuid))
            throw new InvalidDataException("公共步态必须直接指向定义公共相位的制作文件。");
        return reference.markers;
    }

    // 读取制作文件中的源标记与源接触关键帧。
    private static Definition ReadDefinition(string path) =>
        JsonUtility.FromJson<Definition>(File.ReadAllText(path)) ?? throw new InvalidDataException(path);

    // 按原脚步曲线的零切线关键帧还原支撑权重，再采样到与姿势一致的公共时间轴。
    private static AnimationCurve BakeContacts(Vector2[] points, float[] phases, float[] times)
    {
        if (points == null || points.Length < 2 || points[0].x != 0f || points[points.Length - 1].x != 1f)
            throw new InvalidDataException("足部曲线必须覆盖完整周期。");
        var keys = new Keyframe[points.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            Vector2 point = points[i];
            if (!(point.y >= 0f && point.y <= 1f) || (i > 0 && !(point.x > points[i - 1].x)))
                throw new InvalidDataException("足部曲线的关键帧顺序或支撑权重无效。");
            keys[i] = new Keyframe(point.x, point.y);
        }
        var original = new AnimationCurve(keys);
        return GaitPoseBaker.SampledCurve(times, phases.Select(original.Evaluate).ToArray());
    }
}
