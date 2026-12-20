using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

// 在控制器布局验证通过后，从实际播放的片段提取交接特征。所有角色共享同一份数据。
internal static class FootTrackBaker
{
    private const int Intervals = 32;

    [Serializable]
    private sealed class Source
    {
        public string sourceGuid = "";
    }

    internal static void Synchronize(CharacterAnimationSet settings, AnimatorController controller)
    {
        string path = AssetDatabase.GetAssetPath(controller);
        string revision = $"1-{Intervals}-{AssetDatabase.GetAssetDependencyHash(path)}";
        if (settings.HasFootTracks(revision)) return;

        var tracks = new Vector4[CharacterMotionLayers.MotionCount][];
        var layers = controller.layers;
        var idle = (AnimationClip)layers[CharacterMotionLayers.Base].stateMachine.defaultState.motion;
        if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(idle)) is ConstantSupportClipImporter)
            tracks[(int)CharacterMotion.Idle] = Sample(idle);
        var tree = (BlendTree)layers[CharacterMotionLayers.Gait].stateMachine.defaultState.motion;
        foreach (var band in tree.children)
        {
            foreach (var child in ((BlendTree)band.motion).children)
            {
                if (child.motion is BlendTree arc)
                {
                    foreach (var part in arc.children)
                    {
                        var motion = part.threshold < 0f ? CharacterMotion.RunArcLeft :
                            part.threshold > 0f ? CharacterMotion.RunArcRight : CharacterMotion.RunForward;
                        tracks[(int)motion] = Sample((AnimationClip)part.motion);
                    }
                }
                else
                {
                    var motion = Direction(band.threshold > 0f, child.position);
                    tracks[(int)motion] = Sample((AnimationClip)child.motion);
                }
            }
        }

        // 可选动作按实有状态填表，未绑定的槽位不会沿用上个版本的数据。
        foreach (int layer in new[] { CharacterMotionLayers.Stop, CharacterMotionLayers.Turn })
        {
            foreach (var child in layers[layer].stateMachine.states)
            {
                var motion = (CharacterMotion)Enum.Parse(typeof(CharacterMotion), child.state.name);
                tracks[(int)motion] = Sample((AnimationClip)child.state.motion);
            }
        }

        settings.ReplaceFootTracks(revision, tracks);
        EditorUtility.SetDirty(settings);
        if (EditorUtility.IsPersistent(settings)) AssetDatabase.SaveAssetIfDirty(settings);
    }

    // 使用方向坐标而非子节点顺序，对应走跑混合树的六个方向。
    private static CharacterMotion Direction(bool run, Vector2 position)
    {
        if (position == Vector2.up) return run ? CharacterMotion.RunForward : CharacterMotion.WalkForward;
        if (position == Vector2.down) return run ? CharacterMotion.RunBackward : CharacterMotion.WalkBackward;
        if (position == Vector2.left) return run ? CharacterMotion.RunLeft : CharacterMotion.WalkLeft;
        if (position == Vector2.right) return run ? CharacterMotion.RunRight : CharacterMotion.WalkRight;
        if (position.x < 0f) return run ? CharacterMotion.RunForwardLeft : CharacterMotion.WalkForwardLeft;
        return run ? CharacterMotion.RunForwardRight : CharacterMotion.WalkForwardRight;
    }

    // 用源 FBX 的 Generic 骨架采样导入后的姿势，保留 FBX 外层的坐标和尺度校正。
    private static Vector4[] Sample(AnimationClip clip)
    {
        string path = AssetDatabase.GetAssetPath(clip);
        var source = JsonUtility.FromJson<Source>(File.ReadAllText(path));
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(source.sourceGuid));
        if (!prefab) throw new InvalidDataException($"无法找到 {path} 对应的脚步采样骨架。");
        var model = Object.Instantiate(prefab);
        model.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            if (!model.GetComponent<FootSupportChannels>()) model.AddComponent<FootSupportChannels>();
            var bones = model.GetComponentsInChildren<Transform>(true);
            var left = bones.FirstOrDefault(t => t.name == "foot_l");
            var right = bones.FirstOrDefault(t => t.name == "foot_r");
            if (!left || !right) throw new InvalidDataException($"{path} 的源骨架缺少左右脚。");
            var l = AnimationUtility.GetEditorCurve(clip, FootSupportClip.Left);
            var r = AnimationUtility.GetEditorCurve(clip, FootSupportClip.Right);
            var points = new Vector4[Intervals + 1];
            for (int i = 0; i <= Intervals; i++)
            {
                float time = clip.length * i / Intervals;
                clip.SampleAnimation(model, time);
                Vector3 delta = left.position - right.position;
                var sample = new Vector4(Mathf.Clamp01(l.Evaluate(time)), Mathf.Clamp01(r.Evaluate(time)), delta.z, delta.x);
                if (!float.IsFinite(sample.sqrMagnitude))
                    throw new InvalidDataException($"{path} 第 {i} 个脚步采样无效。");
                points[i] = sample;
            }
            return points;
        }
        finally
        {
            Object.DestroyImmediate(model);
        }
    }
}
