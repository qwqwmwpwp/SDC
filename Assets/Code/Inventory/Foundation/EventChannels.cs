namespace RPG4.Backpack.Core
{
    public static class InvChannels
    {
        public const string WeaponHudChanged = "Inv.Weapon.HudChanged";
        public const string WeaponActionChanged = "Inv.Weapon.ActionChanged";
        public const string WeaponOperationResult = "Inv.Weapon.OperationResult";
    }
    /// <summary>定义武器操作命令使用的事件通道。</summary>
    public static class CmdChannels
    {
        public const string WeaponOperation = "Cmd.Weapon.Operation";
    }
    /// <summary>独立装备模板。控制器端点与交互会话均使用引用作为 source，避免不同窗口串台。</summary>
    public static class LoadoutChannels
    {
        public const string WindowRequested = "Loadout.Window.Requested"; // 角色地址，打开或关闭意图。
        public const string WindowStateRequested = "Loadout.Window.StateRequested"; // 角色地址，窗口重新启用时同步。
        public const string WindowChanged = "Loadout.Window.Changed"; // 角色地址，当前会话及显示更新。
        public const string OperationRequested = "Loadout.Operation.Requested"; // 当前窗口会话，放置意图。
        public const string OperationCompleted = "Loadout.Operation.Completed"; // 当前窗口会话，提交结果。
    }
}
