using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEditor.Animations;
using UnityEngine;

// 用持枪待机首帧作为统一参考姿势。只向加法层写入双侧锁骨和颈头的局部旋转。
[ScriptedImporter(1, "hitmotion")]
internal sealed class HitMotionImporter : ScriptedImporter
{
    private const string Shoulders = CharacterPrefabBindings.Shoulders;
    private const string Neck = Shoulders + "/neck_01";
    internal static readonly string[] Paths =
    {
        Shoulders + "/clavicle_l", Shoulders + "/clavicle_r", Neck, Neck + "/neck_02", Neck + "/neck_02/head"
    };

    [Serializable]
    private sealed class Definition
    {
        public string sourceGuid;
        public long sourceClipId;
        public int frames;
        public PoseKey[] keys;
    }

    // 锁骨 x 为后缩、y 为上提。颈部和头部分别给出角色局部轴上的俯仰、转头和侧倾，单位为度。
    [Serializable]
    private struct PoseKey
    {
        public Vector2 left, right;
        public Vector3 neck, head;

        internal Vector3 Angles(int bone) => bone switch
        {
            0 => new Vector3(0f, -left.x, -left.y),
            1 => new Vector3(0f, right.x, right.y),
            2 => neck * .6f,
            3 => neck * .4f,
            _ => head
        };
    }

