using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

// 将受伤或死亡动作的作者关键姿势烘焙为角色 Generic 骨架上的独立非循环片段。
[ScriptedImporter(1, "bodymotion")]
internal sealed class InjuryMotionImporter : ScriptedImporter
{
    // 保存源待机姿势和以秒标注的动作关键帧。
    [Serializable]
    private sealed class Definition
    {
        public string sourceGuid;
        public long sourceClipId;
        public float lowPoseTime;
        public Key[] keys;
    }

    // 角度相对角色解剖朝向，travel 以腿长为单位，limbs 是动作对持枪待机的覆盖。
    [Serializable]
    private sealed class Key
    {
        public float time, pitch, roll, spine, hip, knee, split, arm, elbow, spread, limbs, travel;
    }

    // 保存骨骼采样前的局部姿势和在该姿势下的角色轴。
    private sealed class Bone
    {
        internal readonly Transform joint;
        internal readonly string path;
        internal readonly Quaternion rest;
        internal readonly Vector3 right, forward;
        internal readonly List<Quaternion> samples = new List<Quaternion>();

        // 绑定角色根相对路径并固定解剖转轴。
        internal Bone(Transform joint, Transform root, Vector3 right, Vector3 forward)
        {
            this.joint = joint;
            path = AnimationUtility.CalculateTransformPath(joint, root);
            rest = joint.localRotation;
            this.right = joint.InverseTransformDirection(right);
            this.forward = joint.InverseTransformDirection(forward);
        }

        // 在待机骨骼旋转上叠加前后俯仰与侧倾。
        internal void Bend(float pitch, float roll) =>
            joint.localRotation = rest * Quaternion.AngleAxis(roll, forward) * Quaternion.AngleAxis(pitch, right);

        // 统一四元数半球，避免插值经过反向长弧。
        internal void Capture()
        {
            Quaternion q = joint.localRotation;
            if (samples.Count > 0 && Quaternion.Dot(q, samples[samples.Count - 1]) < 0f)
                q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            samples.Add(q);
        }
    }

    // 从作者标定中读取高低姿分界，供预制体在实际片段时长内校验。
    internal static float LowPoseTime(string path) =>
        JsonUtility.FromJson<Definition>(File.ReadAllText(path)).lowPoseTime;

