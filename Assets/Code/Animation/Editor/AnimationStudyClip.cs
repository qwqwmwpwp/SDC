using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// 保存可独立加载的逐帧录像及原始动画资源的身份。
[Serializable]
internal sealed class AnimationStudyClip
{
    // 保留旧动作表，版本 7 起记录移动混合参数和步频。
    private const int VersionFiveCount = (int)CharacterMotion.RifleRaise + 1;
    public int version;
    public string controllerGuid, controllerRevision, modelGuid, modelRevision;
    public string[] states;
    public Vector3 origin, modelOffset, modelScale;
    public Quaternion heading, modelRotation;
    public int visibleStart;
    internal const int FrameRate = 30;
    public int[] playbackFrames; // 每个 1/30 秒显示帧对应的最后一次已完成的源采样。
    public List<StudyFrame> frames = new List<StudyFrame>(512);
    public List<StudySwitch> switches = new List<StudySwitch>(64);
    internal static readonly int StopTime = Animator.StringToHash(CharacterMotionLayers.StopTime);

    internal static readonly int TurnTime = Animator.StringToHash(CharacterMotionLayers.TurnTime);

    internal static readonly int RaiseTime = Animator.StringToHash(RifleRaiseMotion.TimeParameter);

    // 从绑定的控制器和原始导入模型生成可搬迁的片段头。
    internal static AnimationStudyClip Create(Transform root, Animator animator)
    {
        if (!root || !animator || !animator.transform.IsChildOf(root) || !animator.isInitialized ||
            animator.layerCount != 2 || animator.GetLayerIndex(CharacterMotionLayers.UpperName) != 1 ||
            animator.GetLayerIndex(CharacterMotionLayers.BaseName) != 0)
            throw new InvalidOperationException("请选择运行中的角色根节点和使用 SDC 两层控制器的模型。");
        var model = PrefabUtility.GetCorrespondingObjectFromOriginalSource(animator);
        string modelPath = AssetDatabase.GetAssetPath(model);
        // 运行时生成的角色可能没有预制体连接，当前角色的 Avatar 仍指向原始 FBX。
        if ((string.IsNullOrEmpty(modelPath) || !(AssetImporter.GetAtPath(modelPath) is ModelImporter)) && animator.avatar)
        {
            modelPath = AssetDatabase.GetAssetPath(animator.avatar);
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            model = source ? source.GetComponent<Animator>() : null;
            if (!model || model.avatar != animator.avatar) modelPath = "";
        }
        string controllerPath = AssetDatabase.GetAssetPath(animator.runtimeAnimatorController);
        if (string.IsNullOrEmpty(controllerPath) || string.IsNullOrEmpty(modelPath) ||
            !(AssetImporter.GetAtPath(modelPath) is ModelImporter) ||
            AssetDatabase.LoadAssetAtPath<GameObject>(modelPath).GetComponent<Animator>() != model)
            throw new InvalidOperationException("模型需来自根节点带 Animator 的导入模型，控制器需为项目资源。");
        var clip = new AnimationStudyClip
        {
            version = 7,
            visibleStart = -1, states = new string[CharacterMotionLayers.MotionCount],
            controllerGuid = AssetDatabase.AssetPathToGUID(controllerPath), modelGuid = AssetDatabase.AssetPathToGUID(modelPath),
            controllerRevision = AssetDatabase.GetAssetDependencyHash(controllerPath).ToString(),
            modelRevision = AssetDatabase.GetAssetDependencyHash(modelPath).ToString(),
            modelOffset = Quaternion.Inverse(root.rotation) * (animator.transform.position - root.position),
            modelScale = animator.transform.lossyScale, modelRotation = Quaternion.Inverse(root.rotation) * animator.transform.rotation
        };
        for (int i = 0; i < clip.states.Length; i++)
        {
            var motion = (CharacterMotion)i;
            int layer = CharacterMotionLayers.Layer(motion);
            clip.states[i] = animator.GetLayerName(layer) + "." + motion;
            if (CharacterMotionLayers.Required(motion) && !animator.HasState(layer, Animator.StringToHash(clip.states[i])))
                throw new InvalidOperationException("模型控制器缺少状态 " + clip.states[i]);
        }
        return clip;
    }