    public override void OnImportAsset(AssetImportContext context)
    {
        var data = JsonUtility.FromJson<Definition>(File.ReadAllText(context.assetPath));
        if (data?.keys == null || data.keys.Length != HitReactionLayer.KeyCount - 2 || data.frames < 6)
            throw new InvalidDataException("受击动作需要冲击、峰值、回收、回弹四组姿势，首尾自动回到参考姿势。");
        var source = FootSupportClip.LoadSource(context, data.sourceGuid, data.sourceClipId);
        var model = Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GetAssetPath(source)));
        model.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            source.SampleAnimation(model, 0f);
            var clip = Bake(model.transform, data);
            clip.name = Path.GetFileNameWithoutExtension(context.assetPath);
            AnimationUtility.SetAdditiveReferencePose(clip, source, 0f);
            context.AddObjectToAsset("motion", clip);
            context.SetMainObject(clip);
        }
        finally { DestroyImmediate(model); }
    }

    // 局部受击不写入脚步或击倒标定。缺片仅丢失相应反馈，越权曲线则在编辑期阻止交付。
    internal static string CheckLayer(AnimatorController controller, AnimatorControllerLayer layer)
    {
        if (layer == null) return null;
        var machine = layer.stateMachine;
        if (layer.name != HitReactionLayer.Name || layer.syncedLayerIndex != -1 ||
            layer.blendingMode != AnimatorLayerBlendingMode.Additive || layer.defaultWeight != 0f ||
            !machine || machine.stateMachines.Length != 0 || machine.entryTransitions.Length != 0 ||
            machine.anyStateTransitions.Length != 0)
            return $"末层应为独立的 {HitReactionLayer.Name} 加法层，默认权重为零，不使用自动切换。";

        var mask = layer.avatarMask;
        if (!mask || !new HashSet<string>(Paths).SetEquals(
            Enumerable.Range(0, mask.transformCount).Where(mask.GetTransformActive).Select(mask.GetTransformPath)))
            return "局部受击遮罩仅应启用左右锁骨、两节颈椎和头部。";

        var names = Enum.GetNames(typeof(HitMotion));
        var states = new Dictionary<string, AnimatorState>();
        foreach (var child in machine.states)
        {
            var state = child.state;
            if (!state || !names.Contains(state.name) || !states.TryAdd(state.name, state))
                return "局部受击层有无效、重名或未登记的状态。";
            if (state.transitions.Length != 0 || state.speed != 1f || state.speedParameterActive ||
                state.timeParameterActive || state.mirror || state.mirrorParameterActive ||
                state.cycleOffset != 0f || state.cycleOffsetParameterActive)
                return $"局部受击状态 {state.name} 应直接播放单个常速片段，不使用过渡、镜像或相位偏移。";
        }
        if (states.TryGetValue(nameof(HitMotion.HitFront), out var first) && first != machine.defaultState)
            return $"局部受击层的默认状态应为 {first.name}。";

        foreach (string name in names)
        {
            if (!states.TryGetValue(name, out var state) || !state.motion)
            {
                Debug.LogWarning($"缺少 {HitReactionLayer.Name}.{name}，将跳过该受击反馈。", controller);
                continue;
            }
            if (!(state.motion is AnimationClip clip) || clip.name != name || clip.isLooping || clip.length <= 0f ||
                !(AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(clip)) is HitMotionImporter))
                return $"局部受击状态 {name} 需要同名的非循环 .hitmotion 片段。";
            var curves = AnimationUtility.GetCurveBindings(clip);
            if (curves.Length == 0 || curves.Any(binding => binding.type != typeof(Transform) ||
                !Paths.Contains(binding.path) ||
                !binding.propertyName.StartsWith("m_LocalRotation.", StringComparison.Ordinal)) ||
                AnimationUtility.GetObjectReferenceCurveBindings(clip).Length != 0)
                return $"{name} 只允许肩颈和头部的局部旋转曲线。";
        }
        return null;
    }

    // 从实际骨架确定解剖轴，抵消 FBX 根节点和左右锁骨的不同轴向。
    private static AnimationClip Bake(Transform root, Definition data)
    {
        Transform Joint(string path) => root.Find(path) ?? throw new InvalidDataException("缺少受击骨骼 " + path);
        var up = (Joint(Paths[4]).position - Joint("root/pelvis").position).normalized;
        var right = Joint("root/pelvis/thigh_r").position - Joint("root/pelvis/thigh_l").position;
        var basis = Quaternion.LookRotation(Vector3.Cross(right, up), up);
        var clip = new AnimationClip { frameRate = 60f, wrapMode = WrapMode.ClampForever };
        var times = new float[data.frames + 1];
        for (int i = 0; i < times.Length; ++i) times[i] = i / clip.frameRate;
        var bindings = new EditorCurveBinding[Paths.Length * 4];
        var curves = new AnimationCurve[bindings.Length];
        for (int bone = 0; bone < Paths.Length; ++bone)
        {
            var joint = Joint(Paths[bone]);
            var axes = Quaternion.Inverse(joint.rotation) * basis;
            var inverse = Quaternion.Inverse(axes);
            var angles = new AnimationCurve[3];
            for (int axis = 0; axis < 3; ++axis)
            {
                var keys = new Keyframe[HitReactionLayer.KeyCount];
                for (int i = 1; i < keys.Length - 1; ++i)
                    keys[i] = new Keyframe(HitReactionLayer.KeyPhase(i), data.keys[i - 1].Angles(bone)[axis]);
                keys[keys.Length - 1] = new Keyframe(1f, 0f);
                var curve = angles[axis] = new AnimationCurve(keys);
                for (int i = 1; i < keys.Length - 1; ++i)
                {
                    AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                    AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                }
            }
            var samples = new Quaternion[times.Length];
            for (int i = 0; i < samples.Length; ++i)
            {
                float t = (float)i / data.frames;
                var delta = Quaternion.Euler(angles[0].Evaluate(t), angles[1].Evaluate(t), angles[2].Evaluate(t));
                samples[i] = joint.localRotation * (axes * delta * inverse);
            }
            for (int axis = 0; axis < 4; ++axis)
            {
                int index = 4 * bone + axis;
                bindings[index] = EditorCurveBinding.FloatCurve(Paths[bone], typeof(Transform), "m_LocalRotation." + "xyzw"[axis]);
                curves[index] = GaitPoseBaker.SampledCurve(times, Array.ConvertAll(samples, q => q[axis]));
            }
        }
        AnimationUtility.SetEditorCurves(clip, bindings, curves);
        clip.EnsureQuaternionContinuity();
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.startTime = 0f;
        settings.stopTime = times[times.Length - 1];
        settings.loopTime = false;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        return clip;
    }
}
