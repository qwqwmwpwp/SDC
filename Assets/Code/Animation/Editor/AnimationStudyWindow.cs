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
    private bool PendingSave => clip != null && string.IsNullOrEmpty(filePath);

    [MenuItem("Tools/SDC/动画流转研究")]
    private static void Open()
    {
        var window = GetWindow<AnimationStudyWindow>("动画回放");
        window.minSize = new Vector2(510f, 440f);
        window.Show();
    }

    private void OnEnable() => EditorApplication.playModeStateChanged += ModeChanged;

    private void OnDisable()
    {
        EditorApplication.playModeStateChanged -= ModeChanged;
        EndSession(true);
    }

    // 禁用域重载时也要在模式切换前落盘。
    private void ModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingPlayMode || state == PlayModeStateChange.ExitingEditMode)
            EndSession();
    }

    // 切换模式时保留保存失败的录像供另存。窗口关闭前再尝试一次临时保存。
    private void EndSession(bool closing = false)
    {
        try
        {
            if (capture != null) Guard(() => Finish(false));
            if (closing && PendingSave) Guard(() =>
            {
                Save(Path.Combine(Path.GetTempPath(), $"SDC-{Guid.NewGuid():N}.{AnimationStudyClip.Extension}"));
                Debug.LogWarning($"动画录像已临时保存到 {filePath}，可用“打开最近录像”恢复。");
            });
            timeline?.Dispose();
        }
        finally
        {
            timeline = null;
            if (closing || !PendingSave)
            {
                clip?.Dispose();
                clip = null;
                filePath = null;
            }
        }
    }

    private void Update()
    {
        if (capture?.Ended == true) Guard(() => Finish(true));
        else if (timeline?.Tick() == true) Repaint();
    }

    private void OnInspectorUpdate()
    {
        if (capture != null) Repaint();
    }

    private void OnGUI()
    {
        using var view = new EditorGUILayout.ScrollViewScope(scroll);
        scroll = view.scrollPosition;
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox)) DrawRecording();
        if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.Warning);
        if (capture != null) return;
        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(PendingSave))
            {
                if (GUILayout.Button("打开录像…")) Guard(() => Load(
                    EditorUtility.OpenFilePanel("打开姿势录像", Folder, AnimationStudyClip.Extension)));
                string recent = SessionState.GetString(LastPath, "");
                if (clip == null && !string.IsNullOrEmpty(recent) && GUILayout.Button("打开最近录像"))
                    Guard(() => Load(recent));
            }
            using (new EditorGUI.DisabledScope(clip == null))
                if (GUILayout.Button("另存为…")) Guard(() => Save(
                    EditorUtility.SaveFilePanel("保存姿势录像", Folder, "动画录像", AnimationStudyClip.Extension)));
            if (GUILayout.Button("录像目录", GUILayout.Width(90f)))
                Guard(() => EditorUtility.RevealInFinder(Directory.CreateDirectory(Folder).FullName));
        }
        if (clip == null)
        {
            EditorGUILayout.HelpBox("在运行模式选择角色并开始录制，或打开 .poseclip 查看已保存的动作。", MessageType.Info);
            return;
        }
        if (PendingSave) EditorGUILayout.HelpBox("录像尚未写入磁盘，请先另存为。", MessageType.Warning);
        else EditorGUILayout.SelectableLabel(filePath, EditorStyles.miniLabel, GUILayout.Height(18f));
        if (timeline != null) timeline.Draw();
        else if (GUILayout.Button("显示回放")) Guard(() => timeline = new AnimationStudyTimeline(clip));
    }

    private void DrawRecording()
    {
        if (capture != null)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            EditorGUILayout.LabelField($"正在录制   {capture.Count} 帧", EditorStyles.boldLabel);
            if (GUILayout.Button("停止并保存")) Guard(() => Finish(true));
            return;
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            var root = (Transform)EditorGUILayout.ObjectField("角色根节点", sourceRoot, typeof(Transform), true);
            if (root != sourceRoot) Bind(root);
            if (GUILayout.Button("使用当前选择", GUILayout.Width(104f))) Bind(Selection.activeTransform, true);
        }
        sourceAnimator = (Animator)EditorGUILayout.ObjectField("模型动画器", sourceAnimator, typeof(Animator), true);
        using var disabled = new EditorGUI.DisabledScope(PendingSave || !EditorApplication.isPlaying || !sourceRoot || !sourceAnimator);
        if (GUILayout.Button("开始录制")) Guard(() =>
        {
            var next = new AnimationStudyCapture(sourceRoot, sourceAnimator);
            EndSession();
            capture = next;
            message = null;
        });
    }

    // 手动指定的根始终优先。选中骨骼时，从最近的 Animator 和预制体层级找回角色根。
    private void Bind(Transform root, bool fromSelection = false)
    {
        var parent = root && fromSelection ? root.GetComponentInParent<Animator>(true) : null;
        var instance = parent ? PrefabUtility.GetOutermostPrefabInstanceRoot(parent.gameObject) : null;
        sourceRoot = instance ? instance.transform : parent ? parent.transform : root;
        sourceAnimator = parent ? parent : root ? root.GetComponentInChildren<Animator>(true) : null;
    }

    private void Finish(bool preview)
    {
        var active = capture;
        capture = null;
        using (active) clip = active.Finish();
        if (clip == null)
        {
            message = active.Error ?? "没有采到完整帧。";
            return;
        }
        Directory.CreateDirectory(Folder);
        string name = $"动画录像-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid().ToString("N").Substring(0, 6)}";
        Save(Path.Combine(Folder, name + "." + AnimationStudyClip.Extension));
        message = active.Error;
        if (preview) timeline = new AnimationStudyTimeline(clip);
    }

    private void Load(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        var next = AnimationStudyClip.Load(path);
        try
        {
            var preview = new AnimationStudyTimeline(next);
            EndSession();
            clip = next;
            timeline = preview;
        }
        catch
        {
            next.Dispose();
            throw;
        }
        Remember(path);
    }

    private void Save(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        clip.Save(path);
        Remember(path);
    }

    private void Remember(string path)
    {
        filePath = path;
        SessionState.SetString(LastPath, path);
        message = null;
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
