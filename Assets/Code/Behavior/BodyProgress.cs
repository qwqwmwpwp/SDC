using UnityEngine;

// 主机交付局部反应，观察端直接采用同一份强度和方向。
internal readonly struct ReactionDemand
{
    // 独立于硬直和击倒门槛。开方让轻伤也能看出动作，达到标尺后不再增加幅度。
    private const float FullReactionDamage = 30f;
    internal readonly HitRegion Region;
    internal readonly Vector3 Direction;
    internal readonly float Lateral;
    internal readonly float Strength;

    internal ReactionDemand(HitRegion region, Vector3 direction, float lateral, float strength)
    {
        Region = region;
        Direction = direction;
        Lateral = lateral;
        Strength = Mathf.Clamp01(strength);
    }

    internal ReactionDemand(in InjuryImpact impact)
        : this(impact.Region, impact.ReactionDirection, impact.Lateral, Mathf.Sqrt(impact.Damage / FullReactionDamage)) { }
}

// 全身动作的逻辑阶段，与具体的控制器状态无关。
internal enum BodyStage { Standing, Falling, Grounded, GettingUp }

// 保存击倒与起身的方向和逻辑时间，秒数不参与切换判断。
internal readonly struct BodyProgress
{
    internal readonly BodyStage Stage;
    internal readonly bool FaceDown;
    internal readonly uint Sequence;
    internal readonly float Elapsed, Duration;

    // 观察点使用最近一次实际输出，零进度与未进入倒地有区别。
    internal float? FallFraction => Stage switch
    {
        BodyStage.Falling => Elapsed / Duration,
        BodyStage.Grounded => 1f,
        BodyStage.GettingUp => 1f - Elapsed / Duration,
        _ => null
    };

    // 用角色本次动作的编号区别同方向的重复动作。
    internal BodyProgress(BodyStage stage, bool faceDown, uint sequence, float elapsed, float duration)
    {
        Stage = stage;
        FaceDown = faceDown;
        Sequence = sequence;
        Duration = duration;
        Elapsed = Mathf.Clamp(elapsed, 0f, duration);
    }
}