    // 验证文件结构与命令归属，拒绝无效索引和不可重演的时间轴。
    internal void Validate()
    {
        int stateCount = version < 3 ? (int)CharacterMotion.Aim + 1 :
            version == 3 ? (int)CharacterMotion.RunTurnRightRightFoot + 1 :
            version == 4 ? (int)CharacterMotion.DeathProne + 1 :
            version == 5 ? VersionFiveCount : states?.Length ?? 0;
        if (version < 1 || version > 7 || states == null || states.Length != stateCount ||
            stateCount > CharacterMotionLayers.MotionCount || (version == 6 && stateCount <= VersionFiveCount) ||
            (version >= 7 && stateCount <= (int)CharacterMotion.Locomotion) ||
            frames == null || visibleStart < 0 || visibleStart >= frames.Count || switches == null)
            throw new InvalidDataException("片段版本或帧范围无效。");
        for (int i = 0; i < states.Length; i++)
        {
            var motion = (CharacterMotion)i;
            string layer = CharacterMotionLayers.Layer(motion) == 0 ? CharacterMotionLayers.BaseName : CharacterMotionLayers.UpperName;
            if (states[i] != layer + "." + motion) throw new InvalidDataException("片段动作表与当前项目不兼容。");
        }
        int cursor = 0;
        double priorTime = double.NegativeInfinity;
        foreach (var frame in frames)
        {
            if (frame.firstSwitch != cursor || frame.switchCount < 0 || frame.switchCount > switches.Count - cursor ||
                !double.IsFinite(frame.time) || frame.time < priorTime || !float.IsFinite(frame.delta) || frame.delta < 0f ||
                !float.IsFinite(frame.speed) || !float.IsFinite(frame.upperWeight) || !float.IsFinite(frame.stopTime) ||
                !float.IsFinite(frame.raiseTime) || frame.raiseTime < 0f || frame.raiseTime > 1f ||
                !float.IsFinite(frame.turnTime) || frame.turnTime < 0f || frame.turnTime > 1f ||
                (version >= 7 && (!float.IsFinite(frame.direction.sqrMagnitude) || !float.IsFinite(frame.runWeight) ||
                    !float.IsFinite(frame.arcWeight) || !float.IsFinite(frame.gaitSpeed))) ||
                !float.IsFinite(frame.position.sqrMagnitude) || !float.IsFinite(Quaternion.Dot(frame.rotation, frame.rotation)))
                throw new InvalidDataException("片段时间或切换范围无效。");
            cursor += frame.switchCount;
            priorTime = frame.time;
        }
        if (cursor != switches.Count) throw new InvalidDataException("存在没有所属帧的切换。");
        foreach (var entry in switches)
        {
            var cmd = entry.command;
            if ((uint)cmd.target >= states.Length || (uint)cmd.previous >= states.Length ||
                cmd.layer != CharacterMotionLayers.Layer((CharacterMotion)cmd.target) ||
                !float.IsFinite(cmd.duration) || cmd.duration < 0f || !float.IsFinite(cmd.phase) || !float.IsFinite(cmd.offsetSeconds))
                throw new InvalidDataException("切换命令参数无效。");
        }
        BuildOrCheckPlaybackFrames();
    }

    // 把最后一个不足一帧的区间也映射到显示帧，保留片尾状态和事件。
    internal static int LastPlaybackFrame(double duration) =>
        checked((int)Math.Ceiling(Math.Max(0d, duration) * FrameRate));

    // 以可见起点为零建立固定时间格，旧录像按原时间戳迁移，已有索引逐项校验。
    private void BuildOrCheckPlaybackFrames()
    {
        double start = frames[visibleStart].time;
        int count = checked(LastPlaybackFrame(frames[frames.Count - 1].time - start) + 1);
        bool create = playbackFrames == null || playbackFrames.Length == 0;
        if (!create && playbackFrames.Length != count) throw new InvalidDataException("30 帧时间轴长度无效。");
        var indices = create ? new int[count] : playbackFrames;
        int source = visibleStart;
        for (int i = 0; i < count; i++)
        {
            double time = (double)i / FrameRate;
            while (source + 1 < frames.Count && (i == count - 1 || frames[source + 1].time - start <= time))
                source++;
            if (create) indices[i] = source;
            else if (indices[i] != source) throw new InvalidDataException("30 帧时间轴与源采样不匹配。");
        }
        playbackFrames = indices;
        if (version == 1) version = 2;
    }

    // 先写入同目录临时文件，再整体替换或创建目标文件。
    internal void Save(string path)
    {
        string staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(staging, JsonUtility.ToJson(this));
            if (File.Exists(path)) File.Replace(staging, path, null);
            else File.Move(staging, path);
        }
        finally
        {
            if (File.Exists(staging)) File.Delete(staging);
        }
    }
}

// 保存一层已经求值的状态、时间及过渡进度。
[Serializable]
internal struct StudyLayer
{
    public int current, next;
    public float phase, nextPhase, progress;
    public bool transition;

    // 一次性读取当前状态，并仅在过渡期间读取目标。
    internal static StudyLayer Read(Animator animator, int layer)
    {
        var state = animator.GetCurrentAnimatorStateInfo(layer);
        var result = new StudyLayer { current = state.fullPathHash, phase = state.normalizedTime, transition = animator.IsInTransition(layer) };
        if (result.transition)
        {
            var target = animator.GetNextAnimatorStateInfo(layer);
            result.next = target.fullPathHash;
            result.nextPhase = target.normalizedTime;
            result.progress = animator.GetAnimatorTransitionInfo(layer).normalizedTime;
        }
        return result;
    }
}

// 将录制的动作命令与原始提交帧关联，列表次序即帧内次序。
[Serializable]
internal struct StudySwitch
{
    public int sourceFrame;
    public AnimationPlaybackCommand command;
}

// 保存一次画面采样及本次求值之前的命令范围。
[Serializable]
internal struct StudyFrame
{
    public int sourceFrame, firstSwitch, switchCount;
    public double time;
    public float delta, speed, stopTime, turnTime, raiseTime, upperWeight;
    public Vector2 direction;
    public float runWeight, arcWeight, gaitSpeed;
    public Vector3 position;
    public Quaternion rotation;
    public StudyLayer body, upper;
    public bool Stable => !body.transition && !upper.transition && body.current != 0;
}
