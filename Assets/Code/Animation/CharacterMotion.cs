using System;
using UnityEngine;

// 顺序同时用作共享脚步轨迹的索引，调整顺序时需同步迁移轨迹。
public enum CharacterMotion
{
    Idle,
    WalkForward, WalkBackward, WalkLeft, WalkRight, WalkForwardLeft, WalkForwardRight,
    RunForward, RunBackward, RunLeft, RunRight, RunForwardLeft, RunForwardRight,
    RunArcLeft, RunArcRight, RunStopLeftFoot, RunStopRightFoot, Aim,
    RunTurnLeftLeftFoot, RunTurnLeftRightFoot, RunTurnRightLeftFoot, RunTurnRightRightFoot,
    KnockdownBack, KnockdownFront, GetUpBack, GetUpFront, DeathBack, DeathFront,
    RifleRaise, Locomotion
}

// 用显式列表对应预制体的标定顺序，编辑期和运行时共用同一映射。
public static class CharacterMotionLayers
{
    public const int Base = 0, Gait = 1, Stop = 2, Turn = 3, Upper = 4, Count = 5;
    public const string StopTime = "RunStopTime", TurnTime = "RunTurnTime";
    public const string MoveX = "MoveX", MoveZ = "MoveZ", RunWeight = "RunWeight";
    public const string ArcWeight = "ArcWeight", GaitSpeed = "GaitSpeed";
    public static readonly int MotionCount = Enum.GetValues(typeof(CharacterMotion)).Length;

    // 顺序即控制器从下到上的覆盖顺序，默认只显示基础层。
    private static readonly (string name, CharacterMotion initial)[] Layers =
    {
        ("Base Layer", CharacterMotion.Idle),
        ("Gait", CharacterMotion.Locomotion),
        ("Stop", CharacterMotion.RunStopLeftFoot),
        ("Turn", CharacterMotion.RunTurnLeftLeftFoot),
        ("Upper Body", CharacterMotion.Aim)
    };
    public static string Name(int layer) => Layers[layer].name;
    public static CharacterMotion Default(int layer) => Layers[layer].initial;

    private static readonly CharacterMotion[] Stops =
    {
        CharacterMotion.RunStopLeftFoot, CharacterMotion.RunStopRightFoot
    };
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
    public static int StopCount => Stops.Length;
    public static int TurnCount => Turns.Length;
    public static int BodyCount => Body.Length;

    // 跑停片段与标定按相同的左右脚顺序读写，缺片时保留对应空槽。
    internal static CharacterMotion StopAt(int index) => Stops[index];
    public static int StopIndex(CharacterMotion motion) => Array.IndexOf(Stops, motion);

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

    // 混合树子片段不单独对应 Animator 状态。
    public static bool IsNonState(CharacterMotion motion) =>
        motion >= CharacterMotion.WalkForward && motion <= CharacterMotion.RunArcRight;

    public static bool IsDeathIntro(CharacterMotion motion) =>
        motion == CharacterMotion.DeathBack || motion == CharacterMotion.DeathFront;

    public static bool Required(CharacterMotion motion) => !IsNonState(motion) &&
        !IsDeathIntro(motion) && !IsStop(motion) && !IsTurn(motion);

    // 查询是否使用击倒和起身标定。
    public static bool IsBodyMotion(CharacterMotion motion) => BodyIndex(motion) >= 0;

    // 识别使用距离采样的制动片段。
    public static bool IsStop(CharacterMotion motion) => StopIndex(motion) >= 0;

    // 循环、跑停和掉头各自推进，待机和非移动全身动作共用基础层。
    public static int Layer(CharacterMotion motion)
    {
        if (motion == CharacterMotion.Locomotion) return Gait;
        if (motion == CharacterMotion.Aim || motion == CharacterMotion.RifleRaise) return Upper;
        if (IsStop(motion)) return Stop;
        if (IsTurn(motion)) return Turn;
        return Base;
    }

    // 以完整层路径区分同名状态。
    internal static int StateHash(CharacterMotion motion) =>
        Animator.StringToHash(Name(Layer(motion)) + "." + motion);
}
