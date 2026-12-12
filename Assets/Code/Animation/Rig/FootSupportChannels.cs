using UnityEngine;

// 由基础层动画片段写入支撑权重，足部作业直接读取同一次求值的动画流。
[DisallowMultipleComponent]
public sealed class FootSupportChannels : MonoBehaviour
{
    [Range(0f, 1f)] public float leftSupport;
    [Range(0f, 1f)] public float rightSupport;
}
