using System;
using UnityEngine;

// 房间展示与载入校验共用地图名称、场景名和可选模式。
internal static class MatchCatalog
{
    internal const ushort DefaultPort = 7777;
    internal static readonly (string Scene, string Name)[] Maps =
    {
        ("SampleScene", "训练场"),
        ("SampleScene_照小兔", "训练场 · 照小兔"),
        ("Factory_Buildings", "工厂")
    };

    internal static readonly MatchMode[] OnlineModes = { MatchMode.Coop, MatchMode.Versus, MatchMode.Mixed };

    internal static bool Available(string scene) =>
        Array.Exists(Maps, map => map.Scene == scene) && Application.CanStreamedLevelBeLoaded(scene);

    internal static string MapName(string scene)
    {
        foreach (var map in Maps)
            if (map.Scene == scene) return map.Name;
        return scene;
    }
}
