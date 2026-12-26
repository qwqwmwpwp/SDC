using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Tracks = CharacterAnimationSet.InjuryTracks;

// 按共用同一份标定的全部预制体核对受击区。仅保留简单倾斜无法覆盖的部位。
internal static class InjuryTrackBaker
{
    private sealed class RegionSamples
    {
        internal Vector3[] Centers;
        internal int Contributors;
        internal float RadiusSquared;
        internal bool NeedsTrack;
    }

    internal static Tracks[] Bake(List<ActorModel> models, AnimationClip[] clips)
    {
        var root = new GameObject("受击区标定") { hideFlags = HideFlags.HideAndDontSave };
        root.SetActive(false);
        try
        {
            var samples = clips.Select(_ => new SortedDictionary<HitRegion, RegionSamples>()).ToArray();
            foreach (var model in models)
            {
                var copy = UnityEngine.Object.Instantiate(model, root.transform, false);
                var animator = copy.GetComponentInChildren<Animator>(true);
                var hits = copy.GetComponentsInChildren<CharacterHurtbox>(true);
                for (int i = 0; i < clips.Length; ++i)
                    Sample(animator.gameObject, hits, clips[i], i, samples[i]);
            }
            return samples.Select(Combine).ToArray();
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    // 在静止的角色根下采样实际碰撞体中心，直接读取变换，不依赖物理世界同步。
    private static void Sample(GameObject skeleton, CharacterHurtbox[] hits, AnimationClip clip, int slot,
        SortedDictionary<HitRegion, RegionSamples> parts)
    {
        int steps = Mathf.CeilToInt(clip.length * 10f);
        var probes = hits.Select(hit =>
        {
            if (!parts.TryGetValue(hit.Region, out var part))
                parts.Add(hit.Region, part = new RegionSamples { Centers = new Vector3[steps + 1] });
            part.Contributors++;
            Vector3 center = hit.GetComponent<Collider>() switch
            {
                SphereCollider sphere => sphere.center,
                CapsuleCollider capsule => capsule.center,
                BoxCollider box => box.center,
                _ => throw new InvalidOperationException($"无法标定受击区 {hit.name}。")
            };
            return (hit.Region, hit.transform, center, part);
        }).ToArray();

        // 以 30 Hz 检查超差，修正轨迹每 0.1 秒取一个端点。卧地沿用倒下片段的末帧。
        for (int i = 0; i <= steps * 3; ++i)
        {
            float phase = (float)i / (steps * 3);
            clip.SampleAnimation(skeleton, phase * clip.length);
            foreach (var probe in probes)
            {
                var point = probe.transform.TransformPoint(probe.center);
                if (!CombatBodyCalibration.Sample(slot, phase, probe.Region, point, out var local, out var radius))
                    probe.part.NeedsTrack = true;
                if (!float.IsFinite(radius)) throw new InvalidOperationException($"{clip.name} 的受击区位置无效。");
                probe.part.RadiusSquared = Mathf.Max(probe.part.RadiusSquared, radius);
                if (i % 3 == 0) probe.part.Centers[i / 3] += local;
            }
        }
    }

    // 四肢各有两段受击区。取各段与各外观的共同中心，避免皮肤选择影响判定。
    private static Tracks Combine(SortedDictionary<HitRegion, RegionSamples> samples)
    {
        var parts = new List<Tracks.Part>();
        float radiusSquared = 0f;
        foreach (var pair in samples)
        {
            var part = pair.Value;
            if (!part.NeedsTrack) continue;
            for (int i = 0; i < part.Centers.Length; ++i) part.Centers[i] /= part.Contributors;
            parts.Add(new Tracks.Part { region = pair.Key, centers = part.Centers });
            radiusSquared = Mathf.Max(radiusSquared, part.RadiusSquared);
        }
        return new Tracks { parts = parts.ToArray(), radiusSquared = radiusSquared };
    }
}
