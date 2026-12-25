using System;
using UnityEngine;

// 每轮合并一份操作意愿，输入撤销同时作废尚未交接的操作。
internal sealed class CharacterInputControl
{
    private readonly Player owner;
    private readonly CharacterInputPipeline[] pipelines;
    private readonly (CharacterInputPipeline source, ViewIntent intent)[] views;
    private readonly LocalRoleBackpack backpack;
    private int viewCount;
    private CharacterInputSetup setup;
    private bool replacing, menuBlocked;
    private CharacterInputFrame input;
    private bool interruptPose, waitForRelease;
    internal ref readonly CharacterInputFrame Frame => ref input;
    internal bool Active { get; private set; }
    internal bool ActionRevoked { get; private set; }
    internal bool AllowsWeapon => Active && !input.WeaponInputBlocked;
    internal bool Browsing => backpack && backpack.IsOpen;
    internal bool HasOpenWindow => menuBlocked || Browsing;
    internal uint SourceVersion { get; private set; }
    internal ReadOnlySpan<(CharacterInputPipeline source, ViewIntent intent)> Views => views.AsSpan(0, viewCount);

    // 运行时按预制体顺序装配。替换不回写序列化引用，视角也不再维护第二份管线列表。
    internal CharacterInputControl(Player owner, CharacterInputPipeline[] sources)
    {
        this.owner = owner;
        // 远端副本仍要禁用预制体上的输入源，但不参与本地采集和替换。
        if (owner.DrivesActions)
        {
            backpack = owner.GetComponent<LocalRoleBackpack>();
            pipelines = (CharacterInputPipeline[])sources.Clone();
            views = new (CharacterInputPipeline, ViewIntent)[sources.Length];
        }
        else
        {
            pipelines = sources;
            views = Array.Empty<(CharacterInputPipeline, ViewIntent)>();
        }
    }

    internal void Bind(in CharacterInputSetup scene)
    {
        setup = scene;
        menuBlocked = scene.Local;
        foreach (var source in pipelines)
            if (source) source.enabled = owner.DrivesActions && source.Bind(scene);
    }

    internal void SetMenuOpen(bool open)
    {
        if (menuBlocked == open) return;
        menuBlocked = open;
        if (open) owner.CancelWeaponInput();
    }

    internal CharacterInputPipeline SourceAt(int slot) =>
        (uint)slot < (uint)pipelines.Length ? pipelines[slot] : null;

    internal bool Contains(CharacterInputPipeline source) => Array.IndexOf(pipelines, source) >= 0;

    // 槽位只替换同角色输入，不转移联机权限。新来源从下次采集起生效，旧来源的动作立即失效。
    internal bool TryReplace(int slot, CharacterInputPipeline next)
    {
        if (replacing || (uint)slot >= (uint)pipelines.Length || !Active || !owner.DrivesActions || owner.IsDead)
            return false;
        if (!ReferenceEquals(next, null) && !next) return false;
        var previous = pipelines[slot];
        if (previous == next) return !next || next.isActiveAndEnabled;
        if (next && (next.gameObject != owner.gameObject || Contains(next))) return false;
        replacing = true;
        try
        {
            if (next)
            {
                // 初始 AI 只给敌人；显式接管允许主机的本机角色使用 AI，不给副本开放输入。
                var binding = new CharacterInputSetup(owner.IsLocal || owner.ActorId == 0, owner.IsAuthority,
                    setup.Camera, setup.Actors, setup.PatrolPoints);
                if (!next.Bind(binding)) return false;
                next.enabled = true;
                if (!next.isActiveAndEnabled) return false;
            }
            SourceVersion++;
            ClearViews();
            input = default;
            waitForRelease = true;
            pipelines[slot] = next;
            if (previous) previous.enabled = false;
            owner.CancelWeaponInput();
            return true;
        }
        finally { replacing = false; }
    }

    // 开包立即撤销该角色的武器操作。订阅跟随角色，不跟随可替换的键鼠输入源。
    internal void Enable()
    {
        if (Active) return;
        Active = true;
        if (!backpack) return;
        backpack.WindowOpened += owner.CancelWeaponInput;
        if (backpack.IsOpen) owner.CancelWeaponInput();
    }

    private void ClearViews()
    {
        Array.Clear(views, 0, views.Length);
        viewCount = 0;
    }

    // 每次从空白帧开始，保留撤销期间的原始按住状态以识别真正的松开。
    internal void Collect(Vector3 forward, FrameToken token, bool controlled)
    {
        if (!Active) return;
        var version = SourceVersion;
        viewCount = 0;
        input = default;
        ActionRevoked = false;
        // 菜单接管整个角色的输入，换源不能绕过。恢复时持有的旧扳机必须先松开。
        if (menuBlocked)
        {
            input.HasLocalControl = true;
            input.WeaponInputBlocked = true;
            waitForRelease = true;
            return;
        }
        input.WeaponInputBlocked = Browsing;
        foreach (var pipeline in pipelines)
        {
            if (!pipeline || !pipeline.isActiveAndEnabled) continue;
            // 逐条合并，后续管线可读取前序输入。停用时丢弃旧调用的写入，保留同步撤销。
            var next = input;
            // 每次采集只接收本次写入的观察意图，未提供时不沿用上一轮。
            pipeline.View = default;
            pipeline.Collect(forward, ref next);
            if (!Active || !token.IsRunning || version != SourceVersion) return;
            // 保留最先写入扳机边沿的来源，后续只补视线或移动的管线不能取代它。
            if (next.FirePressed ? !input.FirePressed : next.FireHeld && !input.FireHeld)
                next.Trigger = new ShotTrigger(pipeline, version);
            next.WeaponInputBlocked |= input.WeaponInputBlocked;
            input = next;
            if (pipeline && pipeline.isActiveAndEnabled && pipeline.View.HasValue)
                views[viewCount++] = (pipeline, pipeline.View);
        }

        // 受控期间继续看真实扳机。硬直只撤销武器操作，移动与视角采样保留。
        input.WeaponInputBlocked |= controlled || menuBlocked;
        if (input.WeaponInputBlocked) waitForRelease = input.HasLocalControl && input.FireHeld;
        else if (!input.FireHeld || input.FirePressed) waitForRelease = false;
        if (waitForRelease) input.FireHeld = input.FirePressed = false;
    }

    // 切枪在选槽意愿到达时即打断旧动作，允许继续瞄准和改选。
    internal void RevokeAction()
    {
        if (!Active) return;
        ActionRevoked = true;
        WaitForRelease();
        input.FireHeld = input.FirePressed = input.ReloadPressed = false;
    }

    // 输入源停用或窗口打开时，当帧立即撤回许可。
    internal void CancelWeaponInput()
    {
        if (!Active) return;
        interruptPose = input.WeaponInputBlocked = true;
        WaitForRelease();
    }

    // 无可用操作对象时屏蔽持续按住，避免恢复控制后自动使用新对象。
    internal void WaitForRelease() => waitForRelease |= input.HasLocalControl && input.FireHeld;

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
        if (Active && backpack) backpack.WindowOpened -= owner.CancelWeaponInput;
        Active = interruptPose = false;
        ClearViews();
        waitForRelease = true;
        input = default;
    }
}
