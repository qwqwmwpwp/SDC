using RPG4.LoadoutTemplate;
using UnityEngine;

// 大厅只需名字和无外观的库存模板。数组下标是存档和房间沿用的模型编号。
public sealed class LobbyAssets : ScriptableObject
{
    [System.Serializable]
    private struct Character
    {
        public string name;
        public string resource;
    }

    [SerializeField] private Player runtime;
    [SerializeField] private Material standInMaterial;
    internal Material StandInMaterial => standInMaterial;
    [SerializeField] private Character[] characters;
    public ContainerInitialContent[] startingStock;

    public bool HasModels => standInMaterial && runtime && runtime.TryGetComponent<CharacterEquipment>(out var gear) && gear.Loadout && gear.Loadout.Catalog &&
        characters is { Length: > 0 and <= 256 } && System.Array.TrueForAll(characters,
            c => !string.IsNullOrWhiteSpace(c.name) && !string.IsNullOrWhiteSpace(c.resource));
    internal Player Runtime => runtime;
    internal LoadoutSetup Loadout => runtime.GetComponent<CharacterEquipment>().Loadout.Setup;
    internal bool ValidModel(byte id) => id < characters.Length;
    internal string ModelName(byte id) => ValidModel(id) ? characters[id].name : "未知角色";
    internal string Resource(byte id) => characters[id].resource;
    internal byte Step(byte id, int direction) => (byte)((id + direction + characters.Length) % characters.Length);

    internal bool PrepareKit(byte[] data, out LoadoutKit kit, out string error) =>
        LoadoutKit.TryPrepare(Loadout, data, out kit, out error);

#if UNITY_EDITOR
    // 编辑器在导入和构建时查资源键，运行中的大厅不会为了列出角色而加载模型。
    public void ValidateModels()
    {
        if (!HasModels || runtime.GetComponentInChildren<ActorModel>(true)) throw new System.InvalidOperationException("角色目录或逻辑模板无效。");
        for (int i = 0; i < characters.Length; ++i)
        {
            var root = Resources.Load<GameObject>(Resource((byte)i));
            if (!root || !root.TryGetComponent<ActorModel>(out var model) || !model.Appearance ||
                !model.Appearance.IsValid || model.Appearance.DisplayName != characters[i].name)
                throw new System.InvalidOperationException("检查角色名称和外观 " + characters[i].resource);
        }
    }
#endif
}
