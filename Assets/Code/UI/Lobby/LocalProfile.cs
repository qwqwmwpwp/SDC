using System;
using System.Collections.Generic;
using System.IO;
using RPG4.LoadoutTemplate;
using SDC.Events;
using UnityEngine;
using Object = UnityEngine.Object;

// 出战期间保留整备原件。只有本机整备提交或本人战果才会更新档案。
internal sealed class LocalProfile : IDisposable
{
    private const int MaxArchiveBytes = 1024 * 1024;

    [Serializable]
    private sealed class SaveData
    {
        public int version = 1;
        public string nickname;
        public byte model;
        public float volume = 1f, sensitivity = 1f;
        public int quality;
        public string inventory;
        public List<WeaponPreset> presets;
        public string playerKey, settledRound;
        public uint settledActor;
    }

    // 预设只在大厅档案中保存配置。余弹、耐久和物品实例号始终来自当前库存。
    [Serializable]
    internal sealed class WeaponPreset
    {
        public string weapon, name;
        public GunsmithPart[] parts;
    }

    private readonly string path = Path.Combine(Application.persistentDataPath, "Loadout.json");
    private SaveData data;
    internal LobbyAssets Assets { get; }
    private EventSubscription inventoryChanges;
    private HashSet<string> excluded;
    private IReadOnlyList<ItemDisplayData> pendingItems = Array.Empty<ItemDisplayData>();
    private readonly HashSet<Guid> aborted = new();
    private bool dirty, readOnly, recovered;
    private byte[] equipment;
    private double nextSave;
    private const string SaveError = "本机保存失败，请检查存储空间和写入权限。";
    internal RoleLoadoutController Role { get; private set; }
    internal LootSource[] Pages { get; private set; }
    internal Guid PlayerKey { get; }
    internal Guid PendingRound { get; private set; }
    internal uint PendingActor { get; private set; }
    internal bool RaidPending => PendingRound != Guid.Empty;
    internal int PendingItems => pendingItems.Count;
    internal string Name => data.nickname;
    internal byte Model => data.model;
    internal int Quality => data.quality;
    internal float Volume => data.volume;
    internal float Sensitivity => data.sensitivity;
    internal string Notice { get; private set; }
    internal IReadOnlyList<WeaponPreset> Presets => data.presets ??= new List<WeaponPreset>();

    internal LocalProfile(LobbyAssets assets, Transform parent)
    {
        Assets = assets;
        // 所有地图共用大厅整备模板。已有档案保留所选角色和库存，新档才使用默认角色。
        const byte defaultModel = 0;
        var template = assets.Runtime.GetComponent<CharacterEquipment>().Role;
        LoadoutKit kit = null;
        foreach (string source in new[] { path, path + ".bak" })
        {
            if (!File.Exists(source)) continue;
            try
            {
                if (new FileInfo(source).Length > MaxArchiveBytes) throw new InvalidDataException("个人档案过大。");
                var saved = JsonUtility.FromJson<SaveData>(File.ReadAllText(source));
                if (saved == null || saved.version != 1 || !ValidName(saved.nickname) || !assets.ValidModel(saved.model) ||
                    !(saved.volume >= 0f && saved.volume <= 1f && saved.sensitivity >= 0.2f && saved.sensitivity <= 3f))
                    throw new InvalidDataException("个人设置无效。");
                kit = LoadoutKit.RestoreArchive(template, Convert.FromBase64String(saved.inventory));
                data = saved;
                recovered = source != path;
                if (recovered) Notice = "已从备份恢复整备。";
                break;
            }
            catch (Exception error)
            {
                Debug.LogWarning("无法读取整备存档：" + error.Message);
                readOnly = true;
            }
        }
        if (data == null)
        {
            data = new SaveData
            {
                nickname = "乘员" + Guid.NewGuid().ToString("N").Substring(0, 5),
                model = defaultModel, quality = QualitySettings.GetQualityLevel()
            };
            if (readOnly) Notice = "存档无法读取，本次使用临时装备，原文件已保留。";
        }
        else readOnly = false;

        dirty = kit == null || recovered;
        // 旧档没有标识时补发一次。昵称、模型和房间席位都不是档案身份。
        if (!Guid.TryParse(data.playerKey, out var key) || key == Guid.Empty)
        {
            key = Guid.NewGuid();
            data.playerKey = key.ToString("N");
            dirty = true;
        }
        PlayerKey = key;
        BindInventory(parent, kit);
        ApplySettings();
        Flush();
    }

