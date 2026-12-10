using Unity.Profiling;

namespace RPG4.LoadoutTemplate
{
    // 标记本地库存事务的准备与提交耗时。
    internal static class LoadoutProfiler
    {
        internal static readonly ProfilerMarker Prepare = new ProfilerMarker("Loadout.Prepare");
        internal static readonly ProfilerMarker Commit = new ProfilerMarker("Loadout.Commit");
    }
}
