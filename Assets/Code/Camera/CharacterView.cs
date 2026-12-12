using UnityEngine;

// 本角色应用姿态后刷新观察来源，按需采集本帧的世界目标和操作射线。
internal sealed class CharacterView
{
    private readonly Transform root;
    private readonly CharacterInputPipeline[] pipelines;
    private readonly CharacterWeaponMount mount;
    private readonly CharacterWeaponActions actions;
    private readonly CharacterInputControl controls;

    // 操作者可以来自玩家或 AI，视角刷新遵守原有输入管线顺序。
    internal CharacterView(Transform root, CharacterInputPipeline[] pipelines, CharacterWeaponMount mount,
        CharacterWeaponActions actions, CharacterInputControl controls)
    {
        this.root = root;
        this.pipelines = pipelines;
        this.mount = mount;
        this.actions = actions;
        this.controls = controls;
    }

    // 每个管线最多刷新一次，只有有效结果才能替换先前的射线来源。
    internal void Refresh(bool aimCamera, bool presented)
    {
        bool needsPoint = mount && mount.NeedsAimPoint;
        bool needsSight = actions.PrepareSight(presented);
        Vector3? point = null;
        foreach (var pipeline in pipelines)
        {
            if (!pipeline || !pipeline.isActiveAndEnabled) continue;
            Ray? line = null;
            pipeline.AfterBehaviorUpdate(root, aimCamera, needsPoint, needsSight, ref point, ref line);
            if (!controls.Active) return;
            if (needsSight && line.HasValue) actions.SetSight(pipeline, line.Value);
        }
        if (needsPoint && mount) mount.SetAimPoint(point);
    }
}
