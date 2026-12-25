using System;
using UnityEngine;
using UnityEngine.UI;

// 在背包健康页显示所属角色的总生命和七部位完好度。
[DisallowMultipleComponent]
public sealed class CharacterHealthPanel : MonoBehaviour
{
    // 将同一部位的健康图、受伤图和读数绑定至角色的稳定部位编号。
    [Serializable]
    private struct Part
    {
        public HitRegion region;
        public Image body;
        public Sprite healthy;
        public Sprite injured;
        public HealthMeter meter;
    }

    [SerializeField] private HealthMeter total;
    [SerializeField] private Part[] parts;
    private CharacterHealth health;

    // 由战场在背包停用时换绑，健康页只在可见期间订阅。
    internal void Bind(Player owner) => health = owner ? owner.GetComponent<CharacterHealth>() : null;

    // 每次打开页签时重读所属角色，补齐关闭期间发生的伤势。
    private void OnEnable()
    {
        if (!health || !health.isActiveAndEnabled) return;
        health.Changed += Refresh;
        Refresh();
    }

    // 关闭页签时结束本次健康订阅。
    private void OnDisable()
    {
        if (health) health.Changed -= Refresh;
    }

    // 用同一次结算的完好度选择各部位切片并同步读数。
    private void Refresh()
    {
        total.Display(health.CurrentHealth, health.MaxHealth);
        foreach (var part in parts)
        {
            float integrity = health.GetIntegrity(part.region, out float capacity);
            part.body.sprite = integrity < capacity ? part.injured : part.healthy;
            part.meter.Display(integrity, capacity);
        }
    }
}
