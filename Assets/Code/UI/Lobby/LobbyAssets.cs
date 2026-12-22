using RPG4.LoadoutTemplate;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

// 两张设计稿统一在 1920×1080 坐标上排版。静态图使用原稿图层，房间和装备数据由界面填入。
public sealed class LobbyAssets : ScriptableObject
{
    public TMP_FontAsset font;
    public EventSystem input;
    public LoadoutWindowUI inventory;
    [System.Serializable]
    private struct CharacterChoice
    {
        public string displayName;
        public Player prefab;
    }

    // 数组下标沿用存档和房间中的角色编号。新增角色只在末尾追加。
    [SerializeField] private CharacterChoice[] characters;
    public ContainerInitialContent[] startingStock;

    [Header("末班车站")]
    public Sprite station, repairShadow, patrolShadow, repair, patrol, conductor, logo, submenu;
    public Sprite confirm, back;
    public Sprite[] normal, active;

    [Header("局域网联机")]
    public Sprite focus, emptyList, row, selectedRow, top, bottom, footer, mark, enter, esc;

    internal bool HasModels => characters is { Length: > 0 and <= 256 } &&
        System.Array.TrueForAll(characters, c => c.prefab && !string.IsNullOrWhiteSpace(c.displayName));
    internal bool ValidModel(byte id) => id < characters.Length;
    internal Player Model(byte id) => characters[id].prefab;
    internal string ModelName(byte id) => ValidModel(id) ? characters[id].displayName : "未知角色";
    internal byte Step(byte id, int direction) => (byte)((id + direction + characters.Length) % characters.Length);

    // 房间和单机按同一份角色预制体校验随身装备。
    internal bool PrepareKit(byte model, byte[] data, out LoadoutKit kit, out string error) =>
        LoadoutKit.TryPrepare(Model(model).GetComponent<CharacterEquipment>().Role, data, out kit, out error);
}
