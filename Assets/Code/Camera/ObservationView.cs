using System;
using UnityEngine;

// 选择当前画面的观察位置，供角色按距离调整姿态精度。
internal static class ObservationView
{
    private static Behaviour owner;
    private static Func<Camera> readOutput;
    private static Camera mainView;
    private static int mainViewFrame = -1;

    // 登记活动镜头的实际输出；镜头切换后旧来源可以独立退出。
    internal static void Register(Behaviour source, Func<Camera> output)
    {
        owner = source;
        readOutput = output;
    }

    // 只撤回同一个来源的登记。
    internal static void Unregister(Behaviour source)
    {
        if (owner != source) return;
        owner = null;
        readOutput = null;
    }

    // 优先取活动输出的位置，同一帧的后备主相机查询由所有角色共享。
    internal static Vector3? ReadPosition()
    {
        Camera view = owner && owner.isActiveAndEnabled ? readOutput() : null;
        if (view && view.isActiveAndEnabled) return view.transform.position;
        if (mainViewFrame != Time.frameCount)
        {
            mainView = Camera.main;
            mainViewFrame = Time.frameCount;
        }
        return mainView && mainView.isActiveAndEnabled ? mainView.transform.position : (Vector3?)null;
    }
}