    // 整备窗口关闭期间整批换绑。初始化、存档编码和订阅都成功后才释放旧库存。
    private void BindInventory(Transform parent, LoadoutKit kit)
    {
        var next = Object.Instantiate(Assets.Runtime.GetComponent<CharacterEquipment>().Role, parent);
        var previous = Role;
        try
        {
            next.gameObject.name = "本机整备";
            if (!next.InitializeAuthority(0, out var reason, kit)) throw new InvalidDataException(reason);
            var pages = kit?.Warehouse ?? Pages ?? InitialStock(Assets.startingStock);
            // 普通结算仅替换随身清单。仓库与未领取物只在整档恢复时一起替换。
            var returns = kit?.Warehouse == null ? pendingItems : kit.Pending;
            var encoded = previous ? Convert.ToBase64String(LoadoutKit.Capture(next, pages, returns)) : data.inventory;
            var subscription = EventBus.Global.Subscribe<LoadoutCommitRecord>(LoadoutChannels.Committed, next, this, Changed);
            inventoryChanges.Dispose();
            inventoryChanges = subscription;
            Role = next;
            Pages = pages;
            pendingItems = returns;
            data.inventory = encoded;
            equipment = null;
        }
        catch
        {
            Object.Destroy(next.gameObject);
            throw;
        }
        if (previous) Object.Destroy(previous.gameObject);
    }

    private static LootSource[] InitialStock(ContainerInitialContent[] entries)
    {
        var stock = new List<ItemDisplayData>();
        foreach (var entry in entries)
            stock.Add(entry.definition.Create(Guid.NewGuid().ToString("N"), entry.origin, entry.count));
        var pages = new LootSource[LoadoutKit.PageCount];
        pages[0] = LoadoutKit.CreatePage(stock);
        for (int i = 1; i < pages.Length; ++i) pages[i] = LoadoutKit.CreatePage(Array.Empty<ItemDisplayData>());
        return pages;
    }

