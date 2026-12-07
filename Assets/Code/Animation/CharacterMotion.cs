using UnityEngine;

// 记录基础层与上身层可播放的具名动作。
public enum CharacterMotion
{
    Idle, WalkForward, WalkBackward, WalkLeft, WalkRight, WalkArcLeft, WalkArcRight,
    RunForward, RunBackward, RunLeft, RunRight, RunArcLeft, RunArcRight, Roll, Aim
}

// 统一编辑期引用检查与运行时对控制器层和状态的定位。
public static class CharacterMotionLayers
{
    public const int Base = 0, Upper = 1;
    public const int MotionCount = (int)CharacterMotion.Aim + 1;
    public const int GaitCount = (int)CharacterMotion.Roll - (int)CharacterMotion.WalkForward;
    public const string BaseName = "Base Layer", UpperName = "Upper Body";

    // 瞄准只占上身，其余动作均位于基础层。
    public static int Layer(CharacterMotion motion) => motion == CharacterMotion.Aim ? Upper : Base;

    // 判断状态是否使用公共四点步态时间轴。
    public static bool IsGait(CharacterMotion motion) =>
        (int)motion >= (int)CharacterMotion.WalkForward && (int)motion < (int)CharacterMotion.Roll;

    // 将走跑状态映射到预制体自动生成的连续步态槽。
    public static int GaitIndex(CharacterMotion motion) => (int)motion - (int)CharacterMotion.WalkForward;

    // 以完整路径定位状态，防止不同层中的同名状态被误播。
    internal static int StateHash(CharacterMotion motion) => Animator.StringToHash((Layer(motion) == Upper ? UpperName : BaseName) + "." + motion);
}
