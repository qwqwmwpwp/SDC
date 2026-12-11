using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

// 按作者标记的关键帧，把抵肩源姿势与肩、肘和躯干轨迹烘成独立上身片段。
[ScriptedImporter(1, "riflepose")]
internal sealed class RifleRaiseImporter : ScriptedImporter
{
    // 记录抵肩待机的来源和在该姿势上施加的局部关节偏移。
    [Serializable]
    private sealed class Definition
    {
        public string sourceGuid;
        public long sourceClipId;
        public PoseKey[] keys;
    }

    // 角度以角色解剖轴为基准，末帧全零以衔接抵肩待机。
    [Serializable]
    private struct PoseKey
    {
        public int frame;
        public float spine, shoulder, arm, elbow;
    }

    // 校验抵肩帧、终点和输入顺序，并以稳定的局部标识发布动画。
    public override void OnImportAsset(AssetImportContext context)
    {
        var data = JsonUtility.FromJson<Definition>(File.ReadAllText(context.assetPath));
        var keys = data?.keys;
        if (keys == null || keys.Length < 3 || keys[0].frame != 0 ||
            keys.Skip(1).Where((key, i) => key.frame <= keys[i].frame).Any() ||
            !keys.Any(key => key.frame == RifleRaiseMotion.ContactFrame))
            throw new InvalidDataException("抬枪关键帧必须从零递增并包含抵肩帧。");
        var end = keys[keys.Length - 1];
        if (end.frame != RifleRaiseMotion.LastFrame || end.spine != 0f || end.shoulder != 0f ||
            end.arm != 0f || end.elbow != 0f)
            throw new InvalidDataException("抬枪末帧必须回到源抵肩姿势。");
        var source = FootSupportClip.LoadSource(context, data.sourceGuid, data.sourceClipId);
        var model = Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GetAssetPath(source)));
        model.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            source.SampleAnimation(model, 0f);
            var clip = Bake(model.transform, source, keys);
            clip.name = Path.GetFileNameWithoutExtension(context.assetPath);
            context.AddObjectToAsset("motion", clip);
            context.SetMainObject(clip);
        }
        finally { DestroyImmediate(model); }
    }

    // 以源片段首帧固定上身姿势，并只在有动作的骨骼上写入关键旋转。
    private static AnimationClip Bake(Transform root, AnimationClip source, PoseKey[] keys)
    {
        var bones = root.GetComponentsInChildren<Transform>(true).GroupBy(b => b.name)
            .ToDictionary(group => group.Key, group => group.First());
        string spine = AnimationUtility.CalculateTransformPath(bones["spine_01"], root);
        var tracks = new Dictionary<EditorCurveBinding, AnimationCurve>();
        foreach (var binding in AnimationUtility.GetCurveBindings(source))
        {
            if (binding.type != typeof(Transform) || (binding.path != spine &&
                !binding.path.StartsWith(spine + "/", StringComparison.Ordinal))) continue;
            float value = AnimationUtility.GetEditorCurve(source, binding).Evaluate(0f);
            tracks[binding] = AnimationCurve.Constant(0f, RifleRaiseMotion.Duration, value);
        }
        Vector3 right = (bones["clavicle_r"].position - bones["clavicle_l"].position).normalized;
        Vector3 up = (bones["head"].position - bones["pelvis"].position).normalized;
        Vector3 forward = Vector3.Cross(right, up).normalized;
        var times = keys.Select(k => k.frame / RifleRaiseMotion.FrameRate).ToArray();
        AddRotation(tracks, root, bones["spine_03"], right, times, keys.Select(k => k.spine));
        foreach (string side in new[] { "l", "r" })
        {
            float sign = side == "l" ? -1f : 1f;
            AddRotation(tracks, root, bones["clavicle_" + side], forward, times, keys.Select(k => sign * k.shoulder));
            AddRotation(tracks, root, bones["upperarm_" + side], right, times, keys.Select(k => k.arm));
            AddRotation(tracks, root, bones["lowerarm_" + side], right, times, keys.Select(k => k.elbow));
        }
        var clip = new AnimationClip { frameRate = RifleRaiseMotion.FrameRate, wrapMode = WrapMode.ClampForever };
        var bindings = tracks.Keys.ToArray();
        AnimationUtility.SetEditorCurves(clip, bindings, bindings.Select(b => tracks[b]).ToArray());
        clip.EnsureQuaternionContinuity();
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.startTime = 0f;
        settings.stopTime = RifleRaiseMotion.Duration;
        settings.loopTime = false;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        return clip;
    }

    // 将解剖方向转到该骨骼局部空间，每个分量的关键帧采用零切线缓入缓出。
    private static void AddRotation(Dictionary<EditorCurveBinding, AnimationCurve> tracks, Transform root,
        Transform bone, Vector3 worldAxis, float[] times, IEnumerable<float> angles)
    {
        string path = AnimationUtility.CalculateTransformPath(bone, root);
        foreach (var old in tracks.Keys.Where(b => b.path == path &&
            b.propertyName.IndexOf("Euler", StringComparison.OrdinalIgnoreCase) >= 0).ToArray())
            tracks.Remove(old);
        Vector3 axis = bone.InverseTransformDirection(worldAxis);
        var samples = angles.Select(angle => bone.localRotation * Quaternion.AngleAxis(angle, axis)).ToArray();
        for (int i = 0; i < 4; i++)
        {
            var binding = EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalRotation." + "xyzw"[i]);
            tracks[binding] = new AnimationCurve(samples.Select((q, k) => new Keyframe(times[k], q[i])).ToArray());
        }
    }
}
