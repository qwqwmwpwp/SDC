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

// 定义角色行为的占用部位、进出条件和运行生命周期。
public abstract class BehaviorBase
{
    public BehaviorParts Parts { get; }
    public virtual MotionTarget Motion => default;
    public virtual ActionIntent Animation => default;
    public virtual bool AllowsFacingOverride => false;
    public virtual UnityEngine.Vector3 FacingOverride => UnityEngine.Vector3.zero;

    // 固定该行为每次运行需要接管的部位。
    protected BehaviorBase(BehaviorParts parts)
    {
        if (parts == 0 || (parts & ~BehaviorParts.FullBody) != 0)
            throw new ArgumentOutOfRangeException(nameof(parts));

        Parts = parts;
    }

    // 只读判断此行为是否具备进入条件。
    public abstract bool CanEnter();

    // 只读判断此行为是否已自然结束，或是否接受指定行为的打断。
    public abstract bool CanExit(BehaviorExitRequest request);

    // 取得所需槽位后初始化本次运行。
    public abstract void Enter();

    // 推进当前行为一帧。
    public abstract void Update();

    // 释放本次运行持有的状态。
    public abstract void End();
}
