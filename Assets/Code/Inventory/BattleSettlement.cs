using System;
using System.Collections.Generic;
using System.IO;
using RPG4.LoadoutTemplate;

// 只维护出战物的原始归属和已带出集合。战果、待确认归属及回执都由参战记录持有。
internal sealed class BattleSettlement
{
    private readonly Dictionary<string, (uint owner, string original)> origins = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, HashSet<string>> excluded = new();

    // 角色首次建库前记下主机给容器、装备和装配子件重发的编号。
    internal void Register(uint id, LoadoutKit kit)
    {
        if (kit?.OriginalIds == null) return;
        foreach (var pair in kit.OriginalIds) origins[pair.Key] = (id, pair.Value);
    }

    // 最终清单和跨玩家物品来源由同一次快照生成，领取时无需读取已回收的角色。
    internal byte[] Capture(RoleLoadoutController role, bool safeOnly,
        out List<(uint owner, string original)> exports)
    {
        List<(uint, string)> carried = null;
        var kit = LoadoutKit.CaptureResult(role, safeOnly, item =>
        {
            if (origins.TryGetValue(item, out var source) && source.owner != role.ActorId)
                (carried ??= new List<(uint, string)>()).Add(source);
        });
        exports = carried;
        return kit;
    }

    // 每位原主只发送一次累计清单，掉线时可用最新一份直接补齐。
    internal void Exported(List<(uint owner, string original)> exports, Action<uint, byte[]> exclude)
    {
        if (exports == null) return;
        var changed = new HashSet<uint>();
        foreach (var (owner, original) in exports)
        {
            if (!excluded.TryGetValue(owner, out var ids)) excluded.Add(owner, ids = new(StringComparer.Ordinal));
            if (ids.Add(original)) changed.Add(owner);
        }
        foreach (uint owner in changed)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            foreach (string id in excluded[owner]) writer.Write(id);
            exclude(owner, stream.ToArray());
        }
    }

    // 排除清单只引用出战时的原始物品编号，不接受对仓库、装备槽或其他档案的修改。
    internal static HashSet<string> ReadExcluded(byte[] data)
    {
        if (data == null || data.Length > 32768) throw new InvalidDataException("回档物品清单长度无效。");
        using var stream = new MemoryStream(data, false);
        using var reader = new BinaryReader(stream);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        while (stream.Position < stream.Length)
        {
            var id = reader.ReadString();
            if (id.Length == 0 || id.Length > 150) throw new InvalidDataException("回档物品编号无效。");
            ids.Add(id);
        }
        return ids;
    }
}
