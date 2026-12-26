using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// 每个控制器只收集一次脚步轨迹，完整标定通过后再统一写入共享资源。
internal sealed class FootTrackBaker
{
    private const int Intervals = 32;
    // 保留原动作编号和中间的空槽，末个掉头之后的动作不参与脚步采样。
    private const int SlotCount = (int)CharacterMotion.RunTurnRightRightFoot + 1;
    private readonly Vector4[][] tracks = new Vector4[SlotCount][];
    private readonly string[] revisions = new string[SlotCount];
    private readonly CharacterAnimationSet settings;

    internal FootTrackBaker(CharacterAnimationSet settings) => this.settings = settings;

    // 步态和支撑片段已声明对源骨架、参考步态的依赖。仅重采样来源或版本变化的槽位。
    internal void Add(CharacterMotion motion, AnimationClip clip, AnimationCurve left, AnimationCurve right)
    {
        string path = AssetDatabase.GetAssetPath(clip);
        string revision = $"2-{Intervals}-{AssetDatabase.GetAssetDependencyHash(path)}";
        var cached = settings.CachedFootTrack(motion, revision);
        tracks[(int)motion] = cached?.Length == Intervals + 1 ? cached : Sample(clip, left, right);
        revisions[(int)motion] = revision;
    }

    // 新采样会产生新数组，可选动作失效则清空原槽位。
    internal bool Apply()
    {
        for (int i = 0; i < tracks.Length; i++)
        {
            if (settings.FootTrack((CharacterMotion)i) == tracks[i]) continue;
            settings.ReplaceFootTracks(tracks, revisions);
            return true;
        }
        return false;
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
