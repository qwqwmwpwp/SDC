using SDC.Events;

// 按整发反馈优先级递增。每个目标仍结算自己的全部伤害。
internal enum ShotOutcome : byte { None, Hit, Headshot, Kill }

internal static class ShotFeedback
{
    internal const string Channel = "Combat.ShotFeedback";

    // 单机、房主和收到主机回执的客机都以本机射手为事件来源。
    internal static void Publish(Player shooter, ShotOutcome outcome)
    {
        if (shooter && shooter.IsLocal && outcome != ShotOutcome.None)
            EventBus.Global.Publish(Channel, shooter, outcome);
    }
}
