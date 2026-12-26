using System;
using UnityEngine;

// 同一控制器下各角色共用的速度标尺、动作时序与脚步采样。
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

    // 编辑器从片段生成，运行时仅读取。每个角色独立维护当前动作和播放进度。
    [SerializeField, HideInInspector] private InjuryMotionTiming[] injuryTimings;
    [SerializeField, HideInInspector] private InjuryTracks[] injuryTracks;
    [SerializeField, HideInInspector] private float gaitStartPhase;
    [SerializeField, HideInInspector] private float gaitRightContactPhase;
    [SerializeField, HideInInspector] private RunStopTiming[] runStops;
    [SerializeField, HideInInspector] private RunTurnTiming[] runTurns;

    internal InjuryMotionTiming[] InjuryTimings => injuryTimings;
    internal float GaitStartPhase => gaitStartPhase;
    internal float GaitRightContactPhase => gaitRightContactPhase;
    internal RunStopTiming[] RunStops => runStops;
    internal RunTurnTiming[] RunTurns => runTurns;

    // 与受伤时序使用相同的四个槽位。未超差的部位没有采样数组。
    [Serializable]
    public struct InjuryTracks
    {
        [Serializable]
        public struct Part
        {
            public HitRegion region;
            public Vector3[] centers;
        }

        public Part[] parts;
        public float radiusSquared;
    }

    internal InjuryTracks TracksFor(in BodyProgress progress)
    {
        int slot = (int)InjuryMotionTiming.Slot(progress.Stage, progress.FaceDown);
        return injuryTracks != null && slot < injuryTracks.Length ? injuryTracks[slot] : default;
    }

    // 以动作编号直接索引，未使用的编号留空。每条轨迹包含相位 0 和 1 两个端点。
    [Serializable]
    private struct Track
    {
        public Vector4[] points;
    }

    [SerializeField, HideInInspector] private Track[] footTracks;

    // 返回共享只读数据。xy 为双脚承重，zw 为左脚相对右脚的前后、横向距离（米）。
    public Vector4[] FootTrack(CharacterMotion motion)
    {
        int index = (int)motion;
        if (footTracks == null || (uint)index >= footTracks.Length) return null;
        var points = footTracks[index].points;
        return points != null && points.Length >= 2 ? points : null;
    }

#if UNITY_EDITOR
    // 与脚步轨迹共用动作编号。旧版整图缓存没有分片版本，首次校验会重烘一次。
    [SerializeField, HideInInspector] private string[] footTrackRevisions;

    public Vector4[] CachedFootTrack(CharacterMotion motion, string revision)
    {
        int index = (int)motion;
        return footTrackRevisions != null && (uint)index < footTrackRevisions.Length &&
            footTrackRevisions[index] == revision ? FootTrack(motion) : null;
    }

    // 一次替换完整的轨迹表，避免中途失败时混入不同版本的采样。
    public void ReplaceFootTracks(Vector4[][] tracks, string[] revisions)
    {
        footTracks = Array.ConvertAll(tracks, points => new Track { points = points });
        footTrackRevisions = revisions;
    }
#endif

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
