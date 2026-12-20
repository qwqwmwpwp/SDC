using System;
using System.IO;
using UnityEditor;
using UnityEngine;

// 仅持有场景中的观察对象。回放只依赖磁盘上的姿势和网格资源，可以在编辑模式使用。
internal sealed class AnimationStudyWindow : EditorWindow
{
    private const string LastPath = "AnimationStudy.LastPoseClip";
    private static string Folder => Path.Combine(Application.persistentDataPath, "AnimationStudies");
    [SerializeField] private Transform sourceRoot;
    [SerializeField] private Animator sourceAnimator;
    [NonSerialized] private AnimationStudyClip clip;
    private AnimationStudyCapture capture;
    private AnimationStudyTimeline timeline;
    private Vector2 scroll;
    private string filePath, message;
    private bool restore;
    private double nextPaint;

    [MenuItem("Tools/SDC/动画流转研究")]
    private static void Open()
    {
        var window = GetWindow<AnimationStudyWindow>("动画回放");
        window.minSize = new Vector2(510f, 440f);
        window.Show();
    }

    private void OnEnable()
    {
        restore = true;
        EditorApplication.update += Tick;
        EditorApplication.playModeStateChanged += ModeChanged;
    }

    private void OnDisable()
    {
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= ModeChanged;
        ClosePreview();
        if (capture != null) Guard(() => Finish(false));
    }

    // 离开运行模式前落盘，兼容禁用域重载的项目。
    private void ModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingPlayMode || state == PlayModeStateChange.ExitingEditMode)
        {
            ClosePreview();
            if (capture != null) Guard(() => Finish(false));
        }
        else restore = true;
    }

    private void Tick()
    {
        if (restore && !EditorApplication.isCompiling && !EditorApplication.isUpdating)
        {
            restore = false;
            string path = SessionState.GetString(LastPath, "");
            if (clip == null && File.Exists(path)) Guard(() => Load(path));
            else if (clip != null && timeline == null) Guard(ShowPreview);
        }
        if (capture != null)
        {
            if (capture.Ended) Guard(() => Finish(true));
            else if (EditorApplication.timeSinceStartup >= nextPaint)
            {
                nextPaint = EditorApplication.timeSinceStartup + 0.2;
                Repaint();
            }
        }
        else if (timeline != null && timeline.Tick()) Repaint();
    }

    private void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        try
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox)) DrawRecording();
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.Warning);
            if (capture != null) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("打开录像…")) Guard(OpenFile);
                using (new EditorGUI.DisabledScope(clip == null))
                    if (GUILayout.Button("另存为…")) Guard(SaveAs);
                if (GUILayout.Button("录像目录", GUILayout.Width(90f)))
                    Guard(() => { Directory.CreateDirectory(Folder); EditorUtility.RevealInFinder(Folder); });
            }
            if (clip == null)
            {
                EditorGUILayout.HelpBox("在运行模式选择角色并开始录制，或打开 .poseclip 查看已保存的动作。", MessageType.Info);
                return;
            }
            if (!string.IsNullOrEmpty(filePath))
                EditorGUILayout.SelectableLabel(filePath, EditorStyles.miniLabel, GUILayout.Height(18f));
            if (timeline != null) timeline.Draw();
            else if (GUILayout.Button("显示回放")) Guard(ShowPreview);
        }
        finally { EditorGUILayout.EndScrollView(); }
    }

    private void DrawRecording()
    {
        if (capture != null)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField($"正在录制   {capture.Count} 帧", EditorStyles.boldLabel);
                if (GUILayout.Button("停止并保存")) Guard(() => Finish(true));
            }
            return;
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUI.BeginChangeCheck();
            var root = (Transform)EditorGUILayout.ObjectField("角色根节点", sourceRoot, typeof(Transform), true);
            if (EditorGUI.EndChangeCheck()) Bind(root);
            if (GUILayout.Button("使用当前选择", GUILayout.Width(104f))) BindSelection();
        }
        sourceAnimator = (Animator)EditorGUILayout.ObjectField("模型动画器", sourceAnimator, typeof(Animator), true);
        using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || !sourceRoot || !sourceAnimator))
            if (GUILayout.Button("开始录制"))
                Guard(() =>
                {
                    capture = new AnimationStudyCapture(sourceRoot, sourceAnimator);
                    timeline?.Pause();
                    message = null;
                });
    }

    // 直接指定的根始终优先。选择骨骼时，可从最近的 Animator 和预制体层级找回角色根。
    private void BindSelection()
    {
        var selected = Selection.activeTransform;
        var animator = selected ? selected.GetComponentInParent<Animator>(true) : null;
        if (!animator) { Bind(selected); return; }
        var instance = PrefabUtility.GetOutermostPrefabInstanceRoot(animator.gameObject);
        sourceRoot = instance ? instance.transform : animator.transform;
        sourceAnimator = animator;
    }

    private void Bind(Transform root)
    {
        sourceRoot = root;
        sourceAnimator = root ? root.GetComponentInChildren<Animator>(true) : null;
    }

    private void Finish(bool preview)
    {
        var active = capture;
        capture = null;
        AnimationStudyClip recorded;
        try { recorded = active.Finish(); }
        finally { active.Dispose(); }
        message = active.Error;
        if (recorded == null || recorded.frames.Count == 0)
        {
            if (string.IsNullOrEmpty(message)) message = "没有采到完整帧。";
            return;
        }
        ClosePreview();
        clip = recorded;
        filePath = null;
        Directory.CreateDirectory(Folder);
        string name = $"动画录像-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid().ToString("N").Substring(0, 6)}";
        Save(Path.Combine(Folder, name + "." + AnimationStudyClip.Extension));
        if (preview) ShowPreview();
    }

    private void OpenFile()
    {
        string path = EditorUtility.OpenFilePanel("打开姿势录像", Folder, AnimationStudyClip.Extension);
        if (!string.IsNullOrEmpty(path)) Load(path);
    }

    private void Load(string path)
    {
        var next = AnimationStudyClip.Load(path);
        var preview = new AnimationStudyTimeline(next);
        ClosePreview();
        clip = next;
        timeline = preview;
        filePath = path;
        SessionState.SetString(LastPath, path);
        message = null;
    }

    private void SaveAs()
    {
        string path = EditorUtility.SaveFilePanel("保存姿势录像", Folder, "动画录像", AnimationStudyClip.Extension);
        if (string.IsNullOrEmpty(path)) return;
        Save(path);
        message = null;
    }

    private void Save(string path)
    {
        clip.Save(path);
        filePath = path;
        SessionState.SetString(LastPath, path);
    }

    private void ShowPreview() => timeline = new AnimationStudyTimeline(clip);

    private void ClosePreview()
    {
        timeline?.Dispose();
        timeline = null;
    }

    private void Guard(Action operation)
    {
        try { operation(); }
        catch (ExitGUIException) { throw; }
        catch (Exception error)
        {
            message = error.Message;
            Debug.LogWarning("动画回放：" + message);
        }
        Repaint();
    }
}
