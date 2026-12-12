using System;
using RPG4.LoadoutTemplate;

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
        if (parts == 0 || (parts & ~BehaviorParts.FullBody) != 0 ||
            behavior.IsTerminal && parts != BehaviorParts.FullBody)
            throw new ArgumentOutOfRangeException(nameof(parts));
        Parts = parts;
        Restart = restart;
        Order = order;
    }
}

// 上轮已经消费后整体覆盖。未列出的部位继续运行，续接参数独立于进入和退出。
internal readonly struct BehaviorChanges
{
    internal readonly BehaviorParts Exit;
    internal readonly BehaviorSlots Enter;
    internal readonly WeaponOrder Order;
    internal readonly LoadoutSlotId? Selection;
    internal readonly InjuryResponse Injury;

    // 只记录与实际占用不同的部位，同实例重启或改变占用也要先退再进。
    internal BehaviorChanges(in BehaviorSlots current, in BehaviorRequest upper, in BehaviorRequest lower,
        in InjuryResponse injury, LoadoutSlotId? selection)
    {
        bool keepUpper = Continues(current.Upper, current.FullBody, upper);
        bool keepLower = Continues(current.Lower, current.FullBody, lower);
        Exit = (!keepUpper && current.Upper != null ? BehaviorParts.UpperBody : 0) |
               (!keepLower && current.Lower != null ? BehaviorParts.LowerBody : 0);
        Enter = new BehaviorSlots(keepUpper ? null : upper.Behavior, keepLower ? null : lower.Behavior);

        // 持续动作也可有一次性参数，落选动作不携带到下一轮。
        Order = upper.Order.Weapon != null ? upper.Order : lower.Order;
        Selection = upper.Behavior?.BlocksEquipment == true || lower.Behavior?.BlocksEquipment == true
            ? null : selection;
        Injury = injury.Target == null || injury.Target == upper.Behavior || injury.Target == lower.Behavior
            ? injury : default;
    }

    // 只有相同部位上的同一次动作才能原样延续。
    private static bool Continues(BehaviorBase running, bool fullBody, in BehaviorRequest request) =>
        running == request.Behavior && !request.Restart && fullBody == (request.Parts == BehaviorParts.FullBody);
}
