using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// 每个索引对应一次真实采样。播放按时间戳选帧，拖动和后退直接读取保存的姿势。
internal sealed class AnimationStudyTimeline : IDisposable
{
    private readonly AnimationStudyClip clip;
    private readonly AnimationStudyPreview preview;
    private readonly List<(int frame, string text)> changes = new();
    private readonly StudyPose origin;
    private readonly Quaternion inverseHeading;
    private readonly Bounds bounds;
    private readonly Vector3[] track, projected;
    private int frame, latestChange = -1;
    private bool playing;
    private double playTime, lastTick;
    private float rate = 1f, yaw = 150f, zoom = 1f;
    private int LastFrame => clip.frames.Count - 1;

    internal AnimationStudyTimeline(AnimationStudyClip clip)
    {
        if (clip == null || clip.frames.Count == 0) throw new ArgumentException("录像中没有可显示的帧。");
        this.clip = clip;
        origin = clip.frames[0].pose[0];
        inverseHeading = clip.InverseHeading;
        IndexChanges();

        // 路线图可以抽稀，活动位置和朝向始终来自当前源帧。
        track = new Vector3[Math.Min(clip.frames.Count, 1024)];
        projected = new Vector3[track.Length];
        var area = new Bounds(Vector3.zero, Vector3.zero);
        foreach (var sample in clip.frames) area.Encapsulate(Offset(sample));
        bounds = area;
        for (int i = 0; i < track.Length; i++)
            track[i] = Offset(clip.frames[(int)((long)i * LastFrame / Math.Max(1, track.Length - 1))]);

        preview = new AnimationStudyPreview(clip);
    }

    private Vector3 Offset(StudyFrame sample) => inverseHeading * (sample.pose[0].position - origin.position);

    // 用外部观察到的状态和片段判断切换，同一帧变化的多个层共用一个导航位置。
    private void IndexChanges()
    {
        string[] names = null, leaders = null;
        var text = new StringBuilder();
        for (int i = 0; i < clip.frames.Count; i++)
        {
            var sample = clip.frames[i];
            var layers = clip.rigs[sample.rig].layers;
            bool reset = names == null || (names != layers && !names.SequenceEqual(layers));
            text.Clear();
            if (reset)
            {
                leaders = new string[layers.Length];
                if (i > 0) text.Append("动画层布局变化");
            }
            names = layers;
            for (int j = 0; j < layers.Length; j++)
            {
                var layer = sample.layers[j];
                string prior = leaders[j];
                leaders[j] = layer.weight > 0f ? MainClip(layer.clips, prior) : null;
                if (reset) continue;
                string change = DescribeChange(clip.frames[i - 1].layers[j], layer, prior, leaders[j]);
                if (change == null) continue;
                if (text.Length > 0) text.Append("  ·  ");
                text.Append(names[j]).Append(' ').Append(change);
            }
            if (text.Length > 0) changes.Add((i, text.ToString()));
        }
    }

    // 混合时保留原主片段，直到另一片段领先至少十个百分点，避免等权附近反复跳转。
    private static string MainClip(StudyMotion[] motions, string prior)
    {
        string best = null;
        float peak = 0f, previous = 0f;
        if (motions == null) return null;
        foreach (var motion in motions)
        {
            if (motion.name == prior) previous = Mathf.Max(previous, motion.weight);
            if (motion.weight <= peak) continue;
            best = motion.name;
            peak = motion.weight;
        }
        return previous > 0f && peak < previous + 0.1f ? prior : best;
    }

    private static string DescribeChange(in StudyLayer before, in StudyLayer after, string prior, string current)
    {
        if (after.weight <= 0f) return before.weight > 0f ? "层权重归零" : null;
        if (before.weight <= 0f) return "开始参与混合";
        if (after.transition)
        {
            if (!before.transition) return "开始过渡";
            if (before.next != after.next || before.current != after.current) return "过渡状态变化";
            if (after.progress < before.progress - 0.01f) return "过渡重新开始";
            return null;
        }
        if (before.transition) return "结束过渡";
        if (prior != current) return $"{prior ?? "无片段"} → {current ?? "无片段"}";
        return before.current != after.current ? "状态变化" : null;
    }

