using UnityEngine;

// 维护同一角色所有行为共用的可逆上身进度，与动画控制器的绑定状态无关。
internal sealed class CharacterPoseState
{
    internal float Phase { get; private set; }
    internal bool IsShouldered => ReachedShoulder(Phase);
    internal bool Interrupted { get; private set; }

    // 本机准备射击和主机复核沿用同一个抵肩时点。
    internal static bool ReachedShoulder(float phase) => phase >= RifleRaiseMotion.ContactPhase && phase <= 1f;

    // 远端已经从快照得到举枪进度，只在本地计算混合与约束。
    internal void Observe(float phase, bool interrupt)
    {
        Phase = interrupt ? 0f : phase;
        Interrupted = interrupt;
    }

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
