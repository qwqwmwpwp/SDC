using UnityEngine;

// 记录基础层与上身层可播放的具名动作。
public enum CharacterMotion
{
    Idle, WalkForward, WalkBackward, WalkLeft, WalkRight, WalkForwardLeft, WalkForwardRight, WalkArcLeft, WalkArcRight,
    RunForward, RunBackward, RunLeft, RunRight, RunForwardLeft, RunForwardRight, RunArcLeft, RunArcRight,
    RunStopLeftFoot, RunStopRightFoot, Aim,
    RunTurnLeftLeftFoot, RunTurnLeftRightFoot, RunTurnRightLeftFoot, RunTurnRightRightFoot,
    KnockdownBack, KnockdownFront, GetUpBack, GetUpFront,
    DeathBack, DeathFront, DeathSupine, DeathProne, RifleRaise
}

// 保存动作时长，以及倒下进入低姿或起身离开低姿的片段秒数。
[System.Serializable]
public struct InjuryMotionTiming
{
    public float duration, lowPoseTime;

    // 在角色绑定表中取出该动作的标定，纯逻辑角色使用一秒动作时钟。
    internal static InjuryMotionTiming Read(InjuryMotionTiming[] timings, CharacterMotion motion)
    {
        int index = (int)motion - (int)CharacterMotion.KnockdownBack;
        if (timings != null && (uint)index < timings.Length && timings[index].duration > 0f) return timings[index];
        return new InjuryMotionTiming { duration = 1f, lowPoseTime = 0.5f };
    }
}

// 统一编辑期引用检查与运行时对控制器层和状态的定位。
public static class CharacterMotionLayers
{
    public const int Base = 0, Upper = 1;
    public const int MotionCount = (int)CharacterMotion.RifleRaise + 1;
    public const int BodyCount = (int)CharacterMotion.DeathProne + 1 - (int)CharacterMotion.KnockdownBack;

    // 仅在全身受伤与死亡片段的连续区间内查询姿势。
    public static bool IsBodyMotion(CharacterMotion motion) =>
        (uint)((int)motion - (int)CharacterMotion.KnockdownBack) < BodyCount;
    public const int TurnCount = 4;
    public const string TurnTime = "RunTurnTime";

    // 四个掉头状态按转向侧和制动脚连续排列，旧录像的动作编号保持稳定。
    public static bool IsTurn(CharacterMotion motion) =>
        (uint)((int)motion - (int)CharacterMotion.RunTurnLeftLeftFoot) < TurnCount;
    public const int GaitCount = (int)CharacterMotion.RunArcRight - (int)CharacterMotion.WalkForward + 1;
    public const string BaseName = "Base Layer", UpperName = "Upper Body";
    public const string StopTime = "RunStopTime"; // 两段制动动作共用的归一化采样时间。

    // 停步由剩余距离和收势时间驱动。
    public static bool IsStop(CharacterMotion motion) =>
        motion == CharacterMotion.RunStopLeftFoot || motion == CharacterMotion.RunStopRightFoot;

    // 抵肩和抬枪占上身，其余动作位于基础层。
    public static int Layer(CharacterMotion motion) => motion == CharacterMotion.Aim || motion == CharacterMotion.RifleRaise ? Upper : Base;

    // 判断状态是否使用公共四点步态时间轴。
    public static bool IsGait(CharacterMotion motion) =>
        (int)motion >= (int)CharacterMotion.WalkForward && (int)motion <= (int)CharacterMotion.RunArcRight;

    // 将走跑状态映射到预制体自动生成的连续步态槽。
    public static int GaitIndex(CharacterMotion motion) => (int)motion - (int)CharacterMotion.WalkForward;

    // 以完整路径定位状态，防止不同层中的同名状态被误播。
    internal static int StateHash(CharacterMotion motion) => Animator.StringToHash((Layer(motion) == Upper ? UpperName : BaseName) + "." + motion);
}
