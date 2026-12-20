using System;
using UnityEditor;
using UnityEngine;

// 维护共享回放时间轴、事件选择及单次缓入对照的编辑器交互。
internal sealed class AnimationStudyTimeline : IDisposable
{
    private readonly AnimationStudyClip clip;
    private readonly AnimationStudyPreview original;
    private AnimationStudyPreview adjusted;
    private readonly string unavailableModel;
    private int frame, selected = -1;
    private float playbackRate = 1f, yaw = 150f, fade;
    private double lastTick, playTime;
    private bool playing;
    private readonly Bounds trackBounds;
    private readonly Vector3[] track;
    private readonly Vector3[] projected;
    private readonly int firstComparableSwitch;
    private int SourceFrame => clip.playbackFrames[frame];
    private int LastFrame => clip.playbackFrames.Length - 1;

    // 将原始回放定位到用户标记的首帧。
    internal AnimationStudyTimeline(AnimationStudyClip clip)
    {
        this.clip = clip;
        if (clip.playbackFrames == null || clip.playbackFrames.Length == 0) clip.Validate();
        int stable = clip.frames.FindIndex(sample => sample.Stable);
        firstComparableSwitch = stable < 0 ? clip.switches.Count :
            clip.frames[stable].firstSwitch + clip.frames[stable].switchCount;
        // 只简化路线预览，逐帧位置始终从原记录取值。
        int count = clip.frames.Count - clip.visibleStart;
        track = new Vector3[Mathf.Min(count, 1024)];
        projected = new Vector3[track.Length];
        var bounds = new Bounds(clip.frames[clip.visibleStart].position, Vector3.zero);
        for (int i = clip.visibleStart; i < clip.frames.Count; i++) bounds.Encapsulate(clip.frames[i].position);
        trackBounds = bounds;
        for (int i = 0; i < track.Length; i++)
        {
            int step = track.Length == 1 ? 0 : (int)((long)i * (count - 1) / (track.Length - 1));
            track[i] = clip.frames[clip.visibleStart + step].position;
        }
        try { original = new AnimationStudyPreview(clip); }
        catch (System.IO.FileNotFoundException error) { unavailableModel = error.Message; }
        SetFrame(0);
    }

    // 录制期间暂停预览以免回放渲染参与源角色帧耗时。
    internal void Pause() => playing = false;

    // 按固定帧率推进显示时钟，预览仍顺序执行跨过的全部源采样。
    internal bool Tick()
    {
        if (!playing) return false;
        double now = EditorApplication.timeSinceStartup;
        playTime += (now - lastTick) * playbackRate;
        lastTick = now;
        int next = Math.Max(frame, (int)Math.Min(LastFrame, Math.Floor(playTime * AnimationStudyClip.FrameRate)));
        bool changed = next != frame;
        if (changed) SetFrame(next);
        if (frame == LastFrame) playing = false;
        return changed || !playing;
    }

    // 同步两个展示模型到同一录制帧。
    private void SetFrame(int value)
    {
        frame = Mathf.Clamp(value, 0, LastFrame);
        original?.Seek(SourceFrame);
        adjusted?.Seek(SourceFrame);
    }

    // 暂停自动播放并移动时间游标。
    private void Scrub(int value)
    {
        playing = false;
        SetFrame(value);
    }

