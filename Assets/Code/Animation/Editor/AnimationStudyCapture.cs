using System;
using System.Collections.Generic;
using UnityEngine;

// 按渲染帧对齐外部只读采样、角色播放通知和录制前的预演历史。
internal sealed class AnimationStudyCapture : IDisposable
{
    private readonly Transform root;
    private readonly Animator animator;
    private readonly RuntimeAnimatorController controller;
    private readonly AnimationStudyFrameClock clock;
    private readonly List<StudySwitch> pending = new List<StudySwitch>(4);
    private readonly AnimationStudyClip clip;
    private bool recording, disposed, invalidated;
    internal bool Recording => recording;
    internal bool Ended => invalidated || !clock || !root || !animator;
    internal int Count => clip.visibleStart < 0 ? 0 :
        1 + AnimationStudyClip.LastPlaybackFrame(clip.frames[clip.frames.Count - 1].time - clip.frames[clip.visibleStart].time);

    // 绑定观察对象和更新时钟，保持源角色的组件及执行顺序。
    internal AnimationStudyCapture(Transform root, Animator animator)
    {
        this.root = root;
        this.animator = animator;
        if (animator && animator.updateMode == AnimatorUpdateMode.AnimatePhysics)
            throw new InvalidOperationException("当前录制器支持按画面帧更新的 Animator。");
        clip = AnimationStudyClip.Create(root, animator);
        controller = animator.runtimeAnimatorController;
        var host = new GameObject("动画研究采样时钟") { hideFlags = HideFlags.HideAndDontSave };
        clock = host.AddComponent<AnimationStudyFrameClock>();
        clock.Sample += Capture;
        AnimationPlaybackCommand.Submitted += Queue;
    }

    // 将下一次完整采样标记为可见片段起点。
    internal void Begin()
    {
        recording = true;
    }

    // 只收集目标动画器的命令，使用预留容量避免每帧分配。
    private void Queue(Animator source, AnimationPlaybackCommand command)
    {
        if (source == animator && !Ended)
            pending.Add(new StudySwitch { sourceFrame = Time.frameCount, command = command });
    }

    // 每画面帧在动画求值后保存根轨迹、两层状态及有序事件。
    private void Capture()
    {
        if (Ended) return;
        if (!root || !animator || !animator.isActiveAndEnabled || !animator.isInitialized ||
            animator.runtimeAnimatorController != controller || animator.updateMode == AnimatorUpdateMode.AnimatePhysics)
        {
            invalidated = true;
            return;
        }
        var frame = new StudyFrame
        {
            sourceFrame = Time.frameCount, time = Time.unscaledTimeAsDouble,
            delta = animator.updateMode == AnimatorUpdateMode.UnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime,
            speed = animator.speed, position = root.position, rotation = root.rotation,
            direction = new Vector2(animator.GetFloat(CharacterMotionLayers.MoveX), animator.GetFloat(CharacterMotionLayers.MoveZ)),
            runWeight = animator.GetFloat(CharacterMotionLayers.RunWeight),
            arcWeight = animator.GetFloat(CharacterMotionLayers.ArcWeight),
            gaitSpeed = animator.GetFloat(CharacterMotionLayers.GaitSpeed),
            stopTime = animator.GetFloat(AnimationStudyClip.StopTime), turnTime = animator.GetFloat(AnimationStudyClip.TurnTime),
            raiseTime = animator.GetFloat(AnimationStudyClip.RaiseTime), upperWeight = animator.GetLayerWeight(1),
            body = StudyLayer.Read(animator, 0), upper = StudyLayer.Read(animator, 1)
        };
        // 观察期间仅保留最近稳定帧及后续过渡，以便从混合中间开始录制。
        if (!recording && frame.Stable)
        {
            clip.frames.Clear();
            clip.switches.Clear();
            pending.Clear();
        }
        if (recording && clip.visibleStart < 0) clip.visibleStart = clip.frames.Count;
        frame.firstSwitch = clip.switches.Count;
        frame.switchCount = pending.Count;
        clip.switches.AddRange(pending);
        pending.Clear();
        clip.frames.Add(frame);
    }

    // 完成片段并统一换算为相对于可见起点的时间、位置和旋转。
    internal AnimationStudyClip Finish()
    {
        Dispose();
        if (clip.visibleStart < 0) return null;
        var start = clip.frames[clip.visibleStart];
        clip.origin = start.position;
        clip.heading = start.rotation;
        var inverse = Quaternion.Inverse(start.rotation);
        for (int i = 0; i < clip.frames.Count; i++)
        {
            var frame = clip.frames[i];
            frame.time -= start.time;
            frame.position = inverse * (frame.position - start.position);
            frame.rotation = inverse * frame.rotation;
            clip.frames[i] = frame;
        }
        return clip;
    }

    // 解除两个观察入口并销毁本工具创建的临时时钟。
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        AnimationPlaybackCommand.Submitted -= Queue;
        if (clock)
        {
            clock.Sample -= Capture;
            UnityEngine.Object.DestroyImmediate(clock.gameObject);
        }
    }
}
