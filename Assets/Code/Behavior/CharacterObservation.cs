using UnityEngine;

// 保存角色最近一次发布的位置与观察点，供其他角色独立读取。
internal readonly struct CharacterObservation
{
    internal readonly Vector3 Feet;
    internal readonly Vector3 Target;

    // 将脚底位置与对应的观察点保存为同一份快照。
    private CharacterObservation(Vector3 feet, Vector3 target)
    {
        Feet = feet;
        Target = target;
    }

    // 观察点只读核准位置与倒地阶段，房主是否加载了模型不影响 AI 视线。
    internal static CharacterObservation Capture(Vector3 feet, float? fallFraction) =>
        new CharacterObservation(feet, feet + Vector3.up * Mathf.Lerp(1.15f, 0.3f, fallFraction ?? 0f));
}
