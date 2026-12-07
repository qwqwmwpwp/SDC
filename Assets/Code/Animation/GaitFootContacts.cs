using UnityEngine;

// 保存同次烘焙得到的循环时长、步态相位和双脚支撑曲线。
public sealed class GaitFootContacts : ScriptableObject
{
    public float duration; // 烘焙片段的实际时长（秒）。
    public Vector4 commonMarkers; // 公共循环的左接地、右经过、右接地、左经过。
    public AnimationCurve left, right;

    // 按地面步态的公共归一化进度读取双脚支撑权重。
    public Vector2 Evaluate(float phase) => new Vector2(left.Evaluate(phase), right.Evaluate(phase));
}
