using UnityEngine;

// 保存已交付的局部反应，动画绑定成功时才开始衰减。
internal readonly struct ReactionDemand
{
    internal readonly HitRegion Region;
    internal readonly Vector3 Direction;
    internal readonly float Lateral;
    internal readonly bool Heavy;

    // 固定命中方向和相对身体中心的横向偏移。
    internal ReactionDemand(in InjuryImpact impact, bool heavy)
    {
        Region = impact.Region;
        Direction = impact.LocalDirection;
        Lateral = impact.Lateral;
        Heavy = heavy;
    }
}

// 全身动作的逻辑阶段，与具体的控制器状态无关。
internal enum BodyStage { Standing, Falling, Grounded, GettingUp, Dying }

// 保存行为提供的全身动作方向、起始姿态与逻辑时间，秒数不参与切换判断。
internal readonly struct BodyProgress
{
    internal readonly BodyStage Stage;
    internal readonly bool FaceDown, StartsLow;
    internal readonly uint Sequence;
    internal readonly float Elapsed, Duration;
    internal bool Completed => Elapsed >= Duration;

    // 观察点和死亡衔接共用最近一次实际输出，零进度与未进入倒地有区别。
    internal float? FallFraction => Stage switch
    {
        BodyStage.Falling => Elapsed / Duration,
        BodyStage.Grounded => 1f,
        BodyStage.GettingUp => 1f - Elapsed / Duration,
        _ => null
    };

    // 用角色本次动作的编号区别同方向的重复动作。
    internal BodyProgress(BodyStage stage, bool faceDown, bool startsLow, uint sequence, float elapsed, float duration)
    {
        Stage = stage;
        FaceDown = faceDown;
        StartsLow = startsLow;
        Sequence = sequence;
        Duration = duration;
        Elapsed = Mathf.Clamp(elapsed, 0f, duration);
    }

    // 持续更新动作时钟，只有动作身份变化才重新进入。
    internal bool SameAction(in BodyProgress other) =>
        Stage == other.Stage && Sequence == other.Sequence && FaceDown == other.FaceDown && StartsLow == other.StartsLow;
}
