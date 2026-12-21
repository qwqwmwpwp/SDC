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
    public Player standard, rabbit;
    public ContainerInitialContent[] startingStock;

    [Header("末班车站")]
    public Sprite station, repairShadow, patrolShadow, repair, patrol, conductor, logo, submenu;
    public Sprite confirm, back;
    public Sprite[] normal, active;

    [Header("局域网联机")]
    public Sprite focus, emptyList, row, selectedRow, top, bottom, footer, mark, enter, esc;

    internal Player Model(byte model) => model == 1 ? rabbit : standard;
}
