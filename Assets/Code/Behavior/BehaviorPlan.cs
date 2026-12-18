using System;
using RPG4.LoadoutTemplate;

// 帧末判断共用同一份输入与伤情。实际推进时的连续参数由 BehaviorFrame 提供。
internal readonly struct BehaviorInput
{
    internal readonly CharacterInputFrame Controls;
    internal readonly InjuryImpact Impact;

    internal BehaviorInput(in CharacterInputFrame controls, in InjuryImpact impact)
    {
        Controls = controls;
        Impact = impact;
    }
}

// 一次不可变的槽位申请，动作切换时可要求同一实例重新进入。
internal readonly struct BehaviorRequest
{
    internal readonly BehaviorBase Behavior;
    internal readonly BehaviorParts Parts;
    internal readonly bool Restart;
    internal readonly WeaponOrder Order;

    // 将一次性操作和申请绑定，重新判断只替换值，不改动行为实例。
    internal BehaviorRequest(BehaviorBase behavior, BehaviorParts parts, bool restart = false,
        WeaponOrder order = default)
    {
        Behavior = behavior ?? throw new ArgumentNullException(nameof(behavior));
        if (parts == 0 || (parts & ~BehaviorParts.FullBody) != 0)
            throw new ArgumentOutOfRangeException(nameof(parts));
        Parts = parts;
        Restart = restart;
        Order = order;
    }
}

// 只保存目标及获准的参数。具体进出哪些行为，交接时由状态机对照实际占用决定。
internal readonly struct BehaviorPlan
{
    internal readonly BehaviorSlots Target;
    internal readonly BehaviorParts Restart;
    internal readonly WeaponOrder Order;
    internal readonly LoadoutSlotId? Selection;
    internal readonly InjuryImpact Impact;

    // 直接接管仍走状态机的退出和进入，不继承上一轮的操作或受击。
    internal BehaviorPlan(BehaviorBase fullBody) : this() => Target = new BehaviorSlots(fullBody, fullBody);

    internal BehaviorPlan(in BehaviorRequest upper, in BehaviorRequest lower, in BehaviorInput input)
    {
        Target = new BehaviorSlots(upper.Behavior, lower.Behavior);
        Restart = (upper.Restart ? upper.Parts : 0) | (lower.Restart ? lower.Parts : 0);
        Order = upper.Order.Weapon != null ? upper.Order : lower.Order;
        // 空手也可以选槽，只有输入被撤销或行为禁止装备时才丢弃选择。
        Selection = input.Controls.WeaponInputBlocked || Target.BlocksEquipment ? null : input.Controls.Selection;
        Impact = input.Impact;
    }
}
