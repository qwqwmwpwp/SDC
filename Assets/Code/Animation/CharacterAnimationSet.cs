using System;
using UnityEngine;

// 保存方向步态的速度和转速标定，状态的播放片段由 Animator Controller 持有。
[CreateAssetMenu(menuName = "SDC/Animation/Character Animation Set")]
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

    [Tooltip("瞄准移动可使用独立的走跑标定，留空时共用本资源。")]
    public CharacterAnimationSet aimLocomotion;

    // 用同一控制器内另一个公共相位片段替换指定步态。
    [Serializable]
    public struct GaitBinding
    {
        public CharacterMotion source;
        public CharacterMotion target;
    }

    [Tooltip("瞄准方向步态的状态替换，未登记的方向沿用原状态。")]
    public GaitBinding[] aimGaits = Array.Empty<GaitBinding>();

    // 在编辑器中提前检查角色实际使用的两组标定与方向映射。
    public void ValidateBindings()
    {
        GroundGaitSelector.Validate(this);
        if (aimLocomotion) GroundGaitSelector.Validate(aimLocomotion);
        BindAimGaits();
    }

    // 预先解析各方向覆盖，避免在逐帧选片时搜索配置。
    internal CharacterMotion?[] BindAimGaits()
    {
        if (aimGaits == null || aimGaits.Length == 0) return Array.Empty<CharacterMotion?>();
        var result = new CharacterMotion?[CharacterMotionLayers.GaitCount];
        foreach (var binding in aimGaits)
        {
            int slot = CharacterMotionLayers.GaitIndex(binding.source);
            if (slot < 0 || !CharacterMotionLayers.IsGait(binding.target) || result[slot].HasValue)
                throw new ArgumentException("瞄准移动的替换项必须为有效步态，每个来源只能登记一次。");
            result[slot] = binding.target;
        }
        return result;
    }
}
