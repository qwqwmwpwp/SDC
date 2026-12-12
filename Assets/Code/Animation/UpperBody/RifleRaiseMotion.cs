using UnityEngine;

// 让上身片段、枪托轨迹与首发许可共用同一条可反向采样的时间轴。
public static class RifleRaiseMotion
{
    public const float FrameRate = 30f;
    public const int ContactFrame = 7, LastFrame = 9;
    public const float Duration = LastFrame / FrameRate;
    public const float ContactPhase = (float)ContactFrame / LastFrame;
    public const string TimeParameter = "RifleRaiseTime";

    // 抵肩之前平滑收拢枪托，片尾的两帧只让肩肘稳定下来。
    internal static float ShoulderWeight(float phase) =>
        Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(phase / ContactPhase));
}
