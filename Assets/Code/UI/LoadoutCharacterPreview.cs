using RPG4.LoadoutTemplate;
using SDC.Events;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// 仅装备页可见时跟随本地角色。大厅复用此页的装备槽，模型和状态由大厅单独选择。
[DefaultExecutionOrder(110)]
public sealed class LoadoutCharacterPreview : MonoBehaviour, IDragHandler
{
    [Header("战斗背包展示")]
    [SerializeField] private LoadoutPortraitStage stagePrefab;
    [SerializeField] private AnimationClip idle;
    [SerializeField] private GameObject viewRoot;
    [SerializeField] private RawImage image;
    [SerializeField] private TMP_Text characterName;
    [SerializeField] private TMP_Text life;
    [SerializeField] private RectTransform bar;
    [SerializeField, Range(45f, 360f)] private float degreesPerWidth = 210f;
    private Player owner;
    private LoadoutTemplateUI layout;
    private CharacterHealth health;
    private RoleInventory role;
    private LoadoutPortrait portrait;
    private EventSubscription commits;
    private bool refresh;

    // 关窗只暂停展示。换绑时连同旧角色的握点、动画图和纹理一起释放。
    internal void Bind(Player owner)
    {
        if (ReferenceEquals(this.owner, owner)) return;
        if (isActiveAndEnabled) Hide();
        if (portrait != null)
        {
            image.enabled = false;
            image.texture = null;
            portrait.Dispose();
            portrait = null;
        }
        this.owner = owner;
        if (isActiveAndEnabled) Show();
    }

    private void OnEnable() => Show();

    private void Show()
    {
        var equipment = owner ? owner.GetComponent<CharacterEquipment>() : null;
        // 大厅只复用装备槽，关闭整个展示子树，避免透明预览块抢走大厅按钮的射线。
        viewRoot.SetActive(equipment && equipment.Role != null);
        if (!viewRoot.activeSelf) return;
        role = equipment.Role;
        layout = GetComponentInParent<LoadoutTemplateUI>();
        health = owner.GetComponent<CharacterHealth>();
        if (portrait == null)
        {
            // 重连时沿用已入场角色的外观，当前本机档案可能已切换选角。
            var appearance = owner.Appearance;
            var size = image.rectTransform.rect.size;
            if (!stagePrefab || !stagePrefab.IsValid || !appearance || appearance.gameObject.scene.IsValid() ||
                !appearance.IsValid || !idle || size.x <= 0 || size.y <= 0)
            {
                Debug.LogError("背包预览需要有效的展示台、角色外观、待机动作和画面尺寸。", this);
                viewRoot.SetActive(false);
                return;
            }
            characterName.text = appearance.DisplayName;
            portrait = new LoadoutPortrait(gameObject.scene, stagePrefab, appearance, idle, size.x / size.y);
            image.texture = portrait.Texture;
            image.enabled = true;
        }
        portrait.Show(true);
        if (health) health.Changed += ReadHealth;
        ReadHealth();
        commits = EventBus.Global.Subscribe<LoadoutCommitRecord>(LoadoutChannels.Committed, role, this, OnCommit);
        refresh = true;
    }

    // 仅接受从角色画面开始的拖动。使用画面内的相对移动，避免分辨率影响转速。
    public void OnDrag(PointerEventData e)
    {
        if (portrait == null || e.button != PointerEventData.InputButton.Left
            || e.pointerPressRaycast.gameObject != image.gameObject) return;
        var area = image.rectTransform;
        if (area.rect.width > 0 &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(area, e.position, e.pressEventCamera, out var to) &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(area, e.position - e.delta, e.pressEventCamera, out var from))
            portrait.Rotate((to.x - from.x) / area.rect.width * degreesPerWidth);
    }

    private void ReadHealth()
    {
        if (!health) return;
        float ratio = Mathf.Clamp01(health.CurrentHealth / Mathf.Max(1, health.MaxHealth));
        life.text = $"{health.CurrentHealth:0} / {health.MaxHealth:0}";
        bar.anchorMax = new Vector2(ratio, 1);
    }

    private void OnCommit(LoadoutCommitRecord record)
    {
        if (role.AffectsEquippedWeapon(record)) refresh = true;
    }

    // 只反映提交后的实际手持，包含所选槽变空时的回退。旧枪卸下的通知可能早于新枪挂载。
    private void LateUpdate()
    {
        if (portrait == null || role == null) return;
        if (refresh)
        {
            refresh = false;
            var entry = role.CurrentWeaponEntry(out var slot);
            layout.SetHeld(entry != null ? slot : null);
            portrait.Equip(CharacterEquipment.ResolveGrips(entry), entry?.RuntimeItem);
        }
        portrait.Pose();
    }

    private void OnDisable() => Hide();

    private void Hide()
    {
        commits.Dispose();
        if (health) health.Changed -= ReadHealth;
        health = null;
        role = null;
        portrait?.Show(false);
    }

    private void OnDestroy() => portrait?.Dispose();
}
