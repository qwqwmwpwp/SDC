using System;
using UnityEngine;

// 保存方向步态的速度和转速标定，状态的播放片段由 Animator Controller 持有。
[CreateAssetMenu(menuName = "Animation/Character Animation Set")]
public sealed class CharacterAnimationSet : ScriptableObject
{
    // 标定一个走跑档位的前后、横移速度和两侧转速。
    [Serializable]
    public sealed class DirectionalGaits
    {
        [Min(0.01f)] public float forwardSpeed, backwardSpeed, sideSpeed;
        [Min(0.01f)] public float leftTurnRate, rightTurnRate;
    }

    public DirectionalGaits walk, run;
}
