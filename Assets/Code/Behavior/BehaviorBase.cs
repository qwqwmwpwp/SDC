using System;

// 标记一个行为一次接管的全部身体部位。
[Flags]
public enum BehaviorParts
{
    UpperBody = 1,
    LowerBody = 2,
    FullBody = UpperBody | LowerBody
}

// 记录申请接管的行为，默认值表示询问当前行为是否自然结束。
public readonly struct BehaviorExitRequest
{
    public BehaviorBase RequestingBehavior { get; }
    public bool IsInterruption => RequestingBehavior != null;

    // 为本次打断记录申请者，供当前行为决定是否让位。
    internal BehaviorExitRequest(BehaviorBase requestingBehavior)
    {
        RequestingBehavior = requestingBehavior;
    }
}

// 保存一次申请的行为身份和部位；同一份获批申请随槽位交给进入回调。
public class BehaviorRequest
{
    public BehaviorBase Behavior { get; }
    public BehaviorParts Parts { get; }
    public virtual bool IsValid => true;

    // 固定本次接管的槽位，使后续输入无法改写审批范围。
    protected internal BehaviorRequest(BehaviorBase behavior, BehaviorParts parts)
    {
        if (parts == 0 || (parts & ~BehaviorParts.FullBody) != 0)
            throw new ArgumentOutOfRangeException(nameof(parts));
        Behavior = behavior;
        Parts = parts;
    }
}

// 定义角色行为的只读申请、姿态输出和运行生命周期。
public abstract class BehaviorBase
{
    public virtual MotionTarget Motion => default;
    public virtual ActionIntent Animation => default;
    public virtual bool AllowsFacingOverride => false;
    public virtual bool UsesAimPose => false;
    public virtual UnityEngine.Vector3 FacingOverride => UnityEngine.Vector3.zero;

    // 只读描述这次动作需要的槽位，当前没有请求时返回空。
    public abstract BehaviorRequest Request();

    // 当前行为需要另行审批新的占用或动作时提供替代申请。
    public virtual BehaviorRequest RequestReplacement() => null;

    // 只读判断此行为是否已自然结束，或是否接受指定行为的打断。
    public abstract bool CanExit(BehaviorExitRequest request);

    // 取得所需槽位后初始化本次运行。
    public abstract void Enter(BehaviorRequest approved);

    // 推进当前行为一帧。
    public abstract void Update();

    // 释放本次运行持有的状态。
    public abstract void End();
}

// 为移动、待机等固定占用的普通行为复用申请，保留原有条件判断。
public abstract class FixedPartsBehavior : BehaviorBase
{
    private readonly BehaviorRequest request;

    // 建立该行为各次进入共用的槽位说明。
    protected FixedPartsBehavior(BehaviorParts parts) => request = new BehaviorRequest(this, parts);

    // 固定行为满足进入条件时请求其预定槽位。
    public sealed override BehaviorRequest Request() => CanEnter() ? request : null;

    // 只读判断当前输入是否具备进入条件。
    public abstract bool CanEnter();
}
