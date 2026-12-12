// 按角色局部速度选定定向移动步态，独立维护档位与方向迟滞。
internal sealed class AimLocomotionAnimation
{
    private readonly GroundGaitSelector gait;
    private readonly CharacterMotion?[] bindings;

    // 可为定向移动指定独立标定和方向片段，缺省时沿用已有走跑资源。
    internal AimLocomotionAnimation(CharacterAnimationSet settings)
    {
        gait = new GroundGaitSelector(settings.aimLocomotion ? settings.aimLocomotion : settings);
        bindings = settings.BindAimGaits();
    }

    // 清除上一次定向移动的方向和速度档位。
    internal void Enter() => gait.Reset();

    // 定向移动时转身不触发弧步、掉头或急转保速。
    internal GroundMotion Select(MotionSnapshot motion, float targetSpeed, float dt)
    {
        var local = new MotionSnapshot(motion.SideSpeed, motion.ForwardSpeed, 0f);
        CharacterMotion target = gait.Select(local, targetSpeed, dt, 0f);
        int slot = CharacterMotionLayers.GaitIndex(target);
        return new GroundMotion((uint)slot < bindings.Length ? bindings[slot] ?? target : target);
    }
}