    // 昵称也用于局域网列表，不把控制字符或富文本标记带进其他玩家的界面。
    internal static bool ValidName(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 16) return false;
        foreach (char c in text)
            if (char.IsControl(c) || char.IsSurrogate(c) || c == '<' || c == '>') return false;
        return true;
    }

    internal void StepModel(int direction)
    {
        byte model = Assets.Step(data.model, direction);
        if (model == data.model) return;
        data.model = model;
        dirty = true;
    }

    internal string SavePreset(WeaponPreset preset)
    {
        if (readOnly) return "档案只读，无法保存预设。";
        if (!ValidName(preset.name)) return "请输入 1 至 16 字的有效预设名称。";
        data.presets ??= new List<WeaponPreset>();
        int index = data.presets.FindIndex(p => p?.weapon == preset.weapon && p.name == preset.name);
        var previous = index < 0 ? null : data.presets[index];
        if (index < 0) data.presets.Add(preset);
        else data.presets[index] = preset;
        bool pending = dirty;
        dirty = true;
        Flush();
        if (!dirty) return "已保存预设「" + preset.name + "」";

        // 写盘失败时保住原预设和未保存的库存，避免过大的预设一直阻塞档案保存。
        if (index < 0) data.presets.RemoveAt(data.presets.Count - 1);
        else data.presets[index] = previous;
        dirty = pending;
        return "预设未保存，请检查档案大小或存储空间。";
    }

    // 开局使用独立副本，战局中的逐次消耗不直接写入整备。
    internal bool PrepareLocalKit(out LoadoutKit kit, out string error)
    {
        kit = null;
        return TryGetEquipment(out var data, out error) && Assets.PrepareKit(data, out kit, out error);
    }

    // 客机收到出战清单已锁定的载图通知时，单机与房主在首次放行时锁定；重连不得重置排除清单。
    internal void BeginRaid(Guid round, uint actor)
    {
        if (round == Guid.Empty || actor == 0 || RaidPending || Aborted(round) || Settled(round, actor)) return;
        PendingRound = round;
        PendingActor = actor;
    }

    // 仅用于主机明确告知尚未放行的请求。普通断线保留原身份，不能借旧通知解锁另一场。
    internal void CancelEntry(Guid round, uint actor)
    {
        if (RaidPending && PendingRound == round && PendingActor == actor) EndRaid();
    }

    internal bool Settled(Guid round, uint actor) =>
        data.settledActor == actor && data.settledRound == round.ToString("N");

    // 与当前大厅持有的断线票据同寿命，主动放弃后不能再经旧连接回放这场的战果。
    internal bool Aborted(Guid round) => aborted.Contains(round);

    // 仅本人待结算的那一局可以换档。已接收的重发包仍应确认，绝不重做或覆盖之后的改装。
    internal bool ApplyRaid(Guid round, uint actor, byte[] kit)
    {
        if (Settled(round, actor)) return true;
        if (!RaidPending || round != PendingRound || actor != PendingActor) return false;
        try
        {
            BindInventory(Role.transform.parent, LoadoutKit.RestoreResult(Role, kit));
        }
        catch (Exception error)
        {
            Notice = "结算装备无法恢复，已保留原有整备。";
            Debug.LogWarning(Notice + error.Message);
            return false;
        }
        data.settledRound = round.ToString("N");
        data.settledActor = actor;
        EndRaid();
        // 磁盘暂时不可写仍保留已经换绑的战果，后续由大厅重试。
        dirty = true;
        Flush();
        return true;
    }

    // 主机确认其他玩家已带出物品后才标记。正常个人结算直接使用最终库存，无需再次扣减。
    internal void ExcludeRaid(Guid round, uint actor, byte[] data)
    {
        if (!RaidPending || round != PendingRound || actor != PendingActor) return;
        try
        {
            var items = BattleSettlement.ReadExcluded(data);
            if (excluded == null) excluded = items;
            else excluded.UnionWith(items);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or FormatException)
        {
            Debug.LogWarning("回档物品清单无效。" + error.Message);
        }
    }

    // 断线等待重连时保留本局；主机关闭且无法取得结果时才恢复原整备。
    internal void AbortRaid()
    {
        if (!RaidPending) return;
        aborted.Add(PendingRound);
        try
        {
            if (excluded == null || excluded.Count == 0) return;
            var kit = LoadoutKit.Recover(Role, Pages, pendingItems, excluded);
            BindInventory(Role.transform.parent, kit);
            dirty = true;
            Flush();
        }
        catch (Exception error)
        {
            Notice = "无法扣除已带出物品，已保留出战前整备。";
            Debug.LogWarning(Notice + error.Message);
        }
        finally { EndRaid(); }
    }

    // 整备界面新建窗口前重试。仅在实际领到物品时替换库存和待领列表，二者写入同一档案。
    internal string ClaimItems()
    {
        if (PendingItems == 0 || RaidPending) return null;
        if (readOnly) return "当前档案只读，未领取回档物品。";
        int before = PendingItems;
        try
        {
            var kit = LoadoutKit.Recover(Role, Pages, pendingItems);
            if (kit.Pending.Count == before)
                return $"有 {before} 件回档物品待领取，腾出空间后重新进入整备。";
            BindInventory(Role.transform.parent, kit);
            dirty = true;
            Flush();
            if (dirty) return SaveError;
            return PendingItems == 0 ? $"已领取 {before} 件回档物品。" :
                $"已领取 {before - PendingItems} 件回档物品，剩余 {PendingItems} 件待领取。";
        }
        catch (Exception error)
        {
            Debug.LogWarning("回档物品领取失败。" + error.Message);
            return "待领物品无法放置，已保留原清单。";
        }
    }

    private void EndRaid()
    {
        PendingRound = Guid.Empty;
        PendingActor = 0;
        excluded = null;
    }

    internal void Configure(string nickname, int quality, float volume, float sensitivity)
    {
        data.nickname = nickname;
        data.volume = volume;
        data.quality = quality;
        data.sensitivity = sensitivity;
        ApplySettings();
        dirty = true;
        Flush();
    }

    private void ApplySettings()
    {
        AudioListener.volume = data.volume;
        data.quality = Mathf.Clamp(data.quality, 0, QualitySettings.names.Length - 1);
        if (data.quality != QualitySettings.GetQualityLevel()) QualitySettings.SetQualityLevel(data.quality);
    }

    // 仅库存提交使两份编码过期。更换角色外观或修改设置可沿用原始仓库。
    private void Changed(LoadoutCommitRecord _)
    {
        equipment = null;
        data.inventory = null;
        dirty = true;
    }

    // 准备和取消可以反复进行。只缓存随身十槽的字节，房主仍逐次校验、独立发号。
    internal bool TryGetEquipment(out byte[] bytes, out string error)
    {
        if (RaidPending)
        {
            bytes = null;
            error = "上一局尚未结算，请先重连或结束本局。";
            return false;
        }
        try
        {
            bytes = equipment ??= LoadoutKit.Capture(Role);
            error = null;
            return true;
        }
        catch (Exception e) when (e is InvalidDataException or OverflowException)
        {
            bytes = null;
            error = "随身装备无法打包，请检查装备数量和状态。";
            return false;
        }
    }

    // 在库存事务完成后合并同帧变化，旧档备份与新档在同一目录内替换。
    internal void Flush()
    {
        if (!dirty || readOnly || Time.unscaledTimeAsDouble < nextSave) return;
        try
        {
            data.inventory ??= Convert.ToBase64String(LoadoutKit.Capture(Role, Pages, pendingItems));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string json = JsonUtility.ToJson(data);
            if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxArchiveBytes)
                throw new InvalidDataException("整备档案过大。");
            File.WriteAllText(path + ".tmp", json);
            if (File.Exists(path)) File.Replace(path + ".tmp", path, recovered ? path + ".damaged" : path + ".bak");
            else File.Move(path + ".tmp", path);
            dirty = recovered = false;
            if (Notice == SaveError) Notice = null;
        }
        catch (Exception error)
        {
            // 失败保留未写入的改动，避免逐帧访问不可用的磁盘。
            nextSave = Time.unscaledTimeAsDouble + 5d;
            if (Notice != SaveError) Debug.LogWarning(SaveError + error.Message);
            Notice = SaveError;
        }
    }

    public void Dispose()
    {
        if (Role) AbortRaid();
        inventoryChanges.Dispose();
        if (!Role) return;
        nextSave = 0;
        Flush();
        Object.Destroy(Role.gameObject);
    }
}
