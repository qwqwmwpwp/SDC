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

// 操作跟随获准的行为，选槽独立交付。计划阶段只记录意愿，不触碰装备实例。
internal readonly struct EquipmentPlan
{
    internal readonly BehaviorBase Owner;
    internal readonly WeaponOrder Order;
    internal readonly LoadoutSlotId? Selection;

    private EquipmentPlan(in BehaviorRequest request, LoadoutSlotId? selection)
    {
        Owner = request.Order.Weapon != null ? request.Behavior : null;
        Order = request.Order;
        Selection = selection;
    }

    // 只从最终获准的申请中取操作，续接时同样保留本轮参数。
    internal static EquipmentPlan From(in BehaviorRequest upper, in BehaviorRequest lower, in CharacterInputFrame input)
    {
        bool blocked = input.WeaponInputBlocked || upper.Behavior?.BlocksEquipment == true ||
            lower.Behavior?.BlocksEquipment == true;
        return new EquipmentPlan(upper.Order.Weapon != null ? upper : lower, blocked ? null : input.Selection);
    }

    // 交接时申请可能失效。丢弃未取得部位的操作，仍可独立选槽。
    internal EquipmentPlan ForCurrent(in BehaviorSlots current) =>
        Owner != null && current.PartsOf(Owner) == 0 ? new EquipmentPlan(default, Selection) : this;
}

// 只保存目标及获准的参数。具体进出哪些行为，交接时由状态机对照实际占用决定。
internal readonly struct BehaviorPlan
{
    internal readonly BehaviorSlots Target;
    internal readonly BehaviorParts Restart;
    internal readonly EquipmentPlan Equipment;
    internal readonly InjuryImpact Impact;

    // 直接接管仍走状态机的退出和进入，不继承上一轮的操作或受击。
    internal BehaviorPlan(BehaviorBase fullBody) : this() => Target = new BehaviorSlots(fullBody, fullBody);

    internal BehaviorPlan(in BehaviorRequest upper, in BehaviorRequest lower, in BehaviorInput input)
    {
        Target = new BehaviorSlots(upper.Behavior, lower.Behavior);
        Restart = (upper.Restart ? upper.Parts : 0) | (lower.Restart ? lower.Parts : 0);
        Equipment = EquipmentPlan.From(upper, lower, input.Controls);
        Impact = input.Impact;
    }
}
