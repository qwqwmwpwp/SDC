namespace RPG4.LoadoutTemplate
{
    // 开关与显示按角色地址投递，拖放与回执按当前开窗会话投递。
    public static class LoadoutChannels
    {
        // 来源为角色库存，载荷为只读 LoadoutCommitRecord。关闭背包后仍能监听。
        public const string Committed = "Loadout.Committed";

        public const string WindowRequested = "Loadout.Window.Requested";           // bool
        public const string WindowStateRequested = "Loadout.Window.StateRequested"; // 无参
        public const string WindowChanged = "Loadout.Window.Changed";               // LoadoutWindowState
        public const string CycleLoot = "Loadout.Loot.Cycle";                       // 当前来源编号和翻页方向
        public const string InspectWeapon = "Loadout.InspectWeapon";               // 整备窗口地址，载荷为条目 ID
        public const string OperationRequested = "Loadout.Operation.Requested";     // LoadoutDropIntent
        public const string OperationCompleted = "Loadout.Operation.Completed";     // LoadoutOperationResult
    }
}
