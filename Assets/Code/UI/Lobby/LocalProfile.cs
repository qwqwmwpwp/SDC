using System;
using System.Collections.Generic;
using System.IO;
using RPG4.LoadoutTemplate;
using SDC.Events;
using UnityEngine;
using Object = UnityEngine.Object;

// 整备和战斗各自持有独立库存。只有本机整备的提交才会修改存档。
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
    private readonly EventSubscription inventoryChanges;
    private bool dirty, readOnly, recovered;
    private byte[] equipment;
    private double nextSave;
    private const string SaveError = "本机保存失败，请检查存储空间和写入权限。";
    internal RoleLoadoutController Role { get; }
    internal LootSource[] Pages { get; }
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
        var template = assets.Model(defaultModel).GetComponent<CharacterEquipment>().Role;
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

        Role = Object.Instantiate(template, parent);
        Role.gameObject.name = "本机整备";
        if (!Role.InitializeAuthority(0, out var reason, kit)) throw new InvalidDataException(reason);
        Pages = kit?.Warehouse ?? InitialStock(assets.startingStock);
        inventoryChanges = EventBus.Global.Subscribe<LoadoutCommitRecord>(LoadoutChannels.Committed, Role, this, Changed);
        ApplySettings();
        dirty = kit == null || recovered;
        Flush();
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

    // 开局使用本机装备的独立副本，战局消耗不回写。
    internal bool PrepareLocalKit(out LoadoutKit kit, out string error)
    {
        kit = null;
        return TryGetEquipment(out var data, out error) && Assets.PrepareKit(Model, data, out kit, out error);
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
            data.inventory ??= Convert.ToBase64String(LoadoutKit.Capture(Role, Pages));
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
        inventoryChanges.Dispose();
        if (!Role) return;
        nextSave = 0;
        Flush();
        Object.Destroy(Role.gameObject);
    }
}
