using System;
using UnityEngine;

// 移动混合树的速度标尺。动作和方向映射由控制器统一持有。
[CreateAssetMenu(menuName = "SDC/Animation/Character Animation Set")]
public sealed class CharacterAnimationSet : ScriptableObject
{
    // 用局部侧向比例在纵向和横移速度间插值，单位为米/秒。
    [Serializable]
    public class DirectionalGaits
    {
        [Min(0.01f)] public float forwardSpeed, backwardSpeed, sideSpeed;

        // 方向只参与标定，不改变角色的实际运动。
        internal float Reference(Vector2 direction)
        {
            float x = Mathf.Abs(direction.x);
            float lateral = x / Mathf.Max(0.001f, x + Mathf.Abs(direction.y));
            return Mathf.Lerp(direction.y < 0f ? backwardSpeed : forwardSpeed, sideSpeed, lateral);
        }
    }

    // 只有跑步使用弧线片段，左右标尺为度/秒。
    [Serializable]
    public sealed class RunningGaits : DirectionalGaits
    {
        [Min(0.01f)] public float leftTurnRate, rightTurnRate;
    }

    public DirectionalGaits walk;
    public RunningGaits run;

    // 导入与运行时使用同一套速度有效性检查。
    public void ValidateBindings()
    {
        if (walk == null || run == null || !(walk.forwardSpeed > 0f && walk.sideSpeed > 0f &&
            walk.backwardSpeed > 0f && run.forwardSpeed > walk.forwardSpeed &&
            run.sideSpeed > walk.sideSpeed && run.backwardSpeed > walk.backwardSpeed &&
            run.leftTurnRate > 0f && run.rightTurnRate > 0f))
            throw new ArgumentException("步态速度和弧线转速必须为正，跑步各方向标定速度必须大于行走。");
    }
}
