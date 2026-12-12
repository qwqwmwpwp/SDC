using RPG4.LoadoutTemplate;
using UnityEngine;

// 汇集各管线登记的本帧输入，方向采用世界空间，移动向量长度表示输入强度。
public struct CharacterInputFrame
{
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

    // 只登记本管线负责的字段，保留其他管线已经写入的结果。
    public abstract void Collect(Vector3 characterForward, ref CharacterInputFrame frame);

    // 在最终扣弹前复核提供这条射线的输入源是否仍然有效。
    public virtual bool AllowsShotCommit => isActiveAndEnabled;
}
