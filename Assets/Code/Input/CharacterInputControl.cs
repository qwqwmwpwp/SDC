using UnityEngine;

// 每轮合并一份操作意愿，输入撤销同时作废尚未交接的操作。
internal sealed class CharacterInputControl
{
    private readonly CharacterInputPipeline[] pipelines;
    private CharacterInputFrame input;
    private bool interruptPose, waitForRelease;
    internal ref readonly CharacterInputFrame Frame => ref input;
    internal bool Active { get; private set; }
    internal bool AllowsWeapon => Active && !input.WeaponInputBlocked;

    // 输入源仅负责采集，不需要装备、模型或行为实例。
    internal CharacterInputControl(CharacterInputPipeline[] pipelines) => this.pipelines = pipelines;

    // 恢复采集，停用前按住的操作仍需松开。
    internal void Enable() => Active = true;

    // 每次从空白帧开始，保留撤销期间的原始按住状态以识别真正的松开。
    internal void Collect(Vector3 forward, FrameToken token)
    {
        if (!Active) return;
        input = default;
        foreach (var pipeline in pipelines)
        {
            if (!pipeline || !pipeline.isActiveAndEnabled) continue;
            // 逐条合并，后续管线可读取前序输入。停用时丢弃旧调用的写入，保留同步撤销。
            var next = input;
            pipeline.Collect(forward, ref next);
            if (!Active || !token.IsRunning) return;
            next.WeaponInputBlocked |= input.WeaponInputBlocked;
            input = next;
        }

        if (input.WeaponInputBlocked) waitForRelease = input.FireHeld;
        else if (!input.FireHeld || input.FirePressed) waitForRelease = false;
        if (waitForRelease) input.FireHeld = input.FirePressed = false;
    }

    // 输入源停用、换装或窗口打开时，当帧立即撤回许可。
    internal void CancelWeaponInput()
    {
        if (!Active) return;
        interruptPose = input.WeaponInputBlocked = true;
        WaitForRelease();
    }

    // 无可用操作对象时屏蔽持续按住，避免恢复控制后自动使用新对象。
    internal void WaitForRelease() => waitForRelease |= input.FireHeld;

    // 中断可能来自采集前后任一时刻，每次只交给一次姿态更新。
    internal bool TakePoseInterrupt()
    {
        bool value = interruptPose;
        interruptPose = false;
        return value;
    }

    // 清除上一轮输入，重新启用时等待一次明确的按下或松开。
    internal void Stop()
    {
        Active = interruptPose = false;
        waitForRelease = true;
        input = default;
    }
}