    // 解析片段定义，跟踪源模型导入依赖并发布可直接绑定到控制器的片段。
    public override void OnImportAsset(AssetImportContext context)
    {
        var data = JsonUtility.FromJson<Definition>(File.ReadAllText(context.assetPath));
        if (data?.keys == null || data.keys.Length < 2 || data.keys[0].time != 0f ||
            data.keys.Skip(1).Where((key, i) => !(key.time > data.keys[i].time)).Any())
            throw new InvalidDataException("全身动作关键帧必须从零开始且严格递增。");
        var source = FootSupportClip.LoadSource(context, data.sourceGuid, data.sourceClipId);
        var model = Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GetAssetPath(source)));
        model.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            source.SampleAnimation(model, 0f);
            var clip = Bake(model.transform, source, data.keys);
            var support = AnimationCurve.Constant(0f, clip.length, 0f);
            FootSupportClip.Publish(context, clip, support, support);
        }
        finally { DestroyImmediate(model); }
    }

    // 从立姿确定角色上下及左右轴，逐帧摆放关节并用身体最低接触点保持贴地。
    private static AnimationClip Bake(Transform root, AnimationClip source, Key[] keys)
    {
        var joints = root.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name)
            .ToDictionary(g => g.Key, g => g.First());
        Vector3 vertical = joints["head"].position - (joints["foot_l"].position + joints["foot_r"].position) * 0.5f;
        Vector3 up = CardinalAxis(root, vertical);
        Vector3 right = Vector3.ProjectOnPlane(joints["thigh_r"].position - joints["thigh_l"].position, up).normalized;
        Vector3 forward = Vector3.Cross(right, up).normalized;
        string[] names = { "pelvis", "spine_02", "neck_01", "thigh_l", "calf_l", "foot_l", "thigh_r", "calf_r",
            "foot_r", "upperarm_l", "lowerarm_l", "upperarm_r", "lowerarm_r" };
        var bones = names.ToDictionary(name => name, name => new Bone(joints[name], root, right, forward));
        var hips = bones["pelvis"];
        Vector3 origin = hips.joint.position;
        Quaternion upright = hips.joint.rotation;
        float leg = Vector3.Dot(origin - (joints["foot_l"].position + joints["foot_r"].position) * 0.5f, up);
        float floor = Lowest(joints, up, leg);
        float duration = keys[keys.Length - 1].time;
        int steps = Mathf.Max(1, Mathf.RoundToInt(duration * 30f));
        var times = new float[steps + 1];
        var positions = new Vector3[steps + 1];
        int segment = 0;
        for (int i = 0; i <= steps; i++)
        {
            times[i] = duration * i / steps;
            while (segment < keys.Length - 2 && times[i] > keys[segment + 1].time) segment++;
            var a = keys[segment];
            var b = keys[segment + 1];
            float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a.time, b.time, times[i]));
            float Mix(float first, float last) => Mathf.Lerp(first, last, t);
            foreach (var bone in bones.Values) bone.joint.localRotation = bone.rest;
            hips.joint.position = origin + forward * (leg * Mix(a.travel, b.travel));
            hips.Bend(Mix(a.pitch, b.pitch), Mix(a.roll, b.roll));
            bones["spine_02"].Bend(Mix(a.spine, b.spine), 0f);
            bones["neck_01"].Bend(Mix(a.spine, b.spine) * 0.35f, 0f);
            Quaternion body = hips.joint.rotation * Quaternion.Inverse(upright);
            float influence = Mix(a.limbs, b.limbs);
            for (int side = -1; side <= 1; side += 2)
            {
                string suffix = side < 0 ? "_l" : "_r";
                float hip = Mix(a.hip, b.hip) + side * Mix(a.split, b.split);
                float arm = Mix(a.arm, b.arm) - side * Mix(a.split, b.split);
                Vector3 Direction(float flex, float spread) => body *
                    (Quaternion.AngleAxis(-flex, right) * (-up) + right * (side * spread)).normalized;
                Aim(joints, "thigh", "calf", suffix, Direction(hip, 0.10f), influence);
                Aim(joints, "calf", "foot", suffix, Direction(hip - Mix(a.knee, b.knee), 0.08f), influence);
                bones["foot" + suffix].Bend((hip - Mix(a.knee, b.knee)) * influence, 0f);
                float spread = Mix(a.spread, b.spread);
                Aim(joints, "upperarm", "lowerarm", suffix, Direction(arm, spread), influence);
                Aim(joints, "lowerarm", "hand", suffix, Direction(arm + Mix(a.elbow, b.elbow), spread * 0.4f), influence);
            }
            hips.joint.position += up * (floor - Lowest(joints, up, leg));
            positions[i] = hips.joint.localPosition;
            foreach (var bone in bones.Values) bone.Capture();
        }
        return WriteClip(source, bones.Values, hips.path, positions, times);
    }

    // 将输入方向投影到模型主轴，规避 FBX 外层坐标校正及待机歪头的影响。
    private static Vector3 CardinalAxis(Transform root, Vector3 direction)
    {
        Vector3[] axes = { root.right, root.up, root.forward };
        var axis = axes.OrderByDescending(v => Mathf.Abs(Vector3.Dot(direction, v))).First();
        return Vector3.Dot(direction, axis) >= 0f ? axis : -axis;
    }

    // 调整一节肢体的世界指向，同时保留源姿势的扭转与起步混合。
    private static void Aim(Dictionary<string, Transform> joints, string parent, string child, string side,
        Vector3 direction, float influence)
    {
        var joint = joints[parent + side];
        Vector3 from = joints[child + side].position - joint.position;
        joint.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(from, direction), influence) * joint.rotation;
    }

    // 用脚底、膝、骨盆、胸、头和手肘的外缘估算此帧的地面接触高度。
    private static float Lowest(Dictionary<string, Transform> joints, Vector3 up, float leg)
    {
        float Edge(string bone, float padding) => Vector3.Dot(joints[bone].position, up) - leg * padding;
        return Mathf.Min(Edge("ball_l", 0.035f), Edge("ball_r", 0.035f), Edge("foot_l", 0.07f), Edge("foot_r", 0.07f),
            Edge("calf_l", 0.07f), Edge("calf_r", 0.07f), Edge("pelvis", 0.12f), Edge("spine_04", 0.14f),
            Edge("head", 0.14f), Edge("lowerarm_l", 0.055f), Edge("lowerarm_r", 0.055f),
            Edge("hand_l", 0.035f), Edge("hand_r", 0.035f));
    }

    // 写入整套待机骨架的基准曲线，再以动作曲线覆盖参与表演的关节。
    private static AnimationClip WriteClip(AnimationClip source, IEnumerable<Bone> bones, string hips,
        Vector3[] positions, float[] times)
    {
        float end = times[times.Length - 1];
        var tracks = new Dictionary<EditorCurveBinding, AnimationCurve>();
        foreach (var binding in AnimationUtility.GetCurveBindings(source))
        {
            if (binding.type == typeof(Transform))
                tracks[binding] = AnimationCurve.Constant(0f, end, AnimationUtility.GetEditorCurve(source, binding).Evaluate(0f));
        }
        void Track(string path, string channel, int axis, float[] samples)
        {
            var binding = EditorCurveBinding.FloatCurve(path, typeof(Transform), channel + "." + "xyzw"[axis]);
            tracks[binding] = GaitPoseBaker.SampledCurve(times, samples);
        }
        foreach (var bone in bones)
            for (int axis = 0; axis < 4; axis++)
                Track(bone.path, "m_LocalRotation", axis, bone.samples.Select(q => q[axis]).ToArray());
        for (int axis = 0; axis < 3; axis++)
            Track(hips, "m_LocalPosition", axis, positions.Select(p => p[axis]).ToArray());
        var clip = new AnimationClip { frameRate = 30f, wrapMode = WrapMode.ClampForever };
        var bindings = tracks.Keys.ToArray();
        AnimationUtility.SetEditorCurves(clip, bindings, bindings.Select(b => tracks[b]).ToArray());
        clip.EnsureQuaternionContinuity();
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.startTime = 0f;
        settings.stopTime = end;
        settings.loopTime = false;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        return clip;
    }
}
