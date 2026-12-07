using System;
using UnityEngine;

// 保存步态的标定和接触曲线，状态的播放片段由 Animator Controller 持有。
[CreateAssetMenu(menuName = "Animation/Character Animation Set")]
public sealed class CharacterAnimationSet : ScriptableObject
{
    // 保存待机循环的左右脚接触曲线。
    [Serializable]
    public sealed class IdleMotion
    {
        public AnimationCurve left, right;

        // 在待机自己的播放进度读取两只脚的支撑权重。
        internal Vector2 Contacts(float phase) => new Vector2(left.Evaluate(phase), right.Evaluate(phase));
    }

    // 标定一个走跑档位的前后、横移速度和两侧转速。
    [Serializable]
    public sealed class DirectionalGaits
    {
        [Min(0.01f)] public float forwardSpeed, backwardSpeed, sideSpeed;
        [Min(0.01f)] public float leftTurnRate, rightTurnRate;
    }

    public IdleMotion idle;
    public DirectionalGaits walk, run;
}
