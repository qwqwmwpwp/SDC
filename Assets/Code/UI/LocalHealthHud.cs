using UnityEngine;

// 从本机操作者读取总生命并控制战斗生命条的显隐。
[DefaultExecutionOrder(10), DisallowMultipleComponent]
public sealed class LocalHealthHud : MonoBehaviour
{
    [SerializeField] private LocalRoleBackpack backpack;
    [SerializeField] private HealthMeter meter;
    private CharacterHealth health;

    // 订阅指定操作者的生命变化，在本帧显隐判定后首次绘制。
    private void OnEnable()
    {
        if (!meter || !backpack || !backpack.TryGetComponent(out health))
        {
            Debug.LogError("生命 HUD 缺少本机角色或数值控件。", this);
            enabled = false;
            return;
        }
        health.Changed += Refresh;
        meter.gameObject.SetActive(false);
    }

    // 在背包会话更新后切换生命条，重新显示时补齐隐藏期间的变化。
    private void LateUpdate()
    {
        bool visible = backpack && backpack.isActiveAndEnabled && health && health.isActiveAndEnabled && !backpack.IsOpen;
        if (meter.gameObject.activeSelf == visible) return;
        meter.gameObject.SetActive(visible);
        if (visible) Refresh();
    }

    // 用角色已提交的数值更新当前可见的战斗生命条。
    private void Refresh()
    {
        if (meter.gameObject.activeSelf) meter.Display(health.CurrentHealth, health.MaxHealth);
    }

    // 停用驱动时解除订阅并收起生命条。
    private void OnDisable()
    {
        if (health) health.Changed -= Refresh;
        if (meter) meter.gameObject.SetActive(false);
    }
}
