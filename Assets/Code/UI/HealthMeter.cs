using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 更新生命读数和条长，并按控件配置选择固定配色或战斗配色。
[DisallowMultipleComponent]
public sealed class HealthMeter : MonoBehaviour
{
    [SerializeField] private TMP_Text amount;
    [SerializeField] private Image fill;
    [Tooltip("勾选时保留文字和进度条各自的颜色。否则按剩余生命在零、半血和满血三色间插值。")]
    [SerializeField] private bool usePrefabColors;
    [SerializeField] private Color depleted, injured, healthy;

    // 根据剩余比例更新条长，向上取整显示读数。
    internal void Display(float current, float maximum)
    {
        float fraction = maximum > 0f ? Mathf.Clamp01(current / maximum) : 0f;
        amount.SetText("{0} / {1}", Mathf.Ceil(current), Mathf.Ceil(maximum));
        fill.fillAmount = fraction;
        if (usePrefabColors) return;

        Color tint = fraction < 0.5f
            ? Color.Lerp(depleted, injured, fraction * 2f)
            : Color.Lerp(injured, healthy, fraction * 2f - 1f);
        amount.color = tint;
        fill.color = tint;
    }
}
