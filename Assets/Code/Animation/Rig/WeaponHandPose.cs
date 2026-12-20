using System;
using UnityEngine;

// 同一握法可供多把武器共用。路径从各自腕骨开始，资产中不保存角色实例。
[CreateAssetMenu(menuName = "SDC/Animation/Weapon Hand Pose")]
public sealed class WeaponHandPose : ScriptableObject
{
    [SerializeField] private Finger[] left = Array.Empty<Finger>();
    [SerializeField] private Finger[] right = Array.Empty<Finger>();

    [Serializable]
    private struct Finger
    {
        public string path;
        public Quaternion rotation;
    }

    internal readonly struct Binding
    {
        private readonly Transform[] bones;
        private readonly Finger[] pose;

        internal Binding(WeaponHandPose source, Transform wrist, bool isLeft)
        {
            pose = isLeft ? source.left : source.right;
            bones = new Transform[pose.Length];
            for (int i = 0; i < pose.Length; ++i)
                if (!string.IsNullOrEmpty(pose[i].path))
                    bones[i] = wrist.Find(pose[i].path);
        }

        // 使用本帧动画输出作为松手姿势，缺少个别指节的模型仍可握持。
        internal void Apply(float weight)
        {
            if (weight <= 0f || bones == null) return;
            for (int i = 0; i < bones.Length; ++i)
            {
                var bone = bones[i];
                if (!bone) continue;
                var rotation = pose[i].rotation;
                bone.localRotation = weight >= 1f ? rotation : Quaternion.Slerp(bone.localRotation, rotation, weight);
            }
        }
    }
}