    // 绘制播放控制、动画对照画面和当前帧的诊断数据。
    internal void Draw()
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(playing ? "暂停" : "播放"))
            {
                playing = !playing;
                if (playing && frame == LastFrame) SetFrame(0);
                playTime = (double)frame / AnimationStudyClip.FrameRate;
                lastTick = EditorApplication.timeSinceStartup;
            }
            if (GUILayout.Button("上一帧")) Scrub(frame - 1);
            if (GUILayout.Button("下一帧")) Scrub(frame + 1);
            playbackRate = EditorGUILayout.Slider("播放倍率", playbackRate, 0.1f, 2f);
        }
        var shown = EditorGUILayout.IntSlider("回放帧（30 fps）", frame, 0, LastFrame);
        if (shown != frame) Scrub(shown);
        DrawEvents();
        if (original == null)
            EditorGUILayout.HelpBox(unavailableModel + "。可逐帧查看原始轨迹和动作命令。", MessageType.Info);
        else
        {
            yaw = EditorGUILayout.Slider("观察角度", yaw, -180f, 180f);
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawModel("原始回放", original);
                if (adjusted != null) DrawModel("调整后", adjusted);
            }
        }
        var data = clip.frames[SourceFrame];
        DrawTrack(data);
        EditorGUILayout.LabelField($"回放 {(double)frame / AnimationStudyClip.FrameRate:F3} 秒    源帧 {data.sourceFrame}    源动画步长 {data.delta:F4} 秒");
        string velocity = SourceFrame > 0 && data.delta > 0f
            ? ((data.position - clip.frames[SourceFrame - 1].position).magnitude / data.delta).ToString("F2") + " m/s" : "—";
        EditorGUILayout.LabelField($"相对位置 {data.position:F2}    轨迹速度 {velocity}");
        EditorGUILayout.LabelField("录制基础层", LayerText(data.body));
        EditorGUILayout.LabelField("录制上身层", LayerText(data.upper));
        EditorGUILayout.LabelField($"上身权重 {data.upperWeight:F3}    停步时间 {data.stopTime:F3}");
        if (clip.version >= 7 && (MotionOf(data.body.current) == CharacterMotion.Locomotion ||
            MotionOf(data.body.next) == CharacterMotion.Locomotion))
            EditorGUILayout.LabelField($"方向 {data.direction:F2}    跑步 {data.runWeight:P0}    弧线 {data.arcWeight:F2}    步频 ×{data.gaitSpeed:F2}");
        if (clip.version >= 3 && (CharacterMotionLayers.IsTurn(MotionOf(data.body.current)) ||
            CharacterMotionLayers.IsTurn(MotionOf(data.body.next))))
            EditorGUILayout.LabelField($"掉头采样进度 {data.turnTime:P0}");
        if (original?.MissingHistory == true)
            EditorGUILayout.HelpBox("绑定时已在混合；此段从首个稳定帧起可完整还原。", MessageType.Warning);
    }

    // 从上方显示实际运动轨迹、当前坐标和角色朝向。
    private void DrawTrack(StudyFrame data)
    {
        var rect = GUILayoutUtility.GetRect(80f, 85f, GUILayout.ExpandWidth(true));
        if (Event.current.type != EventType.Repaint) return;
        EditorGUI.DrawRect(rect, new Color(0.14f, 0.15f, 0.17f));
        float scale = Mathf.Min((rect.width - 18f) / Mathf.Max(trackBounds.size.x, 0.25f),
            (rect.height - 18f) / Mathf.Max(trackBounds.size.z, 0.25f));
        Vector3 Project(Vector3 point) => rect.center + new Vector2(point.x - trackBounds.center.x, trackBounds.center.z - point.z) * scale;
        for (int i = 0; i < track.Length; i++) projected[i] = Project(track[i]);
        Vector3 point = Project(data.position);
        Vector3 forward = data.rotation * Vector3.forward;
        using (new Handles.DrawingScope(new Color(0.45f, 0.76f, 0.88f)))
        {
            if (track.Length > 1) Handles.DrawAAPolyLine(2f, projected);
            Handles.DrawLine(point, point + new Vector3(forward.x, -forward.z) * 8f);
        }
        EditorGUI.DrawRect(new Rect(point.x - 2f, point.y - 2f, 4f, 4f), Color.white);
    }

    // 并排展示独立预览及其实际求值出的基础层状态。
    private void DrawModel(string label, AnimationStudyPreview preview)
    {
        using (new EditorGUILayout.VerticalScope(GUILayout.MinWidth(100)))
        {
            EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
            preview.Draw(GUILayoutUtility.GetRect(80f, 220f, GUILayout.ExpandWidth(true)), yaw);
            var current = preview.ActualBody;
            string status = Name(current.fullPathHash) + "  " + current.normalizedTime.ToString("F3");
            if (preview.InTransition)
            {
                var next = preview.ActualNext;
                status += $" → {Name(next.fullPathHash)}  {next.normalizedTime:F3}（过渡 {preview.Progress:P0}）";
            }
            EditorGUILayout.LabelField(status, EditorStyles.wordWrappedMiniLabel);
        }
    }

    // 在时间轴上选择相邻切换，或直接研究当前帧内某一条命令。
    private void DrawEvents()
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            int prior = SwitchEnd(frame - 1) - 1;
            int next = SwitchEnd(frame);
            using (new EditorGUI.DisabledScope(prior < clip.frames[clip.visibleStart].firstSwitch))
                if (GUILayout.Button("上一处切换")) Select(prior);
            using (new EditorGUI.DisabledScope(next >= clip.switches.Count))
                if (GUILayout.Button("下一处切换")) Select(next);
        }
        DrawLatestSwitch();
        if (selected < 0) return;
        var entry = clip.switches[selected];
        var command = entry.command;
        string interruption = command.interrupted ? "，中断原过渡" : "";
        EditorGUILayout.LabelField($"源帧 {entry.sourceFrame} · {Name(command.current)} → {(CharacterMotion)command.target}{interruption}");
        EditorGUILayout.LabelField($"上次目标 {(CharacterMotion)command.previous}    起播 {command.phase:F3} 周期 / {command.offsetSeconds:F3} 秒    原缓入 {command.duration:F3} 秒");
        if (original == null) return;
        using (new EditorGUILayout.HorizontalScope())
        {
            fade = EditorGUILayout.FloatField("实验缓入（秒）", fade);
            using (new EditorGUI.DisabledScope(!float.IsFinite(fade) || fade < 0f ||
                selected < firstComparableSwitch))
            {
                if (GUILayout.Button("应用对照"))
                {
                    adjusted ??= new AnimationStudyPreview(clip);
                    adjusted.ChangeFade(selected, fade, SourceFrame);
                }
            }
            if (adjusted != null && GUILayout.Button("关闭对照"))
            {
                adjusted.Dispose();
                adjusted = null;
            }
        }
        if (selected < firstComparableSwitch)
            EditorGUILayout.HelpBox("这次切入之前没有完整的稳定帧，无法单独对照其缓入。", MessageType.Info);
    }

    // 固定一行显示最近一次切换，同帧多条命令在弹出菜单内选择。
    private void DrawLatestSwitch()
    {
        int latest = SwitchEnd(frame) - 1;
        bool available = latest >= clip.frames[clip.visibleStart].firstSwitch;
        var rect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
        using (new EditorGUI.DisabledScope(!available))
        {
            string label = available ? SwitchLabel(latest) : "尚无切换";
            if (!GUI.Button(rect, label)) return;
        }
        int first = SwitchEnd(FrameOfSwitch(latest) - 1);
        if (first == latest)
        {
            Select(latest);
            return;
        }
        Pause();
        var menu = new GenericMenu();
        for (int i = first; i <= latest; i++)
        {
            int index = i;
            menu.AddItem(new GUIContent($"{i - first + 1}. {SwitchLabel(i)}"), i == selected, () => Select(index));
        }
        menu.DropDown(rect);
    }

    // 在常驻行与选择菜单中显示同一组切入参数。
    private string SwitchLabel(int index)
    {
        var command = clip.switches[index].command;
        string mode = command.fading ? $"缓入 {command.duration:F3} 秒" : "直接切入";
        return $"{(CharacterMotion)command.target}   {mode}   起播相位 {command.phase:F3}";
    }

    // 选择命令并暂停到对应帧，便于调整其缓入。
    private void Select(int eventIndex)
    {
        if (eventIndex < 0 || eventIndex >= clip.switches.Count) return;
        selected = eventIndex;
        fade = clip.switches[selected].command.duration;
        adjusted?.Dispose();
        adjusted = null;
        Scrub(FrameOfSwitch(eventIndex));
    }

    // 取得指定显示帧已包含的命令末端，负帧仅覆盖录制前历史。
    private int SwitchEnd(int displayFrame)
    {
        if (displayFrame < 0) return clip.frames[clip.visibleStart].firstSwitch;
        var source = clip.frames[clip.playbackFrames[displayFrame]];
        return source.firstSwitch + source.switchCount;
    }

    // 在固定时间轴内二分查找第一次包含该命令的显示帧。
    private int FrameOfSwitch(int eventIndex)
    {
        int left = 0, right = LastFrame;
        while (left < right)
        {
            int mid = left + (right - left) / 2;
            if (SwitchEnd(mid) <= eventIndex) left = mid + 1;
            else right = mid;
        }
        return left;
    }

    // 格式化源动画器采样到的状态及过渡。
    private string LayerText(StudyLayer layer)
    {
        string current = Name(layer.current) + "  " + layer.phase.ToString("F3");
        return layer.transition ? $"{current} → {Name(layer.next)}  {layer.nextPhase:F3}（过渡 {layer.progress:P0}）" : current;
    }

    // 将控制器状态路径哈希映射为录像动作名。
    private CharacterMotion MotionOf(int hash)
    {
        for (int i = 0; i < clip.states.Length; i++)
            if (Animator.StringToHash(clip.states[i]) == hash) return (CharacterMotion)i;
        return (CharacterMotion)(-1);
    }

    // 对未识别的状态保留源哈希。
    private string Name(int hash)
    {
        var motion = MotionOf(hash);
        return (int)motion >= 0 ? motion.ToString() : hash == 0 ? "无" : hash.ToString();
    }

    // 释放原始和实验两个展示实例。
    public void Dispose()
    {
        original?.Dispose();
        adjusted?.Dispose();
    }
}
