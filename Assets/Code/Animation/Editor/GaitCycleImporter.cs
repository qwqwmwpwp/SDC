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

// 保存一个片段的四个源时间，分别对应左接地、右经过、右接地、左经过。
[Serializable]
internal struct GaitMarkers
{
    public float leftContact, rightPassing, rightContact, leftPassing;

    // 展开跨尾段并验证四个不同事件恰好构成一个周期。
    internal float[] Unwrap()
    {
        float[] marks = { leftContact, rightPassing, rightContact, leftPassing, leftContact + 1f };
        for (int i = 0; i < 4; i++)
        {
            float t = marks[i];
            if (!(t >= 0f && t < 1f))
                throw new ArgumentException("步态标记必须位于 [0, 1)。");
            if (i > 0 && t < marks[i - 1])
                marks[i] += 1f;
        }
        for (int i = 0; i < 4; i++)
            if (!(marks[i + 1] - marks[i] > 0.0001f))
                throw new ArgumentException("步态标记须依次为左接地、右经过、右接地、左经过。");
        return marks;
    }
}

// 将公共相位映射到源片段，在四个事件处精确对齐并连续改变播放速率。
internal sealed class GaitPhaseMap
{
    private readonly float[] common, source;
    private readonly float[] rate = new float[4];

    // 相邻段速率的调和平均提供单调且首尾相接的标记切线。
    internal GaitPhaseMap(GaitMarkers reference, GaitMarkers original)
    {
        common = reference.Unwrap();
        source = original.Unwrap();
        var slopes = new float[4];
        for (int i = 0; i < 4; i++)
            slopes[i] = (source[i + 1] - source[i]) / (common[i + 1] - common[i]);
        for (int i = 0; i < 4; i++)
        {
            float previous = slopes[(i + 3) % 4];
            rate[i] = 2f * previous * slopes[i] / (previous + slopes[i]);
        }
    }

    // 在当前步态段做三次 Hermite 插值，结果换回源动画的一圈时间。
    internal float SourcePhase(float phase)
    {
        float time = Mathf.Repeat(phase - common[0], 1f) + common[0];
        int i = 0;
        while (i < 3 && time >= common[i + 1])
            i++;
        float width = common[i + 1] - common[i];
        float u = (time - common[i]) / width;
        float v = 1f - u;
        float mapped = Mathf.Lerp(source[i], source[i + 1], u * u * (3f - 2f * u))
            + width * u * v * (v * rate[i] - u * rate[(i + 1) % 4]);
        return Mathf.Repeat(mapped, 1f);
    }
}
