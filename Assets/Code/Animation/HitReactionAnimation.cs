using System;
using UnityEngine;

// 局部受击不占用步态标定槽。名字同时用于状态与导入片段。
public enum HitMotion { HitFront, HitBack, HitLeft, HitRight, HitAbdomen, HitHead }

public static class HitReactionLayer
{
    public const int Index = CharacterMotionLayers.Count;
    public const string Name = "Hit Reaction";
    internal static readonly string[] Names = Enum.GetNames(typeof(HitMotion));
    internal static readonly int[] Hashes = Array.ConvertAll(Names, n => Animator.StringToHash(Name + "." + n));

    // 与肩颈关键姿势共用归一化时间。最后一次反向摆动很小，首尾严格回到基础姿势。
    internal static readonly AnimationCurve Bend = new AnimationCurve(
        new Keyframe(0f, 0f), new Keyframe(.125f, .65f), new Keyframe(.25f, 1f),
        new Keyframe(.5f, .38f), new Keyframe(.75f, -.09f), new Keyframe(1f, 0f));
    public static int KeyCount => Bend.length;
    public static float KeyPhase(int key) => Bend[key].time;
}

// 一次只保留一个受击目标。直接读取动画层的播放相位，不另开受击计时器。
internal struct HitReactionAnimation
{
    private HitMotion motion;
    private float length, fade, weight, fromWeight, strength, shoulderScale;
    private Vector3 bend, fromBend, targetBend;

    internal Vector3 Apply(AnimationPlayback playback, ReactionDemand? reaction, float delta)
    {
        float phase = length > 0f ? playback.HitPhase() : 0f;
        if (phase >= 1f) Clear(playback);
        if (reaction is ReactionDemand hit && hit.Strength > 0f)
        {
            var next = Select(hit);
            float duration = playback.HitDuration(next);
            if (duration > 0f)
            {
                var nextBend = Torso(hit);
                float scale = hit.Region is HitRegion.LeftLeg or HitRegion.RightLeg ? .3f : 1f;
                // 同侧腿、手臂和侧向胸击可能选中相同片段。只合并峰前姿态接近的冲击。
                if (length > 0f && motion == next && phase < HitReactionLayer.KeyPhase(2) &&
                    scale == shoulderScale && (targetBend - nextBend).sqrMagnitude < 9f)
                {
                    strength = Mathf.Max(strength, hit.Strength);
                }
                else
                {
                    fade = length > 0f ? Mathf.Min(.04f, duration * .2f) : 0f;
                    fromBend = bend;
                    fromWeight = weight;
                    motion = next;
                    strength = hit.Strength;
                    shoulderScale = scale;
                    targetBend = nextBend;
                    length = duration;
                    playback.StartHit(motion, fade);
                    phase = 0f;
                }
            }
        }
        if (length <= 0f) return Vector3.zero;

        // 当前帧的 Animator 尚未求值，按它即将前进的步长提交同一帧的约束。
        phase = Mathf.Clamp01(phase + delta / length);
        float blend = fade > 0f ? Mathf.Clamp01(phase * length / fade) : 1f;
        weight = Mathf.Lerp(fromWeight, strength * shoulderScale, blend);
        playback.SetHitWeight(weight);
        bend = Vector3.Lerp(fromBend, targetBend * (strength * HitReactionLayer.Bend.Evaluate(phase)), blend);
        return bend;
    }

    internal void Clear(AnimationPlayback playback)
    {
        if (length <= 0f) return;
        playback.SetHitWeight(0f);
        this = default;
    }

    // 受击方向沿弹道前进，正 X 表示从角色左侧入射。四肢按实际命中侧选片。
    private static HitMotion Select(in ReactionDemand hit) => hit.Region switch
    {
        HitRegion.Head => HitMotion.HitHead,
        HitRegion.Abdomen => HitMotion.HitAbdomen,
        HitRegion.LeftArm or HitRegion.LeftLeg => HitMotion.HitLeft,
        HitRegion.RightArm or HitRegion.RightLeg => HitMotion.HitRight,
        _ when Mathf.Abs(hit.Direction.x) > Mathf.Abs(hit.Direction.z) =>
            hit.Direction.x > 0f ? HitMotion.HitLeft : HitMotion.HitRight,
        _ => hit.Direction.z > 0f ? HitMotion.HitBack : HitMotion.HitFront
    };

    // 以角色局部轴表示小角度冲量。腹部收拢，腿部只轻微侧倾，落脚仍由步态和脚部 IK 决定。
    private static Vector3 Torso(in ReactionDemand hit)
    {
        float side = Mathf.Clamp(hit.Lateral * 4f, -1f, 1f);
        if (hit.Region is HitRegion.LeftLeg or HitRegion.RightLeg)
            return new Vector3(2f, 0f, hit.Region == HitRegion.LeftLeg ? 4f : -4f);
        var direction = hit.Direction;
        float pitch = hit.Region == HitRegion.Abdomen ? 8f : 7f * direction.z;
        return new Vector3(pitch, -side * direction.z * 4f, -direction.x * 6f + side * 2f);
    }
}
