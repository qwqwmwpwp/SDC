using UnityEngine;

// 用上一帧实际支撑和主动作的脚部轨迹匹配交接点。仅切换时比较候选，循环不逐帧寻址。
internal sealed class GaitPhase
{
    private readonly float left, right;
    private readonly FootSupportChannels feet;
    private readonly CharacterAnimationSet settings;
    private readonly AnimationPlayback playback;
    private Vector2 support, trend;
    private bool observed, leftStance;
    private float previousDelta;

    internal GaitPhase(float left, float right, FootSupportChannels feet, CharacterAnimationSet settings, AnimationPlayback playback)
    {
        this.left = left;
        this.right = right;
        this.feet = feet;
        this.settings = settings;
        this.playback = playback;
        Reset();
    }

    internal void Reset()
    {
        observed = false;
        leftStance = true;
        support = trend = default;
    }

    internal void Observe(float delta)
    {
        if (!feet) return;
        var current = new Vector2(feet.leftSupport, feet.rightSupport);
        // Update 读到的是上次 Animator 求值后的支撑。按那一帧的间隔换算成每秒变化量。
        trend = observed && previousDelta > 0f ? (current - support) / previousDelta : Vector2.zero;
        previousDelta = delta;
        support = current;
        observed = true;
        if (Mathf.Abs(support.x - support.y) > 0.1f) leftStance = support.x > support.y;
    }

    // xy 为左右支撑，zw 为双脚的相对前后和横向位置。比较运动方向而非不同帧率下的速度值。
    internal readonly struct Match
    {
        private readonly Vector4 pose, change;
        private readonly bool hasTrack;
        internal readonly bool Left;

        internal Match(Vector4[] track, float time, bool leftSupport, Vector2? actual, Vector2 trend)
        {
            Left = leftSupport;
            hasTrack = track != null;
            pose = hasTrack ? Sample(track, time) : new Vector4(Left ? 1f : 0f, Left ? 0f : 1f, 0f, 0f);
            change = hasTrack ? Slope(track, time) : Vector4.zero;
            if (actual.HasValue)
            {
                pose.x = actual.Value.x;
                pose.y = actual.Value.y;
            }
            change.x = Direction(trend.x, change.x);
            change.y = Direction(trend.y, change.y);
        }

        // 实测变化小于每秒 0.6 时沿用标定趋势，方向加罚只比较符号。
        private static float Direction(float rate, float slope) =>
            Mathf.Abs(rate) > 0.6f ? Mathf.Sign(rate) : Mathf.Abs(slope) > 0.01f ? Mathf.Sign(slope) : 0f;

        private static Vector4 Sample(Vector4[] track, float t)
        {
            float index = Mathf.Clamp01(t) * (track.Length - 1);
            int a = Mathf.Min(track.Length - 2, (int)index);
            return Vector4.Lerp(track[a], track[a + 1], index - a);
        }

        private static Vector4 Slope(Vector4[] track, float t)
        {
            float step = 1f / (track.Length - 1);
            return Sample(track, t + step) - Sample(track, t - step);
        }

        // 对撞脚、落地方向反转加罚；双支撑或腾空时以两脚相对位置打破平局。
        internal float Cost(Vector4[] track, float time)
        {
            var delta = Sample(track, time) - pose;
            var slope = Slope(track, time);
            float score = delta.x * delta.x + delta.y * delta.y;
            if (change.x * slope.x < -0.01f) score += 0.35f;
            if (change.y * slope.y < -0.01f) score += 0.35f;
            if (hasTrack)
            {
                score += 2f * (delta.z * delta.z + delta.w * delta.w);
                if (change.z * slope.z + change.w * slope.w < -0.0001f) score += 0.25f;
            }
            return score;
        }
    }

    // 没有对应状态时跳过候选。仅缺轨迹时仍可按支撑脚选片。
    internal bool CanPlay(CharacterMotion motion, out Vector4[] track)
    {
        track = settings.FootTrack(motion);
        return playback.Available(motion);
    }

    internal Match Capture(in MovementPose previous)
    {
        var action = previous.Turn.Weight > previous.Stop.Weight ? previous.Turn : previous.Stop;
        var motion = action.Weight > 0f ? action.Motion : CharacterMotion.Idle;
        float time = action.Weight > 0f ? action.Time : 0f;
        if (previous.GaitWeight > 0f && previous.GaitWeight >= action.Weight)
        {
            motion = previous.Gait.Representative;
            time = playback.GaitPhase;
            if (!observed || Mathf.Abs(support.x - support.y) < 0.1f)
                leftStance = Mathf.Repeat(time - left, 1f) < Mathf.Repeat(right - left, 1f);
        }
        return new Match(settings.FootTrack(motion), time, leftStance, observed ? support : (Vector2?)null, trend);
    }

    // 只在步态重新显露或起步时定位一次。特殊动作交接匹配整圈，静止起步优先接地点。
    internal float Entry(in MovementPose previous, in GaitBlend next)
    {
        float contact = leftStance ? left : right;
        if (previous.Stop.Weight + previous.Turn.Weight <= 0f) return contact;
        var track = settings.FootTrack(next.Representative);
        if (track == null) return contact;
        var match = Capture(previous);
        float best = float.PositiveInfinity, entry = contact;
        for (int i = 0; i < track.Length - 1; i++)
        {
            float t = (float)i / (track.Length - 1);
            float score = match.Cost(track, t);
            if (score >= best) continue;
            best = score;
            entry = t;
        }
        return entry;
    }
}
