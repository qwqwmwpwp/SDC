using System;
using UnityEngine;

// 动作编号同时存入录像，已有编号保持不变。
public enum CharacterMotion
{
    Idle = 0, WalkForward = 1, WalkBackward = 2,
    WalkLeft = 3, WalkRight = 4, WalkForwardLeft = 5,
    WalkForwardRight = 6, WalkArcLeft = 7, WalkArcRight = 8,
    RunForward = 9, RunBackward = 10, RunLeft = 11,
    RunRight = 12, RunForwardLeft = 13, RunForwardRight = 14,
    RunArcLeft = 15, RunArcRight = 16, RunStopLeftFoot = 17,
    RunStopRightFoot = 18, Aim = 19, RunTurnLeftLeftFoot = 20,
    RunTurnLeftRightFoot = 21, RunTurnRightLeftFoot = 22, RunTurnRightRightFoot = 23,
    KnockdownBack = 24, KnockdownFront = 25, GetUpBack = 26,
    GetUpFront = 27, DeathBack = 28, DeathFront = 29,
    DeathSupine = 30, DeathProne = 31, RifleRaise = 32, Locomotion = 33,
}

// 用显式列表对应预制体的标定顺序，编辑期和运行时共用同一映射。
public static class CharacterMotionLayers
{
    public const int Base = 0, Upper = 1;
    public const string BaseName = "Base Layer", UpperName = "Upper Body";
    public const string StopTime = "RunStopTime", TurnTime = "RunTurnTime";
    public const string MoveX = "MoveX", MoveZ = "MoveZ", RunWeight = "RunWeight";
    public const string ArcWeight = "ArcWeight", GaitSpeed = "GaitSpeed";
    public static readonly int MotionCount = Enum.GetValues(typeof(CharacterMotion)).Length;

    private static readonly CharacterMotion[] Turns =
    {
        CharacterMotion.RunTurnLeftLeftFoot, CharacterMotion.RunTurnLeftRightFoot,
        CharacterMotion.RunTurnRightLeftFoot, CharacterMotion.RunTurnRightRightFoot
    };
    private static readonly CharacterMotion[] Body =
    {
        CharacterMotion.KnockdownBack, CharacterMotion.KnockdownFront,
        CharacterMotion.GetUpBack, CharacterMotion.GetUpFront
    };
    public static int TurnCount => Turns.Length;
    public static int BodyCount => Body.Length;

    // 按左右方向和承重脚选定的槽位获取掉头状态。
    internal static CharacterMotion TurnAt(int index) => Turns[index];

    // 查找掉头标定槽。
    public static int TurnIndex(CharacterMotion motion) => Array.IndexOf(Turns, motion);

    // 录像与导入器共用掉头分类。
    public static bool IsTurn(CharacterMotion motion) => TurnIndex(motion) >= 0;

    // 按共享的阶段标定读取具体全身片段。
    internal static CharacterMotion BodyAt(BodyTimingSlot slot) => Body[(int)slot];

    // 从控制器状态定位行为使用的标定槽。
    public static int BodyIndex(CharacterMotion motion) => Array.IndexOf(Body, motion);

    // 旧的单片段步态与卧地死亡编号仅供历史录像解析。
    public static bool IsRecordingOnly(CharacterMotion motion) =>
        (motion >= CharacterMotion.WalkForward && motion <= CharacterMotion.RunArcRight) ||
        motion == CharacterMotion.DeathSupine || motion == CharacterMotion.DeathProne;

    public static bool IsDeathIntro(CharacterMotion motion) =>
        motion == CharacterMotion.DeathBack || motion == CharacterMotion.DeathFront;

    public static bool Required(CharacterMotion motion) => !IsRecordingOnly(motion) &&
        !IsDeathIntro(motion) && !IsStop(motion) && !IsTurn(motion);

    // 查询是否使用击倒和起身标定。
    public static bool IsBodyMotion(CharacterMotion motion) => BodyIndex(motion) >= 0;

    // 识别使用距离采样的制动片段。
    public static bool IsStop(CharacterMotion motion) =>
        motion == CharacterMotion.RunStopLeftFoot || motion == CharacterMotion.RunStopRightFoot;

    // 抵肩和抬起占上身，其余动作位于基础层。
    public static int Layer(CharacterMotion motion) =>
        motion == CharacterMotion.Aim || motion == CharacterMotion.RifleRaise ? Upper : Base;

    // 以完整路径定位状态，防止不同层中的同名状态被误播。
    internal static int StateHash(CharacterMotion motion) =>
        Animator.StringToHash((Layer(motion) == Upper ? UpperName : BaseName) + "." + motion);
}
