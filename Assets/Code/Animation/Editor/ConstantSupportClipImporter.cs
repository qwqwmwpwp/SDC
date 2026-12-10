using System;
using System.IO;
using UnityEditor.AssetImporters;
using UnityEngine;

// 保留源姿势和时长，为待机或非循环停步烘焙双脚支撑通道。
[ScriptedImporter(2, "supportclip")]
internal sealed class ConstantSupportClipImporter : ScriptedImporter
{
    // 待机使用固定支撑，停步使用左右脚归一化时间曲线和逐帧剩余距离。
    [Serializable]
    private sealed class Definition
    {
        public string sourceGuid;
        public long sourceClipId;
        public float support;
        public Vector2[] leftContact, rightContact;
        public float[] remainingMeters;
        public RunTurnTiming turnTiming;
    }

    // 克隆裁切后的原地片段，按资源声明写入支撑值。
    public override void OnImportAsset(AssetImportContext context)
    {
        var definition = JsonUtility.FromJson<Definition>(File.ReadAllText(context.assetPath));
        if (definition == null || !(definition.support >= 0f && definition.support <= 1f))
            throw new InvalidDataException("缺少有效的固定支撑值。");
        var source = FootSupportClip.LoadSource(context, definition.sourceGuid, definition.sourceClipId);
        var clip = Instantiate(source);
        clip.hideFlags = HideFlags.None;
        var left = SupportCurve(definition.leftContact, definition.support, clip.length);
        var right = SupportCurve(definition.rightContact, definition.support, clip.length);
        if ((definition.leftContact == null) != (definition.rightContact == null))
            throw new InvalidDataException("动态支撑片段必须同时提供左右脚曲线。");
        FootSupportClip.Publish(context, clip, left, right);
    }

    // 将支撑关键帧映射到片段秒数，首尾完整且权重保持在有效范围内。
    private static AnimationCurve SupportCurve(Vector2[] keys, float support, float duration)
    {
        if (keys == null || keys.Length == 0)
            return AnimationCurve.Constant(0f, duration, support);
        if (keys.Length < 2 || keys[0].x != 0f || keys[keys.Length - 1].x != 1f)
            throw new InvalidDataException("支撑关键帧必须覆盖片段首尾。");
        var curve = new AnimationCurve();
        for (int i = 0; i < keys.Length; i++)
        {
            var key = keys[i];
            if (!(key.y >= 0f && key.y <= 1f) || (i > 0 && !(key.x > keys[i - 1].x)))
                throw new InvalidDataException("支撑关键帧顺序或权重无效。");
            curve.AddKey(new Keyframe(key.x * duration, key.y, 0f, 0f));
        }
        return curve;
    }

    // 读取源掉头片段按根骨转角标定的姿势时刻与出口承重脚。
    internal static RunTurnTiming ReadTurnTiming(string path) =>
        JsonUtility.FromJson<Definition>(File.ReadAllText(path)).turnTiming;

    // 从实际控制器绑定的停步主片段提取距离标定，随裁切时长一起派生。
    internal static RunStopTiming ReadStopTiming(string path, AnimationClip clip)
    {
        var data = JsonUtility.FromJson<Definition>(File.ReadAllText(path));
        if (data?.leftContact == null || data.leftContact.Length < 2 ||
            data.rightContact == null || data.rightContact.Length < 2)
            return null;
        return new RunStopTiming { duration = clip.length, frameRate = clip.frameRate, remainingMeters = data.remainingMeters };
    }
}
