using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

// 每个控制器只收集一次脚步轨迹，完整标定通过后再统一写入共享资源。
internal sealed class FootTrackBaker
{
    private const int Intervals = 32;
    private readonly Vector4[][] tracks = new Vector4[CharacterMotionLayers.MotionCount][];
    private readonly CharacterAnimationSet cached;
    private readonly string revision;

    internal FootTrackBaker(AnimatorController controller, CharacterAnimationSet settings)
    {
        revision = $"1-{Intervals}-{AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(controller))}";
        if (settings.HasFootTracks(revision)) cached = settings;
    }

    // 只补烘同版本缺失的槽位，直接复用绑定校验读取的支撑曲线。
    internal void Add(CharacterMotion motion, AnimationClip clip, AnimationCurve left, AnimationCurve right)
    {
        var points = cached ? cached.FootTrack(motion) : null;
        tracks[(int)motion] = points?.Length == Intervals + 1 ? points : Sample(clip, left, right);
    }

    internal void Apply(CharacterAnimationSet settings)
    {
        if (settings.HasFootTracks(revision) && Matches(settings)) return;
        settings.ReplaceFootTracks(revision, tracks);
        EditorUtility.SetDirty(settings);
        if (EditorUtility.IsPersistent(settings)) AssetDatabase.SaveAssetIfDirty(settings);
    }

    // 同版本也要识别可选动作失效或恢复，避免误用上一次的轨迹。
    private bool Matches(CharacterAnimationSet settings)
    {
        for (int i = 0; i < tracks.Length; i++)
            if (settings.FootTrack((CharacterMotion)i)?.Length != tracks[i]?.Length) return false;
        return true;
    }

    [Serializable]
    private sealed class Source
    {
        public string sourceGuid = "";
    }

    // 用源 FBX 的 Generic 骨架采样导入后的姿势，保留 FBX 外层的坐标和尺度校正。
    private static Vector4[] Sample(AnimationClip clip, AnimationCurve leftSupport, AnimationCurve rightSupport)
    {
        string path = AssetDatabase.GetAssetPath(clip);
        var source = JsonUtility.FromJson<Source>(File.ReadAllText(path));
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(source.sourceGuid));
        if (!prefab) throw new InvalidDataException($"无法找到 {path} 对应的脚步采样骨架。");
        var model = Object.Instantiate(prefab);
        model.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            if (!model.GetComponent<FootSupportChannels>()) model.AddComponent<FootSupportChannels>();
            var bones = model.GetComponentsInChildren<Transform>(true);
            var left = bones.FirstOrDefault(t => t.name == "foot_l");
            var right = bones.FirstOrDefault(t => t.name == "foot_r");
            if (!left || !right) throw new InvalidDataException($"{path} 的源骨架缺少左右脚。");
            var points = new Vector4[Intervals + 1];
            for (int i = 0; i <= Intervals; i++)
            {
                float time = clip.length * i / Intervals;
                clip.SampleAnimation(model, time);
                Vector3 delta = left.position - right.position;
                var sample = new Vector4(Mathf.Clamp01(leftSupport.Evaluate(time)),
                    Mathf.Clamp01(rightSupport.Evaluate(time)), delta.z, delta.x);
                if (!float.IsFinite(sample.sqrMagnitude))
                    throw new InvalidDataException($"{path} 第 {i} 个脚步采样无效。");
                points[i] = sample;
            }
            return points;
        }
        finally
        {
            Object.DestroyImmediate(model);
        }
    }
}
