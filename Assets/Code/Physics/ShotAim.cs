using UnityEngine;

// 仅使用几何量，动画作业、实际发射和主机复核都能直接调用。sight 为单位视向。
internal static class ShotAim
{
    // 复用原主机规则，枪口只允许在胸口视向平面后留 10 厘米误差。
    internal static bool MuzzleInFront(Vector3 barrel, Vector3 sight) => Vector3.Dot(barrel, sight) > -0.1f;

    // 限制整发中心方向，保留近处由第三人称视差产生的夹角。
    internal static bool AllowsDirection(Vector3 sight, Vector3 forward) => Vector3.Dot(sight, forward) >= 0.4f;

    // 胸前不足 0.8 米或偏出 45° 时平行瞄准。动画从枪托预留枪长，开火直接从最终枪口计算。
    // 用本帧胸口判断近点，避免拿上帧已经转过的枪口反过来驱动本帧姿态。
    internal static Vector3 Resolve(Vector3 sight, Vector3 fromChest, Vector3 toTarget, float barrelLength = 0f)
    {
        if (sight.sqrMagnitude < 1e-8f) return toTarget.normalized;
        float depth = Vector3.Dot(fromChest, sight);
        if (depth < 0.8f || 2f * depth * depth < fromChest.sqrMagnitude) return sight;
        float distance = toTarget.magnitude;
        if (distance <= barrelLength + 0.001f) return sight;
        Vector3 forward = toTarget / distance;
        return AllowsDirection(sight, forward) && WithinOffset(Divergence(forward, sight), distance - barrelLength)
            ? forward : sight;
    }

    // 单位视线与弹道夹角的正弦，乘以射程得到横向偏差。
    internal static float Divergence(Vector3 forward, Vector3 sight) => Vector3.Cross(forward, sight).magnitude;

    // 弹道与视线的间距随射程增长。散布基于该发中心轴单独复核，不重复计入视线偏差。
    private static bool WithinOffset(float divergence, float distance) => divergence * distance <= 1.25f + 0.03f * distance;

    // 保留网络端原有的半度余量。
    internal static float SpreadDot(float degrees) => Mathf.Cos((degrees + 0.5f) * Mathf.Deg2Rad);

    // 本机命中与主机逐颗复核使用同一组几何条件。
    internal static bool AllowsContact(float divergence, float distance, Vector3 forward, Vector3 direction, float minDot) =>
        distance >= 0.0001f && WithinOffset(divergence, distance) && Vector3.Dot(forward, direction) >= minDot;
}
