using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// 常驻画布只切换页面和背景。输入系统独立于画布，进入战场后仍供背包使用。
internal sealed class LobbyCanvas : MonoBehaviour
{
    internal static readonly Color Ink = new Color32(11, 23, 40, 247);
    internal static readonly Color Gold = new Color32(255, 157, 33, 255);
    internal static readonly Color White = new Color32(247, 245, 239, 255);
    internal static readonly Color Muted = new Color32(169, 187, 210, 255);

    [SerializeField] private Image background;
    [SerializeField] private Sprite focus;
    [SerializeField] private Color overlay;
    [SerializeField] private GameObject toast;
    [SerializeField] private TMP_Text message;
    [SerializeField] internal TitleMenu home;
    [SerializeField] internal RoomBrowser browse;
    [SerializeField] internal RoomView room;
    [SerializeField] internal RoomOptions create;
    [SerializeField] internal LobbyOptions settings;
    [SerializeField] internal Workshop workshop;
    [SerializeField] internal LobbyDialog connect, loading, pause, confirm;

    private Sprite station;
    private Color stationColor;
    private double messageUntil;

    internal void Initialize()
    {
        station = background.sprite;
        stationColor = background.color;
        // 编辑器里可以单独打开任意页面预览。运行时由 MatchPanel 决定当前页。
        foreach (Transform child in home.transform.parent)
            child.gameObject.SetActive(false);
        toast.SetActive(false);
    }

    internal void Show(MonoBehaviour page, bool inBattle)
    {
        if (!page)
        {
            gameObject.SetActive(false);
            return;
        }
        gameObject.SetActive(true);
        // 主菜单直接使用 Image 上配置的站台图，暂停和退出确认保留战场画面。
        background.sprite = inBattle ? null : page == home ? station : focus;
        background.color = inBattle ? overlay : stationColor;
        page.gameObject.SetActive(true);
    }

    internal void Close(MonoBehaviour page)
    {
        if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
        toast.SetActive(false);
        page.gameObject.SetActive(false);
    }

    internal void Notify(string text)
    {
        message.text = text;
        toast.SetActive(true);
        messageUntil = Time.realtimeSinceStartupAsDouble + 4;
    }

    internal void Tick()
    {
        if (toast.activeSelf && Time.realtimeSinceStartupAsDouble >= messageUntil)
            toast.SetActive(false);
    }
}
