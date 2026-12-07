using System;
using System.Collections.Generic;
using UnityEngine;

// 按基础层实际播放的移动片段混合左右脚接触曲线，与上身瞄准权重独立。
public sealed class GroundFootContacts : ScriptableObject
{
    // 存放一个实际动画剪辑的左右脚支撑权重，横轴为该循环的归一化相位。
    [Serializable]
    private struct ClipContacts
    {
        public AnimationClip clip;
        public AnimationCurve left, right;
    }

    [SerializeField] private ClipContacts[] clips;
    private static readonly int Ground = Animator.StringToHash("Base Layer.Ground");

    // 按基础层片段权重混合两脚当前的接触权重。
    internal Vector2 Read(Animator animator, List<AnimatorClipInfo> activeClips)
    {
        var state = animator.GetCurrentAnimatorStateInfo(0);
        if (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).fullPathHash == Ground)
        {
            state = animator.GetNextAnimatorStateInfo(0);
            animator.GetNextAnimatorClipInfo(0, activeClips);
        }
        else
            animator.GetCurrentAnimatorClipInfo(0, activeClips);
        if (state.fullPathHash != Ground)
            return Vector2.zero;

        // 当前走跑混合树共享相位，各子片段的速度倍率为 1、循环偏移为 0。
        // Update 中读到的是最近完成的求值，按本帧动画时钟推进到将要输出的相位。
        float delta = animator.updateMode == AnimatorUpdateMode.UnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
        float advance = state.length > 0f ? delta * animator.speed * state.speed * state.speedMultiplier / state.length : 0f;
        float phase = Mathf.Repeat(state.normalizedTime + advance, 1f);
        Vector2 result = Vector2.zero;
        float total = 0f;
        foreach (var active in activeClips)
        {
            var clip = active.clip;
            total += active.weight;
            foreach (var entry in clips)
            {
                if (entry.clip != clip)
                    continue;
                result += active.weight * new Vector2(entry.left.Evaluate(phase), entry.right.Evaluate(phase));
                break;
            }
        }
        return total > 0f ? result / total : Vector2.zero;
    }
}
