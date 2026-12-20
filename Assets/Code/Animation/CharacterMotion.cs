using System;
using UnityEngine;

// 动作编号用于索引共享脚步数据，保留已有资源槽位。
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
    public const int Base = 0, Gait = 1, Stop = 2, Turn = 3, Upper = 4, Count = 5;
    public const string BaseName = "Base Layer", UpperName = "Upper Body";
    public const string StopTime = "RunStopTime", TurnTime = "RunTurnTime";
    public const string MoveX = "MoveX", MoveZ = "MoveZ", RunWeight = "RunWeight";
    public const string ArcWeight = "ArcWeight", GaitSpeed = "GaitSpeed";
    public static readonly int MotionCount = Enum.GetValues(typeof(CharacterMotion)).Length;

    // 顺序即控制器从下到上的覆盖顺序，默认只显示基础层。
    private static readonly (string name, CharacterMotion initial)[] Layers =
    {
        (BaseName, CharacterMotion.Idle),
        ("Gait", CharacterMotion.Locomotion),
        ("Stop", CharacterMotion.RunStopLeftFoot),
        ("Turn", CharacterMotion.RunTurnLeftLeftFoot),
        (UpperName, CharacterMotion.Aim)
    };
    public static string Name(int layer) => Layers[layer].name;
    public static CharacterMotion Default(int layer) => Layers[layer].initial;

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

    // 运行时与导入器共用掉头分类。
    public static bool IsTurn(CharacterMotion motion) => TurnIndex(motion) >= 0;

    // 按共享的阶段标定读取具体全身片段。
    internal static CharacterMotion BodyAt(BodyTimingSlot slot) => Body[(int)slot];

    // 从控制器状态定位行为使用的标定槽。
    public static int BodyIndex(CharacterMotion motion) => Array.IndexOf(Body, motion);

    // 混合树子片段和保留槽位不单独对应 Animator 状态。
    public static bool IsNonState(CharacterMotion motion) =>
        (motion >= CharacterMotion.WalkForward && motion <= CharacterMotion.RunArcRight) ||
        motion == CharacterMotion.DeathSupine || motion == CharacterMotion.DeathProne;

    public static bool IsDeathIntro(CharacterMotion motion) =>
        motion == CharacterMotion.DeathBack || motion == CharacterMotion.DeathFront;

    public static bool Required(CharacterMotion motion) => !IsNonState(motion) &&
        !IsDeathIntro(motion) && !IsStop(motion) && !IsTurn(motion);

    // 查询是否使用击倒和起身标定。
    public static bool IsBodyMotion(CharacterMotion motion) => BodyIndex(motion) >= 0;

    // 识别使用距离采样的制动片段。
    public static bool IsStop(CharacterMotion motion) =>
        motion == CharacterMotion.RunStopLeftFoot || motion == CharacterMotion.RunStopRightFoot;

    // 循环、跑停和掉头各自推进，待机和非移动全身动作共用基础层。
    public static int Layer(CharacterMotion motion)
    {
        if (motion == CharacterMotion.Locomotion) return Gait;
        if (IsStop(motion)) return Stop;
        if (IsTurn(motion)) return Turn;
        if (motion == CharacterMotion.Aim || motion == CharacterMotion.RifleRaise) return Upper;
        return Base;
    }

    // 播放、预览和绑定检查共用完整状态路径。
    public static int StateHash(CharacterMotion motion) =>
        Animator.StringToHash(Name(Layer(motion)) + "." + motion);
}
