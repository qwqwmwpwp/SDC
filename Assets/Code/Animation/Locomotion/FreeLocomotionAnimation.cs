// 独立维护自由地面移动的普通步态、制动和反向转身历史。
internal sealed class FreeLocomotionAnimation
{
    private readonly GroundGaitSelector gait;
    private readonly ForwardRunStop stop;
    private readonly ForwardRunTurn turn;

    // 绑定当前角色自由移动专用的距离和转角标定。
    internal FreeLocomotionAnimation(CharacterAnimationSet settings, RunStopTiming[] stops, RunTurnTiming[] turns)
    {
        gait = new GroundGaitSelector(settings);
        stop = new ForwardRunStop(stops);
        turn = new ForwardRunTurn(turns, settings);
    }

    // 重新进入自由移动时不继承离开前的松键沿、已消费方向和低速计时。
    internal void Enter()
    {
        gait.Reset();
        stop.Reset();
        turn.Reset();
    }

    // 只有等待制动切入、松键或刚体刚开始旋转的帧需要读取支撑相位。
    internal bool NeedsFoot(bool moving) => turn.AwaitingRotation || stop.Waiting || (!moving && stop.HadInput);

    // 掉头优先占用地面表现，其余帧由当前步态和松键制动共同确定片段。
    internal GroundMotion Select(in GaitObservation observation, in AnimationFrame frame)
    {
        bool wasTurning = turn.IsPlaying;
        CharacterMotion? special = turn.Select(frame.Velocity, frame.Motion, frame.Forward, observation.LeftSupports, frame.Delta);
        if (wasTurning != turn.IsPlaying)
            gait.Reset(special == CharacterMotion.RunForward);
        if (special.HasValue)
        {
            bool? exit = wasTurning && !turn.IsPlaying ? turn.ExitLeft : (bool?)null;
            return new GroundMotion(special.Value, turn.NormalizedTime, exit);
        }

        CharacterMotion ordinary = gait.Select(frame.Motion, frame.Speed, frame.Delta, frame.TurnTime);
        CharacterMotion target = stop.Select(observation.Previous, observation.LeftSupports, ordinary, frame.Motion,
            frame.Speed > 0f, frame.Resistance, frame.Delta);
        return new GroundMotion(target, stop.NormalizedTime);
    }
}
