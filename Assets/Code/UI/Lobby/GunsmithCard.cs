using RPG4.LoadoutTemplate;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 结构槽和弹出候选共用同一张卡。底板、类别、选中框及库存标记可独立变化。
internal sealed class GunsmithCard : MonoBehaviour
{
    [SerializeField] private GunsmithButton button;
    [SerializeField] private Image background, icon, frame, category, badge, badgeIcon, mark;
    [SerializeField] private GameObject header;
    [SerializeField] private TMP_Text title, itemName, amount;
    [SerializeField] private Sprite part, magazine, empty, partBadge, magazineBadge;
    [SerializeField] private Sprite selected, conflict, installed, added, missing;
    private bool blocked;

    internal GunsmithButton Button => button;
    internal RectTransform Rect => (RectTransform)transform;

    internal void Bind(InventoryEntry data, Sprite symbol, string slotTitle, bool current, bool unavailable)
    {
        bool mag = data?.RuntimeItem?.MagazineState != null;
        background.sprite = data == null ? empty : mag ? magazine : part;
        header.SetActive(slotTitle != null);
        title.text = slotTitle ?? "";
        category.sprite = symbol;
        icon.sprite = data?.Definition.Icon;
        icon.enabled = icon.sprite;
        badge.sprite = mag ? magazineBadge : partBadge;
        badge.gameObject.SetActive(data != null);
        badgeIcon.sprite = symbol;
        itemName.text = data?.Definition.DisplayName ?? (slotTitle == null ? "卸下" : "无");
        amount.text = mag && !unavailable ? data.RuntimeItem.MagazineState.RoundCount.ToString() : "";
        mark.enabled = data != null && (!mag || unavailable);
        mark.sprite = unavailable ? missing : current ? installed : added;
        mark.color = unavailable ? new Color32(238, 140, 113, 255)
            : current ? new Color32(184, 208, 146, 255) : new Color32(239, 209, 150, 255);
        blocked = unavailable;
        Select(false);
    }

    internal void Select(bool value)
    {
        frame.enabled = value || blocked;
        frame.sprite = blocked ? conflict : selected;
    }
}
