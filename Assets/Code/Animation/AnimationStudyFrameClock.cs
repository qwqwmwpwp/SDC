#if UNITY_EDITOR
using System;
using UnityEngine;

// 在独立的临时对象上通知研究工具读取本画面帧的最终状态。
[DefaultExecutionOrder(30000)]
public sealed class AnimationStudyFrameClock : MonoBehaviour
{
    public event Action Sample;

    // 在角色和动画完成更新后触发本帧的只读采样。
    private void LateUpdate()
    {
        Sample?.Invoke();
    }
}
#endif
