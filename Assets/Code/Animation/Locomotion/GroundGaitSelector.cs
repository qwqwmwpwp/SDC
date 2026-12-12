using System;
using UnityEngine;

// 按实际位移和转向为基础动画层选择走跑动作。
internal sealed class GroundGaitSelector
{
    // 区分待机、走路和跑步三个地面档位。
    private enum GaitBand { Idle, Walk, Run }

    // 描述与走跑档位无关的八种移动方向。
    private enum GaitDirection { Forward, Backward, Left, Right, ForwardLeft, ForwardRight, ArcLeft, ArcRight }

    private const float TurnDownshiftDelay = 0.24f; // 急转时确认持续低速所需的秒数。
    private const float ArcThreshold = 0.5f;
    private readonly CharacterAnimationSet set;
    private GaitBand previousBand;
    private GaitDirection previousDirection;
    private float walkTurn, runTurn;
    private float? lowSpeedSeconds; // 首次低于跑档维持线时从零计时。

    // 检查用于走跑和方向选择的速度标尺。
    internal GroundGaitSelector(CharacterAnimationSet set)
    {
        this.set = set;
        Validate(set);
    }

    // 编辑器与运行时共同检查同一档位的速度、转速以及走跑顺序。
    internal static void Validate(CharacterAnimationSet set)
    {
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
        float x = Mathf.Abs(motion.SideSpeed), z = Mathf.Abs(motion.ForwardSpeed);
        float speed = Mathf.Sqrt(x * x + z * z);
        if (speed < (previousBand == GaitBand.Idle ? 0.1f : 0.05f))
        {
            CancelPendingDownshift();
            previousBand = GaitBand.Idle;
            previousDirection = GaitDirection.Forward;
            walkTurn = runTurn = 0f;
            return CharacterMotion.Idle;
        }
        bool backwards = motion.ForwardSpeed < 0f;
        float lateral = x / (x + z);
        float walk = Mathf.Lerp(backwards ? set.walk.backwardSpeed : set.walk.forwardSpeed, set.walk.sideSpeed, lateral);
        float run = Mathf.Lerp(backwards ? set.run.backwardSpeed : set.run.forwardSpeed, set.run.sideSpeed, lateral);
        GaitBand band = SelectRun(speed, targetSpeed, walk, run, motion.TurnRate, dt) ? GaitBand.Run : GaitBand.Walk;
        // 只有身体和路线同侧转弯的共同角速度能产生弧步权重。
        float arcRate = motion.TurnRate * motion.TravelTurnRate > 0f
            ? Mathf.Sign(motion.TurnRate) * Mathf.Min(Mathf.Abs(motion.TurnRate), Mathf.Abs(motion.TravelTurnRate)) : 0f;
        walkTurn = TurnWeight(set.walk, walkTurn, arcRate, dt, turnTime);
        runTurn = TurnWeight(set.run, runTurn, arcRate, dt, turnTime);
        float turn = band == GaitBand.Run ? runTurn : walkTurn;
        GaitDirection direction = SelectDirection(motion, lateral, turn * arcRate > 0f ? turn : 0f);

        // 档位和方向共用上一帧的历史，完成本帧两项选择后再更新。
        previousBand = band;
        previousDirection = direction;
        return MotionFor(band, direction);
    }

    // 按局部前向速度分区，后向只区分横移和后退，纯侧向直接返回横移。
    private GaitDirection SelectDirection(MotionSnapshot motion, float lateral, float turn)
    {
        GaitDirection side = motion.SideSpeed < 0f ? GaitDirection.Left : GaitDirection.Right;
        if (motion.ForwardSpeed == 0f)
            return side;

        bool wasSide = previousDirection == GaitDirection.Left || previousDirection == GaitDirection.Right;
        bool strafing = lateral > (wasSide ? 0.45f : 0.55f);
        if (motion.ForwardSpeed < 0f)
            return strafing ? side : GaitDirection.Backward;

        if (!strafing && Mathf.Abs(turn) > ArcThreshold)
            return turn < 0f ? GaitDirection.ArcLeft : GaitDirection.ArcRight;

        GaitDirection diagonal = side == GaitDirection.Left ? GaitDirection.ForwardLeft : GaitDirection.ForwardRight;
        bool sameDiagonal = previousDirection == diagonal;
        float angle = Mathf.Atan2(Mathf.Abs(motion.SideSpeed), motion.ForwardSpeed) * Mathf.Rad2Deg;
        if (angle >= (sameDiagonal ? 25f : 30f) && angle <= (sameDiagonal ? 65f : 60f))
            return diagonal;
        return strafing ? side : GaitDirection.Forward;
    }


    // 将移动档位与方向映射到控制器的具体走跑状态。
    private static CharacterMotion MotionFor(GaitBand band, GaitDirection direction)
    {
        bool run = band == GaitBand.Run;
        return direction switch
        {
            GaitDirection.Forward => run ? CharacterMotion.RunForward : CharacterMotion.WalkForward,
            GaitDirection.Backward => run ? CharacterMotion.RunBackward : CharacterMotion.WalkBackward,
            GaitDirection.Left => run ? CharacterMotion.RunLeft : CharacterMotion.WalkLeft,
            GaitDirection.Right => run ? CharacterMotion.RunRight : CharacterMotion.WalkRight,
            GaitDirection.ForwardLeft => run ? CharacterMotion.RunForwardLeft : CharacterMotion.WalkForwardLeft,
            GaitDirection.ForwardRight => run ? CharacterMotion.RunForwardRight : CharacterMotion.WalkForwardRight,
            GaitDirection.ArcLeft => run ? CharacterMotion.RunArcLeft : CharacterMotion.WalkArcLeft,
            GaitDirection.ArcRight => run ? CharacterMotion.RunArcRight : CharacterMotion.WalkArcRight,
            _ => throw new ArgumentOutOfRangeException(nameof(direction))
        };
    }

    // 走跑用独立的进出阈值；仍请求跑速的急转只在持续低速达到时限后降档。
    private bool SelectRun(float speed, float targetSpeed, float walk, float run, float turnRate, float dt)
    {
        float enterRunSpeed = Mathf.Lerp(walk, run, 0.55f);
        if (previousBand != GaitBand.Run)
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

    // 切换移动模式或交接掉头时重设档位、方向和弧线历史。
    internal void Reset(bool running = false)
    {
        previousBand = running ? GaitBand.Run : GaitBand.Idle;
        previousDirection = GaitDirection.Forward;
        walkTurn = runTurn = 0f;
        CancelPendingDownshift();
    }

    // 结束本次连续低速计时，避免下一次急转继承旧进度。
    private void CancelPendingDownshift() => lowSpeedSeconds = null;

    // 在原有转向标定下平滑跟踪实际角速度。
    private static float TurnWeight(CharacterAnimationSet.DirectionalGaits gait, float current, float rate, float dt, float turnTime)
    {
        float target = Mathf.Clamp(rate / (rate < 0f ? gait.leftTurnRate : gait.rightTurnRate), -1f, 1f);
        return turnTime <= 0f ? target : Mathf.MoveTowards(current, target, dt / turnTime);
    }
}
