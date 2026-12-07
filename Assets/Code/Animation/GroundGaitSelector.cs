using System;
using UnityEngine;

// 按实际位移和转向为基础动画层选择走跑动作。
internal sealed class GroundGaitSelector
{
    private const float TurnDownshiftDelay = 0.24f; // 急转时确认持续低速所需的秒数。
    private readonly CharacterAnimationSet set;
    private CharacterMotion selected;
    private float walkTurn, runTurn;
    private float? lowSpeedSeconds; // 首次低于跑档维持线时从零计时。

    // 检查用于走跑和方向选择的速度标尺。
    internal GroundGaitSelector(CharacterAnimationSet set)
    {
        this.set = set;
        ValidateSpeeds(set.walk);
        ValidateSpeeds(set.run);
        if (set.run.forwardSpeed <= set.walk.forwardSpeed || set.run.backwardSpeed <= set.walk.backwardSpeed ||
            set.run.sideSpeed <= set.walk.sideSpeed)
            throw new ArgumentException("同一方向的跑步标定速度必须大于走路。");
    }

    // 方向速度和转速用作权重标尺，必须为正数。
    private static void ValidateSpeeds(CharacterAnimationSet.DirectionalGaits group)
    {
        if (group == null || group.forwardSpeed <= 0 || group.backwardSpeed <= 0 || group.sideSpeed <= 0 ||
            group.leftTurnRate <= 0 || group.rightTurnRate <= 0)
            throw new ArgumentException("步态的速度和转速标定必须为正数。");
    }

    // 按实际运动选择方向和步态，行为目标速度用于识别急转时的持续跑动意图。
    internal CharacterMotion Select(MotionSnapshot motion, float targetSpeed, float dt, float turnTime)
    {
        walkTurn = TurnWeight(set.walk, walkTurn, motion.TurnRate, dt, turnTime);
        runTurn = TurnWeight(set.run, runTurn, motion.TurnRate, dt, turnTime);
        float x = Mathf.Abs(motion.SideSpeed), z = Mathf.Abs(motion.ForwardSpeed);
        float speed = Mathf.Sqrt(x * x + z * z);
        if (speed < (selected == CharacterMotion.Idle ? 0.1f : 0.05f))
        {
            CancelPendingDownshift();
            return selected = CharacterMotion.Idle;
        }
        bool backwards = motion.ForwardSpeed < 0f;
        float lateral = x / (x + z);
        float walk = Mathf.Lerp(backwards ? set.walk.backwardSpeed : set.walk.forwardSpeed, set.walk.sideSpeed, lateral);
        float run = Mathf.Lerp(backwards ? set.run.backwardSpeed : set.run.forwardSpeed, set.run.sideSpeed, lateral);
        bool running = SelectRun(speed, targetSpeed, walk, run, motion.TurnRate, dt);
        bool wasSide = selected == CharacterMotion.WalkLeft || selected == CharacterMotion.WalkRight ||
            selected == CharacterMotion.RunLeft || selected == CharacterMotion.RunRight;
        if (lateral > (wasSide ? 0.45f : 0.55f))
            return selected = motion.SideSpeed < 0f
                ? (running ? CharacterMotion.RunLeft : CharacterMotion.WalkLeft)
                : (running ? CharacterMotion.RunRight : CharacterMotion.WalkRight);
        if (backwards)
            return selected = running ? CharacterMotion.RunBackward : CharacterMotion.WalkBackward;
        float turn = running ? runTurn : walkTurn;
        if (Mathf.Abs(turn) > 0.5f)
            return selected = turn < 0f
                ? (running ? CharacterMotion.RunArcLeft : CharacterMotion.WalkArcLeft)
                : (running ? CharacterMotion.RunArcRight : CharacterMotion.WalkArcRight);
        return selected = running ? CharacterMotion.RunForward : CharacterMotion.WalkForward;
    }

    // 走跑用独立的进出阈值；仍请求跑速的急转只在持续低速达到时限后降档。
    private bool SelectRun(float speed, float targetSpeed, float walk, float run, float turnRate, float dt)
    {
        float enterRunSpeed = Mathf.Lerp(walk, run, 0.55f);
        bool wasRunning = (int)selected >= (int)CharacterMotion.RunForward;
        if (!wasRunning)
            return speed >= enterRunSpeed;

        bool maintainsRun = speed >= Mathf.Lerp(walk, run, 0.45f);
        if (maintainsRun || targetSpeed < enterRunSpeed)
        {
            CancelPendingDownshift();
            return maintainsRun;
        }

        // 用实际转速与同侧跑步转速标定识别急转；已经开始的计时允许跨过转正时刻。
        if (!lowSpeedSeconds.HasValue)
        {
            float sharpTurnRate = turnRate < 0f ? set.run.leftTurnRate : set.run.rightTurnRate;
            if (Mathf.Abs(turnRate) < sharpTurnRate)
                return false;
            lowSpeedSeconds = 0f;
        }
        else
            lowSpeedSeconds += dt;

        if (lowSpeedSeconds < TurnDownshiftDelay)
            return true;
        CancelPendingDownshift();
        return false;
    }

    // 结束本次连续低速计时，避免下一次急转继承旧进度。
    internal void CancelPendingDownshift() => lowSpeedSeconds = null;

    // 在原有转向标定下平滑跟踪实际角速度。
    private static float TurnWeight(CharacterAnimationSet.DirectionalGaits gait, float current, float rate, float dt, float turnTime)
    {
        float target = Mathf.Clamp(rate / (rate < 0f ? gait.leftTurnRate : gait.rightTurnRate), -1f, 1f);
        return turnTime <= 0f ? target : Mathf.MoveTowards(current, target, dt / turnTime);
    }
}
