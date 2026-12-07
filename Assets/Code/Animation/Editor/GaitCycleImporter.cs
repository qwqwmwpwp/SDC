using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

// 将一个步态制作文件导入为共享步态相位的 AnimationClip 和配套的足部曲线。
[ScriptedImporter(3, "gaitcycle")]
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
        GaitMarkers reference = definition.markers;
        if (!string.IsNullOrEmpty(definition.referenceGuid))
        {
            string referencePath = ResolvePath(definition.referenceGuid);
            context.DependsOnSourceAsset(referencePath);
            var referenceDefinition = ReadDefinition(referencePath);
            if (!string.IsNullOrEmpty(referenceDefinition.referenceGuid))
                throw new InvalidDataException("公共步态必须直接指向定义公共相位的制作文件。");
            reference = referenceDefinition.markers;
        }

        string sourcePath = ResolvePath(definition.sourceGuid);
        context.DependsOnArtifact(sourcePath);
        var source = AssetDatabase.LoadAllAssetsAtPath(sourcePath).OfType<AnimationClip>().Single(clip =>
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(clip, out string _, out long id) && id == definition.sourceClipId);
        var map = new GaitPhaseMap(reference, definition.markers);
        var sampleTimes = GaitPoseBaker.SampleTimes(source, reference);
        var phases = sampleTimes.Select(t => map.SourcePhase(t / source.length)).ToArray();
        phases[phases.Length - 1] = phases[0];

        var clip = GaitPoseBaker.Bake(source, sourcePath, sampleTimes, phases);
        clip.name = Path.GetFileNameWithoutExtension(context.assetPath);
        var contacts = ScriptableObject.CreateInstance<GaitFootContacts>();
        contacts.name = clip.name + " Foot Contacts";
        contacts.duration = clip.length;
        contacts.commonMarkers = new Vector4(reference.leftContact, reference.rightPassing, reference.rightContact, reference.leftPassing);
        contacts.left = BakeContacts(definition.leftContact, phases, sampleTimes, source.length);
        contacts.right = BakeContacts(definition.rightContact, phases, sampleTimes, source.length);
        context.AddObjectToAsset("motion", clip);
        context.AddObjectToAsset("contacts", contacts);
        context.SetMainObject(clip);
    }

    // 找回源资源的当前路径，避免资源移动后退回到错误片段。
    private static string ResolvePath(string guid)
    {
        string path = AssetDatabase.GUIDToAssetPath(guid);
        if (string.IsNullOrEmpty(path))
            throw new FileNotFoundException("找不到步态制作资源 " + guid);
        return path;
    }

    // 读取制作文件中的源标记与源接触关键帧。
    private static Definition ReadDefinition(string path) =>
        JsonUtility.FromJson<Definition>(File.ReadAllText(path)) ?? throw new InvalidDataException(path);

    // 按原脚步曲线的零切线关键帧还原支撑权重，再采样到与姿势一致的公共时间轴。
    private static AnimationCurve BakeContacts(Vector2[] points, float[] phases, float[] times, float length)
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
        return GaitPoseBaker.SampledCurve(times.Select(t => t / length).ToArray(),
            phases.Select(original.Evaluate).ToArray());
    }
}
