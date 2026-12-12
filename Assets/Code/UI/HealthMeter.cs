using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 更新生命读数和条长，并按控件配置选择固定配色或战斗配色。
[DisallowMultipleComponent]
public sealed class HealthMeter : MonoBehaviour
{
    [SerializeField] private TMP_Text amount;
    [SerializeField] private Image fill;
    [SerializeField] private bool usePrefabColors;
    private static readonly Color Healthy = new Color32(131, 217, 168, 255);
    private static readonly Color Injured = new Color32(245, 196, 113, 255);
    private static readonly Color Depleted = new Color32(242, 111, 92, 255);

    // 根据剩余比例更新条长，向上取整显示读数。
    internal void Display(float current, float maximum)
    {
        float fraction = maximum > 0f ? Mathf.Clamp01(current / maximum) : 0f;
        amount.SetText("{0} / {1}", Mathf.Ceil(current), Mathf.Ceil(maximum));
        fill.fillAmount = fraction;
        if (usePrefabColors) return;

        Color tint = fraction < 0.5f
            ? Color.Lerp(Depleted, Injured, fraction * 2f)
            : Color.Lerp(Injured, Healthy, fraction * 2f - 1f);
        amount.color = tint;
        fill.color = tint;
    }
}