    internal void Pause() => playing = false;

    internal bool Tick()
    {
        if (!playing) return false;
        double now = EditorApplication.timeSinceStartup;
        playTime += (now - lastTick) * rate;
        lastTick = now;
        // 低帧率预览直接跳到最近已到时的样本，保留源录像的非均匀时间间隔。
        int next = frame;
        while (next < LastFrame && clip.frames[next + 1].time <= playTime) next++;
        if (next == frame) return false;
        Seek(next);
        if (frame == LastFrame) Pause();
        return true;
    }

    private void Seek(int index)
    {
        frame = Mathf.Clamp(index, 0, LastFrame);
        preview.Seek(frame);
        int low = 0, high = changes.Count;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (changes[mid].frame <= frame) low = mid + 1;
            else high = mid;
        }
        latestChange = low - 1;
    }

    private void Scrub(int index)
    {
        Pause();
        Seek(index);
    }

    internal void Draw()
    {
        DrawPlayback();
        var sample = clip.frames[frame];
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label("视角", GUILayout.Width(32f));
            yaw = GUILayout.HorizontalSlider(yaw, -180f, 180f);
            GUILayout.Label("缩放", GUILayout.Width(32f));
            zoom = GUILayout.HorizontalSlider(zoom, 0.4f, 3f);
            if (GUILayout.Button("重置视角", GUILayout.Width(72f))) { yaw = 150f; zoom = 1f; }
        }
        preview.Draw(GUILayoutUtility.GetRect(100f, 260f, GUILayout.ExpandWidth(true)), yaw, zoom);
        if (!string.IsNullOrEmpty(preview.Warning)) EditorGUILayout.HelpBox(preview.Warning, MessageType.Info);
        DrawMovement(sample);
        DrawLayers(sample);
    }

    private void DrawPlayback()
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(LastFrame == 0))
                if (GUILayout.Button(playing ? "暂停" : "播放", GUILayout.Width(52f)))
                {
                    if (playing) Pause();
                    else
                    {
                        if (frame == LastFrame) Seek(0);
                        playTime = clip.frames[frame].time;
                        lastTick = EditorApplication.timeSinceStartup;
                        playing = true;
                    }
                }
            using (new EditorGUI.DisabledScope(frame == 0))
                if (GUILayout.Button("上一帧", GUILayout.Width(60f))) Scrub(frame - 1);
            using (new EditorGUI.DisabledScope(frame == LastFrame))
                if (GUILayout.Button("下一帧", GUILayout.Width(60f))) Scrub(frame + 1);
            rate = GUILayout.HorizontalSlider(rate, 0.1f, 2f);
            if (GUILayout.Button(new GUIContent($"{rate:F2}×", "恢复正常速度"), GUILayout.Width(58f))) rate = 1f;
        }
        if (LastFrame > 0)
        {
            int value = EditorGUILayout.IntSlider("采样帧", frame + 1, 1, clip.frames.Count);
            if (value != frame + 1) Scrub(value - 1);
        }
        var sample = clip.frames[frame];
        EditorGUILayout.LabelField($"源帧 {sample.sourceFrame}     {sample.time:F3} / {clip.Duration:F3} 秒");
        if (changes.Count == 0) return;
        using (new EditorGUILayout.HorizontalScope())
        {
            int previous = latestChange;
            if (previous >= 0 && changes[previous].frame == frame) previous--;
            int next = latestChange + 1;
            using (new EditorGUI.DisabledScope(previous < 0))
                if (GUILayout.Button("上一处切换")) Scrub(changes[previous].frame);
            GUILayout.Label($"{latestChange + 1} / {changes.Count}", EditorStyles.centeredGreyMiniLabel, GUILayout.Width(80f));
            using (new EditorGUI.DisabledScope(next >= changes.Count))
                if (GUILayout.Button("下一处切换")) Scrub(changes[next].frame);
        }
        var change = changes[Math.Max(0, latestChange)];
        string when = latestChange < 0 ? "首次切换" : change.frame == frame ? "当前切换" : "最近切换";
        EditorGUILayout.LabelField($"{when} · 源帧 {clip.frames[change.frame].sourceFrame}    {change.text}", EditorStyles.wordWrappedLabel);
    }

    private void DrawMovement(StudyFrame sample)
    {
        var root = sample.pose[0];
        var offset = Offset(sample);
        Vector3 forward = inverseHeading * root.rotation * Vector3.forward;
        float yawDelta = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        EditorGUILayout.LabelField($"世界位置 {root.position:F3}    欧拉角 {root.rotation.eulerAngles:F1}°", EditorStyles.wordWrappedLabel);
        EditorGUILayout.LabelField($"相对首帧位移 {offset:F3} m    朝向 {yawDelta:F1}°", EditorStyles.wordWrappedLabel);
        var rect = GUILayoutUtility.GetRect(80f, 92f, GUILayout.ExpandWidth(true));
        if (Event.current.type != EventType.Repaint) return;
        EditorGUI.DrawRect(rect, new Color(0.12f, 0.14f, 0.17f));
        float scale = Mathf.Min((rect.width - 40f) / Mathf.Max(bounds.size.x, 0.25f),
            (rect.height - 40f) / Mathf.Max(bounds.size.z, 0.25f));
        Vector3 Project(Vector3 p) => rect.center + new Vector2(p.x - bounds.center.x, bounds.center.z - p.z) * scale;
        for (int i = 0; i < track.Length; i++) projected[i] = Project(track[i]);
        var point = Project(offset);
        var dir = new Vector3(forward.x, -forward.z).normalized;
        var side = new Vector3(-dir.y, dir.x);
        using (new Handles.DrawingScope(new Color(0.45f, 0.76f, 0.88f)))
            if (projected.Length > 1) Handles.DrawAAPolyLine(2f, projected);
        using (new Handles.DrawingScope(new Color(1f, 0.8f, 0.3f)))
        {
            Handles.DrawLine(point, point + dir * 14f);
            Handles.DrawLine(point + dir * 14f, point + dir * 8f + side * 4f);
            Handles.DrawLine(point + dir * 14f, point + dir * 8f - side * 4f);
        }
        EditorGUI.DrawRect(new Rect(point.x - 2f, point.y - 2f, 4f, 4f), Color.white);
    }

    // 层权重与片段权重分别展示，不假设各层遮罩、混合模式或控制器布局。
    private void DrawLayers(StudyFrame sample)
    {
        var names = clip.rigs[sample.rig].layers;
        for (int i = 0; i < names.Length; i++)
        {
            var layer = sample.layers[i];
            EditorGUILayout.LabelField($"{names[i]}    层权重 {layer.weight:P1}", EditorStyles.boldLabel);
            string state = $"状态 #{layer.current:X8}   状态时间 {layer.phase:F3} 周期";
            if (layer.transition) state += $"  →  #{layer.next:X8}   {layer.nextPhase:F3} 周期   过渡 {layer.progress:P1}";
            EditorGUILayout.LabelField(state, EditorStyles.wordWrappedMiniLabel);
            if (layer.clips == null || layer.clips.Length == 0) continue;
            var clips = new StringBuilder();
            foreach (var motion in layer.clips)
            {
                if (clips.Length > 0) clips.Append("    ·    ");
                if (motion.next) clips.Append("目标 ");
                clips.Append(string.IsNullOrEmpty(motion.name) ? "未命名片段" : motion.name)
                    .Append(' ').Append(motion.weight.ToString("P1"));
            }
            EditorGUILayout.LabelField(clips.ToString(), EditorStyles.wordWrappedLabel);
        }
    }

    public void Dispose() => preview.Dispose();
}
