using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// 在源 Generic 骨架上采样导入后的实际姿势，按原来的骨骼绑定生成循环片段。
internal static class GaitPoseBaker
{
    // 保存源骨骼在单个采样点的局部变换。
    private struct Pose
    {
        public Vector3 position, scale;
        public Quaternion rotation;

        // 捕获姿势时使用源骨骼自身的局部坐标。
        public Pose(Transform bone)
        {
            position = bone.localPosition;
            rotation = bone.localRotation;
            scale = bone.localScale;
        }

        // 在源循环的最后一个采样间隔收拢裁切造成的接缝。
        public static Pose Blend(Pose a, Pose b, float weight) => new Pose
        {
            position = Vector3.Lerp(a.position, b.position, weight),
            rotation = Quaternion.Slerp(a.rotation, b.rotation, weight),
            scale = Vector3.Lerp(a.scale, b.scale, weight)
        };
    }

    // 记录一个骨骼的原始曲线绑定，并让相邻采样使用同半球的四元数。
    private sealed class Bone
    {
        public Transform transform;
        public Pose first, last;
        private Quaternion previous;
        private readonly EditorCurveBinding[] bindings;
        private readonly int[] channels;
        private readonly float[][] values;

        // 将 Unity 的 Generic 骨骼曲线映射到位移、旋转和缩放分量。
        public Bone(Transform transform, EditorCurveBinding[] bindings, int samples)
        {
            this.transform = transform;
            this.bindings = bindings;
            channels = new int[bindings.Length];
            values = new float[bindings.Length][];
            for (int i = 0; i < bindings.Length; i++)
            {
                string property = bindings[i].propertyName;
                int split = property.LastIndexOf('.');
                int axis = "xyzw".IndexOf(property[property.Length - 1]);
                string group = split >= 0 ? property.Substring(0, split) : "";
                int offset = group == "m_LocalPosition" ? 0 : group == "m_LocalRotation" ? 3 :
                    group == "m_LocalScale" ? 7 : -1;
                if (bindings[i].type != typeof(Transform) || offset < 0 || axis < 0 || (offset != 3 && axis > 2))
                    throw new InvalidDataException("无法重定时的动画属性 " + property);
                channels[i] = offset + axis;
                values[i] = new float[samples];
            }
        }

        // 读取本帧源姿势或循环接缝插值，写入每个原始绑定的采样序列。
        public void Capture(int index, float seamWeight)
        {
            Pose pose = seamWeight >= 0f ? Pose.Blend(last, first, seamWeight) : new Pose(transform);
            Quaternion q = pose.rotation;
            if (index > 0 && Quaternion.Dot(q, previous) < 0f)
                q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            previous = q;
            for (int i = 0; i < channels.Length; i++)
            {
                int channel = channels[i];
                values[i][index] = channel < 3 ? pose.position[channel] :
                    channel < 7 ? q[channel - 3] : pose.scale[channel - 7];
            }
        }

        // 汇总各骨骼曲线以便一次提交给编辑器。
        public void Append(float[] times, List<EditorCurveBinding> output, List<AnimationCurve> curves)
        {
            for (int i = 0; i < bindings.Length; i++)
            {
                output.Add(bindings[i]);
                curves.Add(SampledCurve(times, values[i]));
            }
        }
    }

    // 以至少两倍源帧率采样，同时保留公共标记的精确时刻。
    internal static float[] SampleTimes(AnimationClip source, GaitMarkers reference)
    {
        int count = Mathf.Max(2, Mathf.CeilToInt(source.length * Mathf.Max(60f, source.frameRate * 2f)));
        var phases = new List<float> { 0f, reference.leftContact, reference.rightPassing,
            reference.rightContact, reference.leftPassing, 1f };
        for (int i = 1; i < count; i++)
        {
            float phase = (float)i / count;
            if (!phases.Take(6).Any(mark => Mathf.Abs(mark - phase) < 0.00001f))
                phases.Add(phase);
        }
        return phases.Distinct().OrderBy(t => t).Select(t => t * source.length).ToArray();
    }

    // 保留源循环时长、骨骼路径与设置，并在离开制作流程时释放采样模型。
    internal static AnimationClip Bake(AnimationClip source, string path, float[] times, float[] phases)
    {
        var model = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
        model.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            var bones = AnimationUtility.GetCurveBindings(source).GroupBy(binding => binding.path).Select(group =>
            {
                var bone = group.Key.Length == 0 ? model.transform : model.transform.Find(group.Key);
                if (!bone)
                    throw new InvalidDataException("源骨架缺少 " + group.Key);
                return new Bone(bone, group.ToArray(), times.Length);
            }).ToArray();
            if (bones.Length == 0)
                throw new InvalidDataException("步态片段缺少 Generic 骨骼曲线。");
            float seamLength = Mathf.Min(1f / source.frameRate, source.length);
            float seamStart = source.length - seamLength;
            source.SampleAnimation(model, 0f);
            foreach (var bone in bones)
                bone.first = new Pose(bone.transform);
            source.SampleAnimation(model, seamStart);
            foreach (var bone in bones)
                bone.last = new Pose(bone.transform);

            for (int i = 0; i < times.Length; i++)
            {
                float time = phases[i] * source.length;
                float seamWeight = (time - seamStart) / seamLength;
                if (seamWeight < 0f)
                    source.SampleAnimation(model, time);
                foreach (var bone in bones)
                    bone.Capture(i, seamWeight);
            }

            var clip = new AnimationClip { frameRate = source.frameRate, wrapMode = source.wrapMode };
            var bindings = new List<EditorCurveBinding>();
            var curves = new List<AnimationCurve>();
            foreach (var bone in bones)
                bone.Append(times, bindings, curves);
            AnimationUtility.SetEditorCurves(clip, bindings.ToArray(), curves.ToArray());
            clip.EnsureQuaternionContinuity();
            var settings = AnimationUtility.GetAnimationClipSettings(source);
            settings.startTime = 0f;
            settings.stopTime = source.length;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            return clip;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(model);
        }
    }

    // 常量只存首尾，变化分量使用线性切线以避免足部权重或姿势过冲。
    internal static AnimationCurve SampledCurve(float[] times, float[] values)
    {
        int last = values.Length - 1;
        if (values.All(value => Mathf.Abs(value - values[0]) <= 0.0000001f))
            return AnimationCurve.Constant(times[0], times[last], values[0]);
        var keys = new Keyframe[values.Length];
        float previous = 0f;
        for (int i = 0; i <= last; i++)
        {
            float next = i == last ? previous : (values[i + 1] - values[i]) / (times[i + 1] - times[i]);
            keys[i] = new Keyframe(times[i], values[i], i == 0 ? next : previous, next);
            previous = next;
        }
        return new AnimationCurve(keys);
    }
}
