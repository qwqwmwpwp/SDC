using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

// 在隔离的编辑器预览场景中按原始时间步重演一个片段版本。
internal sealed class AnimationStudyPreview : IDisposable
{
    private readonly AnimationStudyClip clip;
    private readonly RuntimeAnimatorController asset;
    private readonly PreviewRenderUtility scene;
    private readonly Animator animator;
    private readonly int[] hashes;
    private PlayableGraph graph;
    private AnimatorControllerPlayable controller;
    private int index = -1, change = -1;
    private float duration;
    private bool missingHistory;
    internal bool MissingHistory => missingHistory;
    internal AnimatorStateInfo ActualBody => controller.GetCurrentAnimatorStateInfo(0);
    internal AnimatorStateInfo ActualNext => controller.GetNextAnimatorStateInfo(0);
    internal bool InTransition => controller.IsInTransition(0);
    internal float Progress => controller.GetAnimatorTransitionInfo(0).normalizedTime;

    // 只从原始模型资源实例化骨架、渲染器与动画器，校验依赖版本。
    internal AnimationStudyPreview(AnimationStudyClip clip)
    {
        this.clip = clip;
        string controllerPath = Resolve(clip.controllerGuid, clip.controllerRevision);
        string modelPath = Resolve(clip.modelGuid, clip.modelRevision);
        asset = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(controllerPath);
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        if (!asset || !model || !(AssetImporter.GetAtPath(modelPath) is ModelImporter))
            throw new InvalidOperationException("录像需要原始导入模型和控制器。");
        hashes = Array.ConvertAll(clip.states, Animator.StringToHash);
        scene = new PreviewRenderUtility();
        try
        {
            var instance = scene.InstantiatePrefabInScene(model);
            animator = instance.GetComponent<Animator>();
            if (!animator) throw new InvalidOperationException("预览模型缺少根 Animator。");
            animator.runtimeAnimatorController = null;
            animator.applyRootMotion = false;
            animator.fireEvents = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            instance.transform.localScale = clip.modelScale;
            scene.camera.fieldOfView = 31f;
            scene.camera.nearClipPlane = 0.02f;
            scene.camera.farClipPlane = 100f;
            scene.camera.clearFlags = CameraClearFlags.SolidColor;
            scene.camera.backgroundColor = new Color(0.16f, 0.17f, 0.19f);
            scene.lights[0].intensity = 1.25f;
            scene.lights[0].transform.rotation = Quaternion.Euler(35f, -35f, 0f);
            scene.lights[1].intensity = 0.8f;
            scene.lights[1].transform.rotation = Quaternion.Euler(30f, 145f, 0f);
            Seek(clip.visibleStart);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // 通过稳定资源标识和依赖哈希核对录制时的控制器、遮罩和片段。
    private static string Resolve(string guid, string revision)
    {
        string path = AssetDatabase.GUIDToAssetPath(guid);
        if (string.IsNullOrEmpty(path) || AssetDatabase.GetAssetDependencyHash(path).ToString() != revision)
            throw new System.IO.FileNotFoundException("动画资源缺失或版本与录像不一致：" + guid);
        return path;
    }

    // 在选中事件前回退，独立重演调整值以保留所有后续中断。
    internal void ChangeFade(int switchIndex, float seconds, int targetFrame)
    {
        if (change == switchIndex && duration == seconds) return;
        change = switchIndex;
        duration = seconds;
        index = -1;
        Seek(targetFrame);
    }

    // 向前逐帧推进，后退时从改动前最近的稳定状态重新建立控制器。
    internal void Seek(int target)
    {
        if (target < index || index < 0)
        {
            int anchor = target;
            while (anchor > 0)
            {
                var candidate = clip.frames[anchor];
                if (candidate.Stable && (change < 0 || candidate.firstSwitch + candidate.switchCount <= change)) break;
                anchor--;
            }
            Restore(anchor);
        }
        while (index < target)
        {
            var frame = clip.frames[++index];
            if (missingHistory && frame.Stable)
            {
                Restore(index);
                continue;
            }
            Parameters(frame);
            for (int i = frame.firstSwitch; i < frame.firstSwitch + frame.switchCount; i++)
            {
                var cmd = clip.switches[i].command;
                float fade = i == change ? duration : cmd.duration;
                if ((i == change || cmd.fading) && fade > 0f && cmd.target == (int)CharacterMotion.Locomotion)
                {
                    float length = controller.GetCurrentAnimatorStateInfo(cmd.layer).length;
                    controller.CrossFade(hashes[cmd.target], fade / Mathf.Max(0.01f, length), cmd.layer, cmd.phase);
                }
                else if ((i == change || cmd.fading) && fade > 0f)
                    controller.CrossFadeInFixedTime(hashes[cmd.target], fade, cmd.layer, cmd.offsetSeconds);
                else
                    controller.Play(hashes[cmd.target], cmd.layer, cmd.phase);
            }
            graph.Evaluate(frame.delta);
            Place(frame);
        }
    }

    // 原地恢复稳定帧；首帧缺乏完整混合历史时显示可观察到的源状态。
    private void Restore(int anchor)
    {
        if (graph.IsValid()) graph.Destroy();
        graph = PlayableGraph.Create("SDC 动画流转预览");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        controller = AnimatorControllerPlayable.Create(graph, asset);
        AnimationPlayableOutput.Create(graph, "原动画控制器", animator).SetSourcePlayable(controller);
        graph.Play();
        graph.Evaluate(0f);
        var frame = clip.frames[anchor];
        Parameters(frame);
        if (frame.body.current != 0) controller.Play(frame.body.current, 0, frame.body.phase);
        if (frame.upper.current != 0) controller.Play(frame.upper.current, 1, frame.upper.phase);
        graph.Evaluate(0f);
        Place(frame);
        index = anchor;
        missingHistory = !frame.Stable;
    }

    // 还原按帧写入控制器的独立参数和动画速度。
    private void Parameters(StudyFrame frame)
    {
        controller.SetSpeed(frame.speed);
        controller.SetFloat(AnimationStudyClip.StopTime, frame.stopTime);
        if (clip.version >= 3) controller.SetFloat(AnimationStudyClip.TurnTime, frame.turnTime);
        if (clip.version >= 5) controller.SetFloat(AnimationStudyClip.RaiseTime, frame.raiseTime);
        if (clip.version >= 7)
        {
            controller.SetFloat(CharacterMotionLayers.MoveX, frame.direction.x);
            controller.SetFloat(CharacterMotionLayers.MoveZ, frame.direction.y);
            controller.SetFloat(CharacterMotionLayers.RunWeight, frame.runWeight);
            controller.SetFloat(CharacterMotionLayers.ArcWeight, frame.arcWeight);
            controller.SetFloat(CharacterMotionLayers.GaitSpeed, frame.gaitSpeed);
        }
        controller.SetLayerWeight(1, frame.upperWeight);
    }

    // 用角色根轨迹和原模型安装姿态定位展示模型。
    private void Place(StudyFrame frame)
    {
        animator.transform.SetPositionAndRotation(frame.position + frame.rotation * clip.modelOffset,
            frame.rotation * clip.modelRotation);
    }

    // 在工具窗口绘制独立展示模型，支持共享观察角度。
    internal void Draw(Rect rect, float yaw)
    {
        if (Event.current.type != EventType.Repaint || rect.width < 2f || rect.height < 2f) return;
        var rotation = Quaternion.Euler(10f, yaw, 0f);
        var focus = clip.frames[index].position + Vector3.up * 0.95f;
        float distance = Mathf.Max(4.6f, 2.8f * rect.height / rect.width);
        scene.camera.transform.SetPositionAndRotation(focus - rotation * Vector3.forward * distance, rotation);
        scene.BeginPreview(rect, GUIStyle.none);
        try { scene.Render(true); }
        finally { GUI.DrawTexture(rect, scene.EndPreview(), ScaleMode.StretchToFill, false); }
    }

    // 释放手动播放图及整个独立预览场景。
    public void Dispose()
    {
        if (graph.IsValid()) graph.Destroy();
        scene?.Cleanup();
    }
}
