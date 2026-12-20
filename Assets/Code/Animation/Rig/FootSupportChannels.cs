using UnityEngine;

// 支撑权重随基础、步态、跑停和掉头姿势一起混合，足部作业读取同一次求值的动画流。
[DisallowMultipleComponent]
public sealed class FootSupportChannels : MonoBehaviour
{
    [Range(0f, 1f)] public float leftSupport;
    [Range(0f, 1f)] public float rightSupport;
}
