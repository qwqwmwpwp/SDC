using UnityEngine;

// 输入源只登记观察意愿，镜头求值和目标解析由视角模块完成。
internal readonly struct ViewIntent
{
    internal readonly bool Local;
    internal readonly ShoulderCameraRig Shoulder;
    internal readonly Vector2 Angles;
    internal readonly Vector3? Point;
    internal readonly Ray? Sight;
    private readonly int frame;
    internal bool IsCurrent => frame == Time.frameCount && (Local || Point.HasValue || Sight.HasValue);

    // 玩家提供本轮预读的镜头角度，未绑定肩视角时沿用主摄像机。
    internal ViewIntent(ShoulderCameraRig shoulder, Vector2 angles) : this()
    {
        frame = Time.frameCount;
        Local = true;
        Shoulder = shoulder;
        Angles = angles;
    }

    // AI 提供观察目标和仍获准的世界观察线。
    internal ViewIntent(Vector3? point, Ray? sight) : this()
    {
        frame = Time.frameCount;
        Point = point;
        Sight = sight;
    }
}

// 本角色应用姿态后刷新观察来源，按需采集本帧的世界目标和操作射线。
internal sealed class CharacterView
{
    internal Vector3 AimDirection { get; private set; }
    private readonly Transform root;
    private ReticleTarget reticle;
    private readonly CharacterInputPipeline[] pipelines;
    private readonly CharacterWeaponMount mount;
    private readonly CharacterWeaponExecution execution;

    // 操作者可以来自玩家或 AI，视角刷新遵守原有输入管线顺序。
    internal CharacterView(Transform root, CharacterInputPipeline[] pipelines, CharacterWeaponMount mount,
        CharacterWeaponExecution execution)
    {
        this.root = root;
        this.pipelines = pipelines;
        this.mount = mount;
        this.execution = execution;
    }

    // 每个管线最多刷新一次，只有有效结果才能替换先前的射线来源。
    internal void Refresh(bool aimCamera, bool presented, FrameToken token)
    {
        AimDirection = root.forward;
        bool needsPoint = mount && mount.NeedsAimPoint;
        bool needsSight = execution.PrepareSight(presented);
        if (!token.IsRunning) return;
        Vector3? point = null;
        foreach (var pipeline in pipelines)
        {
            if (!pipeline || !pipeline.isActiveAndEnabled) continue;
            var intent = pipeline.View;
            if (!intent.IsCurrent) continue;
            Ray? line = intent.Sight;
            if (line.HasValue) AimDirection = line.Value.direction;
            if (intent.Local)
            {
                var shoulder = intent.Shoulder;
                if (shoulder && shoulder.isActiveAndEnabled) shoulder.RefreshView(aimCamera, intent.Angles);
                if (!token.IsRunning) return;
                Camera camera = shoulder && shoulder.isActiveAndEnabled ? shoulder.OutputCamera : Camera.main;
                if (camera) AimDirection = camera.transform.forward;
                if (!needsPoint && !needsSight) continue;
                if (needsPoint)
                    point = camera ? (reticle ??= new ReticleTarget()).Resolve(camera, root) : (Vector3?)null;
                if (needsSight && camera) line = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            }
            else if (needsPoint) point = intent.Point;
            if (needsSight && line.HasValue) execution.SetSight(pipeline, line.Value);
        }
        if (needsPoint && mount) mount.SetAimPoint(point);
    }
}
