namespace RPG4.LoadoutTemplate
{
    // 描述一个战利品分区及其可选的容器本体。
    public sealed class LootSectionSnapshot
    {
        // 在角色侧冻结分区的网格与本体数据。
        public LootSectionSnapshot(LootSectionKind kind, ContainerSnapshot grid, ContainerSnapshot body = null)
        {
            Kind = kind;
            Grid = ContainerDisplaySnapshot.Capture(grid);
            Body = ContainerDisplaySnapshot.Capture(body);
        }

        public LootSectionKind Kind { get; }
        public ContainerDisplaySnapshot Grid { get; }
        public ContainerDisplaySnapshot Body { get; }
    }
}
