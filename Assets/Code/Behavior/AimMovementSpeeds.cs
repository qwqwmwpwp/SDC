using System;
using UnityEngine;

// 保存角色瞄准时可独立继承或覆盖的走跑速度。
[Serializable]
public sealed class AimMovementSpeeds
{
    // 一个速度字段可继承基础值，也可显式覆盖为零。
    [Serializable]
    private struct SpeedOverride
    {
        public bool enabled;
        [Min(0f)] public float value;
    }

    [SerializeField] private SpeedOverride walk = default;
    [SerializeField] private SpeedOverride run = default;

    // 运行时只修改本实例的两档覆盖，空值恢复继承，零表示该档停止。
    public void Set(float? walkSpeed, float? runSpeed)
    {
        walk = Override(walkSpeed);
        run = Override(runSpeed);
    }

    // 过滤无效值，避免把非法速度传入刚体。
    private static SpeedOverride Override(float? speed) => new SpeedOverride
    {
        enabled = speed.HasValue,
        value = speed > 0f && !float.IsInfinity(speed.Value) ? speed.Value : 0f
    };

    // 只读取当前档位，显式为零和未启用分别处理。
    internal bool TryRead(bool walking, out float speed)
    {
        var selected = walking ? walk : run;
        speed = selected.value;
        return selected.enabled;
    }
}
