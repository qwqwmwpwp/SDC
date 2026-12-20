using UnityEngine;

// 从上次实际求值的支撑曲线选脚。走跑和方向变化共用一个循环状态，无需手动推进相位。
internal sealed class GaitPhase
{
    private readonly float left, right;
    private readonly FootSupportChannels feet;
    private bool? lastSupport;

    // 两个接地点来自所有循环共用的导入参考。
    internal GaitPhase(float left, float right, FootSupportChannels feet)
    {
        this.left = left;
        this.right = right;
        this.feet = feet;
    }

    // 全身行为或动画器重绑时丢弃上一段运动的承重信息。
    internal void Reset() => lastSupport = null;

    // 腾空或双脚等权时保留最近一次有效支撑。
    internal void Observe()
    {
        if (feet && Mathf.Abs(feet.leftSupport - feet.rightSupport) > 0.01f)
            lastSupport = feet.leftSupport > feet.rightSupport;
    }

    // 支撑曲线不明确时按公共周期判脚，兼容混合中的目标状态。
    internal bool LeftSupports(AnimationPlayback playback)
    {
        if (feet && Mathf.Abs(feet.leftSupport - feet.rightSupport) > 0.1f)
            return feet.leftSupport > feet.rightSupport;
        var state = playback.ReadBase();
        float phase;
        if (state.Fading && state.Destination == CharacterMotion.Locomotion) phase = state.NextTime;
        else if (state.Source == CharacterMotion.Locomotion) phase = state.Time;
        else return lastSupport ?? true;
        return Mathf.Repeat(phase - left, 1f) < Mathf.Repeat(right - left, 1f);
    }

    // 掉头在片尾前开始交接，优先按当前求值的承重脚接步，腾空或等权时才取片尾标记。
    internal bool ExitSupport(bool fallback) =>
        feet && Mathf.Abs(feet.leftSupport - feet.rightSupport) > 0.1f
            ? feet.leftSupport > feet.rightSupport : fallback;

    // 正常掉头按接地脚起步，打断特殊动作时接回当前承重段中点。
    internal float Entry(bool interrupted, bool? exitLeft)
    {
        if (exitLeft.HasValue) return exitLeft.Value ? left : right;
        if (!interrupted || !lastSupport.HasValue) return left;
        float contact = lastSupport.Value ? left : right;
        float next = lastSupport.Value ? right : left;
        return Mathf.Repeat(contact + 0.5f * Mathf.Repeat(next - contact, 1f), 1f);
    }
}
