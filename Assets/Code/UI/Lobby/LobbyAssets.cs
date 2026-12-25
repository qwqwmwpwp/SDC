using RPG4.LoadoutTemplate;
using UnityEngine;

// 本地档案与整备页共用角色顺序和初始仓库。
public sealed class LobbyAssets : ScriptableObject
{
    // 数组下标沿用存档和房间中的角色编号。新增角色只在末尾追加。
    [SerializeField] private Player[] characters;
    public ContainerInitialContent[] startingStock;

    public bool HasModels => characters is { Length: > 0 and <= 256 } &&
        System.Array.TrueForAll(characters, p => p && p.Appearance && p.Appearance.IsValid);
    internal bool ValidModel(byte id) => id < characters.Length;
    internal Player Model(byte id) => characters[id];
    internal string ModelName(byte id) => ValidModel(id) ? Model(id).Appearance.DisplayName : "未知角色";
    internal byte Step(byte id, int direction) => (byte)((id + direction + characters.Length) % characters.Length);

    // 房间和单机按同一份角色预制体校验随身装备。
    internal bool PrepareKit(byte model, byte[] data, out LoadoutKit kit, out string error) =>
        LoadoutKit.TryPrepare(Model(model).GetComponent<CharacterEquipment>().Role, data, out kit, out error);
}
