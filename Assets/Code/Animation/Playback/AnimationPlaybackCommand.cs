using System;
using System.Diagnostics;
using UnityEngine;

// 描述角色动画入口实际提交的状态和时间单位，供编辑器观察。
[Serializable]
public struct AnimationPlaybackCommand
{
    public int layer, target, previous, current;
    public bool fading, interrupted;
    public float duration, phase, offsetSeconds;
    public static event Action<Animator, AnimationPlaybackCommand> Submitted;

    // 只在编辑器存在监听者时读取切入前状态，保留同帧命令顺序。
    [Conditional("UNITY_EDITOR")]
    internal static void Observe(Animator animator, int layer, CharacterMotion target, CharacterMotion previous,
        bool fading, float duration, float phase, float offsetSeconds)
    {
        var listener = Submitted;
        if (listener == null) return;
        listener(animator, new AnimationPlaybackCommand
        {
            layer = layer, target = (int)target, previous = (int)previous,
            current = animator.GetCurrentAnimatorStateInfo(layer).fullPathHash,
            interrupted = animator.IsInTransition(layer), fading = fading,
            duration = duration, phase = phase, offsetSeconds = offsetSeconds
        });
    }
}
