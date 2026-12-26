using System.Collections.Generic;
using UnityEngine;

// 本机的操作者、摄像机和模型范围。房主与普通客机使用同一条视图路径。
internal sealed class BattleClient
{
    private readonly ShoulderCameraRig camera;
    private readonly BattleUI ui;
    private readonly ActorVisibility visibility;
    private readonly List<Player> actors;
    private readonly float radius;
    private Player target;
    private uint watchId;
    internal Player Local { get; private set; }

    internal BattleClient(ShoulderCameraRig camera, BattleUI ui, LobbyAssets catalog,
        Transform staging, List<Player> actors, float radius)
    {
        this.camera = camera;
        this.ui = ui;
        this.actors = actors;
        this.radius = radius;
        visibility = new ActorVisibility(catalog, staging);
    }

    internal void Prepare(Player actor, LocalRoleBackpack backpack)
    {
        if (actor.IsLocal)
        {
            Local = target = actor;
            actor.Record.ObservationRadius = radius;
            visibility.BindLocal(actor);
            if (backpack && actor.Inventory != null) backpack.Bind(actor.Inventory.Role, actor.Inventory);
            Refresh();
        }
        else if (target) visibility.Refresh(actor, target.InteractionPosition, radius);
    }

    internal void Activate(Player actor)
    {
        if (actor.IsLocal)
        {
            camera.Bind(actor);
            ui.Bind(actor);
            Refresh();
        }
        else if (target) visibility.Refresh(actor, target.InteractionPosition, radius);
    }

    internal void Refresh()
    {
        if (!Local && watchId != 0 && (!target || target.ActorId != watchId))
        {
            foreach (var actor in actors)
                if (actor && actor.ActorId == watchId && actor.isActiveAndEnabled)
                {
                    target = actor;
                    camera.Bind(target);
                    break;
                }
        }
        if (!target) return;
        var center = target.InteractionPosition;
        foreach (var actor in actors)
            if (actor && actor != Local) visibility.Refresh(actor, center, radius);
    }

    internal void Forget(Player actor)
    {
        if (actor == Local) Close();
        else if (actor == target)
        {
            target = null;
            camera.Bind(null);
        }
        visibility.Forget(actor);
    }

    // 订阅可能晚于观战命令，等副本实际到达再交给镜头，绝不更改其控制权或私有背包。
    internal void Watch(uint id)
    {
        if (Local || id == watchId) return;
        watchId = id;
        target = null;
        camera.Bind(null);
        camera.SetOutputActive(id != 0);
        Refresh();
    }

    internal void Close()
    {
        if (Local)
        {
            Local.Input.SetMenuOpen(true);
            Local.Record.ObservationRadius = 0f;
        }
        if (camera)
        {
            camera.Bind(null);
            camera.SetOutputActive(false);
        }
        if (ui) ui.Bind(null);
        foreach (var actor in actors)
            if (actor && !actor.IsLocal)
            {
                visibility.Forget(actor);
                actor.DetachModel();
            }
        watchId = 0;
        target = null;
        Local = null;
    }
}
