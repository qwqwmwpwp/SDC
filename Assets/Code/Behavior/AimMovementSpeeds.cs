using System;
using UnityEngine;

// 保存本角色的瞄准速度配置和当前拥有覆盖权的登记编号。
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
    [NonSerialized] private ulong sequence;
    [NonSerialized] private ulong active;

    // 登记新占用者并返回本次覆盖的唯一句柄。
    internal ulong Apply()
    {
        active = ++sequence;
        return active;
    }

    // 清空调用者自己的句柄，过期句柄不能撤销后来者的覆盖。
    internal void Release(ref ulong handle)
    {
        if (handle == active) active = 0;
        handle = 0;
    }

    // 按本帧走跑输入读取有效值，未覆盖的字段实时继承基础配置。
    internal float Resolve(bool walking, float baseSpeed)
    {
        var field = walking ? walk : run;
        return active != 0 && field.enabled ? field.value : baseSpeed;
    }
}
