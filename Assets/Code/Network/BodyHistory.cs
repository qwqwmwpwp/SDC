using UnityEngine;

// 射手看到的是两个已收端点的插值。主机发出过的中间包可能未送达，不能直接按动画时间猜测这条线。
internal sealed class BodyHistory
{
    private struct Entry
    {
        internal uint Epoch, Sequence, Revision;
        internal double Stamp, MotionTime;
        internal Vector3 Feet;
        internal float Yaw, Speed;
        internal BodyProgress Progress;
        internal bool Dead;

        // 出生包可能复用先前核准的序号。仅本席从发出这条基线开始计时，不改其他人的历史。
        internal readonly bool InWindow(in ObservationWindow window)
        {
            if (Stamp >= window.End) return false;
            if (Epoch == window.Epoch && Sequence == window.Sequence) return true;
            return Stamp >= window.Start && (Epoch == window.Epoch
                ? MotionSync.Newer(Sequence, window.Sequence) : MotionSync.Newer(Epoch, window.Epoch));
        }

        internal readonly bool Connects(in Entry next) => Epoch == next.Epoch &&
            MotionSync.CanBlend(next.MotionTime - MotionTime, Revision == next.Revision,
                next.Feet - Feet, Speed, next.Speed);

        // 位姿按实际收包端点插值。击倒/起身则从可靠的阶段起点继续推进，两者不共用播放进度。
        internal readonly BodyProgress At(double time) =>
            new BodyProgress(Progress.Stage, Progress.FaceDown, Progress.Sequence,
                Progress.Elapsed + (float)(time - Stamp), Progress.Duration);
    }

    // 覆盖最大回查期、静止心跳和前一端点。击倒交接后仍保留旧样本，但不跨控制期混合。
    private readonly Entry[] entries = new Entry[40];
    private int newest, count, resting;
    private MotionState lastMotion;

    internal void Record(in MotionState state, Player player)
    {
        ref readonly var previous = ref entries[newest];
        if (count > 0 && previous.Epoch == state.Epoch && previous.Sequence == state.Sequence)
        {
            if (player.Staggered) resting = 0;
            return;
        }
        var entry = new Entry
        {
            Epoch = state.Epoch, Sequence = state.Sequence, Revision = state.Revision,
            Stamp = Time.unscaledTimeAsDouble, MotionTime = state.Time, Feet = state.Position,
            Yaw = state.Yaw, Speed = state.Velocity.magnitude, Progress = player.BodyProgress, Dead = player.IsDead
        };

        // 只统计至今连续静止的尾段，转身、离开再回原地、起身或纠偏都会中断宽限。
        if (entry.Dead || player.Staggered || state.Velocity.sqrMagnitude >= .001f ||
            state.Target.sqrMagnitude >= .001f || Mathf.Abs(state.TurnRate) >= .1f || state.Phase is > 0f and < 1f ||
            entry.Progress.Stage is BodyStage.Falling or BodyStage.GettingUp)
            resting = 0;
        else if (resting > 0 && previous.Connects(entry) && entry.Stamp - previous.Stamp <= MotionSync.ShotHistoryWindow &&
            previous.Progress.Stage == entry.Progress.Stage && previous.Progress.Sequence == entry.Progress.Sequence &&
            previous.Progress.FaceDown == entry.Progress.FaceDown && previous.Yaw == entry.Yaw &&
            MotionSync.SameRest(lastMotion, state))
            resting = Mathf.Min(resting + 1, entries.Length);
        else resting = 1;

        lastMotion = state;
        if (count > 0) newest = (newest + 1) % entries.Length;
        if (count < entries.Length) count++;
        entries[newest] = entry;
    }

    internal bool TrySeen(in CombatContact hit, double maxAge, double actionTime, in ObservationWindow window,
        out CombatPose body)
    {
        body = default;
        if (!(hit.Fraction >= 0f && hit.Fraction <= 1f)) return false;
        // Mirror 的观察时钟可能稍早于刚收到的出生包。只允许本次首端点对齐到起点，
        // 不提前引入其他挡弹者，也不延长已结束订阅的有效期。
        if (actionTime < window.Start && double.IsPositiveInfinity(window.End) &&
            window.Start - actionTime <= MotionSync.ObserverDelay && hit.MotionEpoch == window.Epoch &&
            hit.First == window.Sequence && hit.Last == window.Sequence)
            actionTime = window.Start;
        if (!window.Contains(actionTime)) return false;
        int last = -1, phase = -1;
        for (int i = 0; i < count; i++)
        {
            int index = (newest - i + entries.Length) % entries.Length;
            ref readonly var from = ref entries[index];
            if (from.Epoch != hit.MotionEpoch || from.Dead || !from.InWindow(window)) continue;
            if (phase < 0 && from.Stamp <= actionTime) phase = index;
            if (from.Sequence == hit.Last) last = index;
            if (from.Sequence != hit.First || last < 0) continue;
            ref readonly var to = ref entries[last];
            if (!from.Connects(to)) return false;
            double start = System.Math.Max(window.Start, from.Stamp);
            double end = System.Math.Max(window.Start, to.Stamp);
            bool idle = i < resting;
            double stamp = idle ? end : start + (end - start) * hit.Fraction;
            if (Time.unscaledTimeAsDouble - stamp > maxAge + (idle ? MotionSync.IdleInterval : 0d)) return false;
            var posture = phase < 0 ? from.Progress : entries[phase].At(actionTime);
            body = new CombatPose(Vector3.Lerp(from.Feet, to.Feet, hit.Fraction),
                Mathf.LerpAngle(from.Yaw, to.Yaw, hit.Fraction), posture);
            return true;
        }
        return false;
    }

    // 挡弹者共用整发观察时刻。断流或控制权切换时最多短暂停留，绝不跨缺口补出一条路线。
    internal bool TryAt(double stamp, in ObservationWindow window, out CombatPose body)
    {
        body = default;
        stamp = System.Math.Max(window.Start, stamp);
        if (!window.Contains(stamp)) return false;
        int after = -1;
        for (int i = 0; i < count; i++)
        {
            int index = (newest - i + entries.Length) % entries.Length;
            ref readonly var before = ref entries[index];
            if (!before.InWindow(window)) continue;
            if (before.Stamp > stamp)
            {
                after = index;
                continue;
            }
            double start = System.Math.Max(window.Start, before.Stamp);
            if (before.Dead || stamp - start > MotionSync.ShotHistoryWindow) return false;
            ref readonly var next = ref entries[after < 0 ? index : after];
            float t = after >= 0 && next.Stamp - start <= MotionSync.ShotHistoryWindow && before.Connects(next)
                ? (float)((stamp - start) / (next.Stamp - start)) : 0f;
            body = new CombatPose(Vector3.Lerp(before.Feet, next.Feet, t),
                Mathf.LerpAngle(before.Yaw, next.Yaw, t), before.At(stamp));
            return true;
        }
        return false;
    }
}
