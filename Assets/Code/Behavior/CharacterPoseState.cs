using UnityEngine;

// 维护同一角色所有行为共用的可逆上身进度，与动画控制器的绑定状态无关。
internal sealed class CharacterPoseState
{
    internal float Phase { get; private set; }
    internal bool IsShouldered => Phase >= RifleRaiseMotion.ContactPhase;
    internal bool Interrupted { get; private set; }

    // 每个生效组合只推进一次，同一姿态跨行为保持，硬中断立即撤回。
    internal void Advance(UpperAnimation upper, bool interrupt, float delta)
    {
        Interrupted = interrupt;
        if (interrupt) Phase = 0f;
        Phase = Mathf.MoveTowards(Phase, upper == UpperAnimation.Aim ? 1f : 0f, delta / RifleRaiseMotion.Duration);
    }

    // 停用时清除本次运行留下的逻辑姿态。
    internal void Reset()
    {
        Phase = 0f;
        Interrupted = false;
    }
}
