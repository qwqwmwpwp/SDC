using UnityEngine;

// 挂在纯外观预制体根节点。大厅和战斗背包共用名称，取景和持枪偏移只作用于背包展示。
[DisallowMultipleComponent, RequireComponent(typeof(Animator))]
public sealed class CharacterAppearance : MonoBehaviour
{
    [SerializeField] private string displayName;
    [Header("背包预览")]
    [SerializeField, Min(.01f)] private float portraitSize = 1.11f;
    [SerializeField] private float portraitCenterHeight = .91f;
    [SerializeField] private float weaponForward = .28f;
    [SerializeField, Min(0f), Tooltip("侧身时为发辫等外形额外增加的正交半高。")]
    private float sideMargin;

    [SerializeField] private Behaviour secondaryMotion;
    internal void SetDetailed(bool detailed)
    {
        if (secondaryMotion) secondaryMotion.enabled = detailed;
    }

    public string DisplayName => displayName;
    public float PortraitSize => portraitSize;
    public float PortraitCenterHeight => portraitCenterHeight;
    public float WeaponForward => weaponForward;
    public float SideMargin => sideMargin;

    public bool IsValid => !string.IsNullOrWhiteSpace(displayName) && TryGetComponent<Animator>(out _) &&
        float.IsFinite(portraitSize) && portraitSize > 0f && float.IsFinite(portraitCenterHeight) &&
        float.IsFinite(weaponForward) && float.IsFinite(sideMargin) && sideMargin >= 0f;
}
