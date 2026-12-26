using UnityEngine;

// 输入源只登记观察意愿，镜头求值和目标解析由视角模块完成。
internal readonly struct ViewIntent
{
    internal readonly bool Local;
    internal readonly ShoulderCameraRig Shoulder;
    internal readonly Vector2 Angles;
    internal readonly bool SwapShoulder;
    internal readonly Vector3? Point;
    internal readonly Ray? Sight;
    internal bool HasValue => Local || Point.HasValue || Sight.HasValue;

    // 玩家提供本轮预读的镜头角度，未绑定肩视角时沿用主摄像机。
    internal ViewIntent(ShoulderCameraRig shoulder, Vector2 angles, bool swapShoulder) : this()
    {
        Local = true;
        Shoulder = shoulder;
        Angles = angles;
        SwapShoulder = swapShoulder;
    }

    // AI 提供观察目标和仍获准的世界观察线。
    internal ViewIntent(Vector3? point, Ray? sight) : this()
    {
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
    private readonly CharacterInputControl input;
    private readonly Player actor;
    private CharacterInputPipeline source;
    private ShoulderCameraRig feedback;
    private FrameToken captured;
    private uint sourceVersion;
    private Ray sight;

    // 操作者可以来自玩家或 AI，视角刷新遵守原有输入管线顺序。
    internal CharacterView(Player actor, CharacterInputControl input)
    {
        this.actor = actor;
        root = actor.transform;
        this.input = input;
    }

    // 瞄准点和操作射线只在视角求值完整结束后发布。镜头失败不撤销已经采集的选槽和受击。
    internal void Refresh(bool aimCamera, bool needsSight, FrameToken token)
    {
        source = null;
        feedback = null;
        captured = default;
        AimDirection = root.forward;
        sourceVersion = input.SourceVersion;
        try { Resolve(aimCamera, needsSight, token); }
        catch (System.Exception error)
        {
            source = null;
            Debug.LogException(error, root);
        }
    }

    private void Resolve(bool aimCamera, bool needsSight, FrameToken token)
    {
        var mount = actor.WeaponMount;
        bool needsPoint = mount && mount.NeedsAimPoint;
        Vector3? point = null;
        Vector3 aimSight = default;
        Vector3 direction = AimDirection;
        foreach (var (pipeline, intent) in input.Views)
        {
            if (!pipeline || !pipeline.isActiveAndEnabled) continue;
            Ray? line = intent.Sight;
            if (line.HasValue) direction = line.Value.direction;
            if (intent.Local)
            {
                var shoulder = intent.Shoulder;
                if (shoulder && shoulder.isActiveAndEnabled)
                    shoulder.RefreshView(aimCamera, intent.Angles, intent.SwapShoulder);
                if (!token.IsRunning || sourceVersion != input.SourceVersion) return;
                Camera camera = shoulder && shoulder.isActiveAndEnabled ? shoulder.OutputCamera : Camera.main;
                if (!camera)
                {
                    point = null;
                    continue;
                }
                direction = camera.transform.forward;
                if (!needsPoint && !needsSight) continue;
                // 举枪和开火共享同一条画面中心线。帧末仍按最终枪口和受击区重查阻挡。
                Ray center = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
                if (needsPoint)
                {
                    aimSight = center.direction;
                    point = (reticle ??= new ReticleTarget()).Resolve(center, camera.farClipPlane - camera.nearClipPlane, root);
                }
                if (needsSight) line = center;
            }
            else if (needsPoint)
            {
                point = intent.Point;
                aimSight = intent.Sight?.direction ?? default;
            }
            if (!needsSight || !line.HasValue) continue;
            source = pipeline;
            sight = line.Value;
            feedback = intent.Shoulder;
        }
        if (needsPoint && mount) mount.SetAimPoint(point, aimSight);
        AimDirection = direction;
        captured = token;
    }

    // 保存射线时的输入源仍可在帧末撤回；同帧替换再换回也不复用旧结果。
    private bool Current => captured.IsRunning && sourceVersion == input.SourceVersion &&
        source && source.isActiveAndEnabled;

    internal bool TryGetShotSight(in ShotTrigger trigger, out Ray line)
    {
        line = default;
        if (!Current) return false;
        try
        {
            // 自定义来源的许可查询也可能停用输入。返回前确认仍在原轮次。
            if (!trigger.AllowsCommit(sourceVersion, source) || !Current) return false;
        }
        catch (System.Exception error)
        {
            Debug.LogException(error, root);
            return false;
        }
        line = sight;
        return true;
    }

    internal void ApplyShotRecoil(float pitch, float yaw)
    {
        if (Current && feedback && feedback.isActiveAndEnabled) feedback.AddShotRecoil(pitch, yaw);
    }
}
