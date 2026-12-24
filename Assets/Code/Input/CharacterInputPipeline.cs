using System.Collections.Generic;
using RPG4.LoadoutTemplate;
using UnityEngine;

// 战场只交付出生时已知的身份和场景引用。输入源自行决定是否参与当前角色的采集。
internal readonly struct CharacterInputSetup
{
    internal readonly bool Local, AllowsAI;
    internal readonly ShoulderCameraRig Camera;
    internal readonly IReadOnlyList<Player> Actors;
    internal readonly Transform[] PatrolPoints;

    internal CharacterInputSetup(bool local, bool allowsAI, ShoulderCameraRig camera, IReadOnlyList<Player> actors,
        Transform[] patrolPoints)
    {
        Local = local;
        AllowsAI = allowsAI;
        Camera = camera;
        Actors = actors;
        PatrolPoints = patrolPoints;
    }
}

// 点射可以跨帧等待抵肩。视线可由其他管线提供，但不能替已撤销的扳机授权。
internal readonly struct ShotTrigger
{
    private readonly CharacterInputPipeline source;
    private readonly uint version;

    internal ShotTrigger(CharacterInputPipeline source, uint version)
    {
        this.source = source;
        this.version = version;
    }

    internal bool AllowsCommit(uint current, CharacterInputPipeline observer) =>
        current == version && source && source.isActiveAndEnabled &&
        (source == observer || source.AllowsShotCommit) && observer.AllowsShotCommit;
}

// 汇集各管线登记的本帧输入，方向采用世界空间，移动向量长度表示输入强度。
public struct CharacterInputFrame
{
    internal ShotTrigger Trigger;
    public Vector3 MoveDirection;
    public Vector3 ViewForward; // 观察方向在水平面上的单位向量，用于角色转身。
    public LoadoutSlotId? Selection; // 选槽请求随下一轮计划交付。
    public bool HasLocalControl; // 本帧有本机操作者登记输入。
    public bool WantsWalk;
    public bool WantsAim;
    public bool FirePressed;
    public bool FireHeld;
    public bool WithdrawFire; // 撤回尚未提交的扳机请求，换弹与举枪仍可继续。
    public bool ReloadPressed;
    public bool WeaponInputBlocked; // 输入源占用武器控制，保留原始扳机以识别松开。
}

// 将一种外部输入转换为角色操作意愿。
public abstract class CharacterInputPipeline : MonoBehaviour
{
    internal ViewIntent View { get; set; }
    internal virtual bool Bind(in CharacterInputSetup setup) => true;

    // 只登记本管线负责的字段，保留其他管线已经写入的结果。
    public abstract void Collect(Vector3 characterForward, ref CharacterInputFrame frame);

    // 扣弹前分别复核扳机与视线来源，同一管线只查询一次。
    public virtual bool AllowsShotCommit => isActiveAndEnabled;
}
