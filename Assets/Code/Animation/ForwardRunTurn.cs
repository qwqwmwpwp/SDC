using System;
using UnityEngine;

// 保存裁切片段内源根骨转过四分之一、二分之一和四分之三角程的归一化时刻。
[Serializable]
public struct RunTurnTiming
{
    public Vector3 angleTimes;
    public bool exitLeft;

    // 确认三个角度采样严格位于片段首尾之间。
    public bool IsValid() => angleTimes.x > 0f && angleTimes.x < angleTimes.y &&
        angleTimes.y < angleTimes.z && angleTimes.z < 1f;

    // 由刚体已完成的角程采样制动、旋转及蹬离姿势。
    internal float TimeAt(float progress)
    {
        float quarter = Mathf.Clamp01(progress) * 4f;
        if (quarter <= 1f) return Mathf.Lerp(0f, angleTimes.x, quarter);
        if (quarter <= 2f) return Mathf.Lerp(angleTimes.x, angleTimes.y, quarter - 1f);
        if (quarter <= 3f) return Mathf.Lerp(angleTimes.y, angleTimes.z, quarter - 2f);
        return Mathf.Lerp(angleTimes.z, 1f, quarter - 3f);
    }
}

// 观察反向输入后的刚体转动，选择掉头片段并按实际转角采样。
internal sealed class ForwardRunTurn
{
    private const float EnterAngle = 150f, CancelAngle = 35f, StallSeconds = 0.35f;
    private readonly RunTurnTiming[] timings;
    private readonly float runThreshold;
    private Vector3 consumedDirection; // 同一次反向输入只触发一次。
    private Vector3 previousForward; // 非零表示已记下反向输入时的朝向。
    private int side; // 首次观察到旋转后确定片段左右。
    private float turnedDegrees, bestDegrees, stalledTime;
    private CharacterMotion variant;
    private RunTurnTiming timing;
    internal bool IsPlaying => side != 0;
    internal float NormalizedTime { get; private set; }

    // 使用与普通前跑一致的入档速度，并检查四个脚步变体。
    internal ForwardRunTurn(RunTurnTiming[] timings, CharacterAnimationSet settings)
    {
        if (timings == null || timings.Length != CharacterMotionLayers.TurnCount ||
            Array.Exists(timings, marker => !marker.IsValid()))
            throw new ArgumentException("角色缺少有效的跑步掉头标定。");
        this.timings = timings;
        runThreshold = Mathf.Lerp(settings.walk.forwardSpeed, settings.run.forwardSpeed, 0.55f);
    }

    // 记录高速直跑中的反向输入，后续帧根据刚体实际转过的方向选脚和播放。
    internal CharacterMotion? Select(CharacterIntent intent, MotionSnapshot motion, Vector3 forward,
        BaseLayerPlayback playback, float dt)
    {
        Vector3 velocity = intent.Motion.Velocity;
        Vector3 direction = Vector3.ProjectOnPlane(velocity, Vector3.up).normalized;
        bool freeRun = motion.CanStand && !motion.BlockedAtRest && !intent.IsAiming && !intent.UsesFullBody &&
            intent.Base.Action == CharacterAction.Ground && velocity.magnitude >= runThreshold;
        if (consumedDirection != Vector3.zero && (!freeRun || Vector3.Angle(consumedDirection, direction) > CancelAngle))
        {
            if (IsPlaying) playback.LeaveTurn(null);
            Reset();
        }
        if (!freeRun) return null;
        if (previousForward != Vector3.zero)
            return Advance(forward, direction, motion, playback, dt);
        if (consumedDirection != Vector3.zero || motion.ForwardSpeed < runThreshold ||
            Vector3.Angle(forward, direction) < EnterAngle)
            return null;

        Vector3 travel = forward * motion.ForwardSpeed + Vector3.Cross(Vector3.up, forward) * motion.SideSpeed;
        if (Vector3.Angle(forward, travel) > 30f || Vector3.Angle(travel, direction) < EnterAngle)
            return null;

        // 本帧快照来自旧目标，只记录起点，待刚体朝向发生变化再选择片段。
        previousForward = forward;
        consumedDirection = direction;
        return null;
    }

    // 累计刚体实际偏航，按朝向最新目标的剩余角程推进片段。
    private CharacterMotion? Advance(Vector3 forward, Vector3 direction, MotionSnapshot motion,
        BaseLayerPlayback playback, float dt)
    {
        float delta = Vector3.SignedAngle(previousForward, forward, Vector3.up);
        // 修正输入使身体反向旋转时，交还普通步态，让新方向重新匹配。
        if (IsPlaying && delta * side < -0.1f)
        {
            playback.LeaveTurn(null);
            Reset();
            return null;
        }
        if (!IsPlaying && Mathf.Abs(delta) >= 0.1f)
        {
            side = delta < 0f ? -1 : 1;
            int index = (side < 0 ? 0 : 2) + (playback.LeftSupportsAtCurrentPhase() ? 1 : 0);
            variant = (CharacterMotion)((int)CharacterMotion.RunTurnLeftLeftFoot + index);
            timing = timings[index];
        }
        if (IsPlaying)
        {
            previousForward = forward;
            turnedDegrees += side * delta;
            float remaining = Vector3.Angle(forward, direction);
            float traveled = Mathf.Max(0f, turnedDegrees);
            float progress = remaining <= 2f ? 1f : traveled / (traveled + remaining);
            if (NormalizedTime >= 1f && remaining <= 3f && motion.ForwardSpeed >= runThreshold)
            {
                playback.LeaveTurn(timing.exitLeft);
                EndObservation();
                return CharacterMotion.RunForward;
            }
            NormalizedTime = Mathf.Max(NormalizedTime, timing.TimeAt(progress));
        }

        if (turnedDegrees > bestDegrees + 0.1f)
        {
            bestDegrees = turnedDegrees;
            stalledTime = 0f;
        }
        else stalledTime += dt;
        if (stalledTime >= StallSeconds)
        {
            if (IsPlaying) playback.LeaveTurn(null);
            EndObservation();
        }
        return IsPlaying ? variant : (CharacterMotion?)null;
    }

    // 结束本次观察，保留已消费的方向以免同一输入重复触发。
    private void EndObservation()
    {
        previousForward = Vector3.zero;
        side = 0;
        turnedDegrees = bestDegrees = stalledTime = NormalizedTime = 0f;
    }

    // 清除本次观察并允许下一次反向跑动重新触发。
    internal void Reset()
    {
        consumedDirection = Vector3.zero;
        EndObservation();
    }
}
