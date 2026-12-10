using System;
using System.IO;
using UnityEditor;
using UnityEngine;

// 提供从选择研究对象到录制、保存、加载及同步对照的一体化编辑器入口。
internal sealed class AnimationStudyWindow : EditorWindow
{
    private const string LastFile = "SDC.AnimationStudy.LastFile";
    [SerializeField] private Transform sourceRoot;
    [SerializeField] private Animator sourceAnimator;
    private AnimationStudyCapture observation;
    [NonSerialized] private AnimationStudyClip clip;
    private AnimationStudyTimeline timeline;
    private Vector2 scroll;
    private string filePath, message;
    private bool restore, showCapture = true;
    private double nextCaptureRepaint;

    // 打开动画研究工具并允许从当前选中的角色开始绑定。
    [MenuItem("Tools/SDC/动画流转研究")]
    private static void Open()
    {
        var window = GetWindow<AnimationStudyWindow>("动画流转研究");
        window.minSize = new Vector2(500f, 420f);
        window.Show();
    }

    // 订阅编辑器时钟和运行模式退出，以保留最后一个完整帧。
    private void OnEnable()
    {
        restore = true;
        EditorApplication.update += Tick;
        EditorApplication.playModeStateChanged += ModeChanged;
    }

    // 在停止运行前落盘并解除源角色监听。
    private void ModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingPlayMode && observation != null)
            Guard(() => Finish(false));
    }

    // 窗口关闭时保存活动片段并清理所有临时对象。
    private void OnDisable()
    {
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= ModeChanged;
        if (observation != null) Guard(() => Finish(false));
        timeline?.Dispose();
        timeline = null;
    }

    // 目标消失时结束录制，并使用编辑器时钟推进当前回放。
    private void Tick()
    {
        if (restore)
        {
            restore = false;
            string previous = SessionState.GetString(LastFile, "");
            if (clip == null && File.Exists(previous)) Guard(() => Load(previous));
            else if (clip != null && timeline == null) Guard(BuildTimeline);
        }
        if (observation != null && observation.Ended) Guard(() => Finish(true));
        if (observation == null)
        {
            if (timeline != null && timeline.Tick()) Repaint();
        }
        else if (EditorApplication.timeSinceStartup >= nextCaptureRepaint)
        {
            nextCaptureRepaint = EditorApplication.timeSinceStartup + 0.2;
            Repaint();
        }
    }

    // 绘制绑定、文件和研究面板。
    private void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        try
        {
            showCapture = EditorGUILayout.Foldout(showCapture, "录制对象", true);
            if (showCapture) DrawCapture();
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(observation != null))
                    if (GUILayout.Button("打开录像…"))
                    {
                        string path = EditorUtility.OpenFilePanel("打开动画录像", Folder(), "json");
                        if (!string.IsNullOrEmpty(path)) Guard(() => Load(path));
                    }
                using (new EditorGUI.DisabledScope(clip == null))
                    if (GUILayout.Button("另存为…"))
                    {
                        string path = EditorUtility.SaveFilePanel("保存动画录像", Folder(), "动画录像", "json");
                        if (!string.IsNullOrEmpty(path)) Guard(() => Save(path));
                    }
            }
            if (!string.IsNullOrEmpty(filePath)) EditorGUILayout.SelectableLabel(filePath, EditorStyles.miniLabel, GUILayout.Height(18));
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.Info);
            if (observation == null)
            {
                if (timeline != null) timeline.Draw();
                else if (clip != null && GUILayout.Button("打开回放")) Guard(BuildTimeline);
            }
        }
        finally { EditorGUILayout.EndScrollView(); }
    }

    // 只在运行中允许观察，观察和录制分开以便保留切入前的历史。
    private void DrawCapture()
    {
        using (new EditorGUI.DisabledScope(observation != null))
        {
            EditorGUI.BeginChangeCheck();
            var target = (Transform)EditorGUILayout.ObjectField("角色根节点", sourceRoot, typeof(Transform), true);
            if (EditorGUI.EndChangeCheck()) Bind(target);
            sourceAnimator = (Animator)EditorGUILayout.ObjectField("模型动画器", sourceAnimator, typeof(Animator), true);
            if (GUILayout.Button("使用当前选中角色"))
            {
                var go = Selection.activeGameObject;
                var player = go ? go.GetComponentInParent<Player>() : null;
                Bind(player ? player.transform : go ? go.transform : null);
            }
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || observation != null || !sourceRoot || !sourceAnimator))
                if (GUILayout.Button("开始观察"))
                    Guard(() => {
                        observation = new AnimationStudyCapture(sourceRoot, sourceAnimator);
                        timeline?.Pause();
                        message = "";
                    });
            using (new EditorGUI.DisabledScope(observation == null || observation.Recording))
                if (GUILayout.Button("开始录制")) observation.Begin();
            using (new EditorGUI.DisabledScope(observation == null))
                if (GUILayout.Button(observation != null && observation.Recording ? "停止并保存" : "结束观察"))
                    Guard(() => Finish(true));
        }
        if (observation != null)
            EditorGUILayout.LabelField(observation.Recording ? $"已录制 {observation.Count} 帧" : "观察中，可开始录制");
        else if (!EditorApplication.isPlaying)
            EditorGUILayout.LabelField("进入 Play Mode 后可录制。已有录像可直接打开。", EditorStyles.miniLabel);
    }

    // 按 SDC 的动画层选定模型，保留手动指定其他动画器的入口。
    private void Bind(Transform target)
    {
        sourceRoot = target;
        sourceAnimator = null;
        if (!target) return;
        foreach (var animator in target.GetComponentsInChildren<Animator>(true))
        {
            if (animator.runtimeAnimatorController && animator.GetLayerIndex(CharacterMotionLayers.UpperName) == 1)
            {
                sourceAnimator = animator;
                break;
            }
        }
    }

    // 停止采样并自动保存唯一文件，保存异常时仍保留内存片段供另存。
    private void Finish(bool preview)
    {
        var active = observation;
        observation = null;
        var recorded = active.Finish();
        if (recorded == null) return;
        timeline?.Dispose();
        timeline = null;
        clip = recorded;
        filePath = null;
        string folder = Folder();
        Directory.CreateDirectory(folder);
        Save(Path.Combine(folder, "动画录像-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json"));
        if (preview) BuildTimeline();
    }

    // 获取片段的默认存放目录。
    private static string Folder() => Path.Combine(Application.persistentDataPath, "AnimationStudies");

    // 成功落盘后登记可跨运行模式恢复的文件路径。
    private void Save(string path)
    {
        clip.Validate();
        clip.Save(path);
        filePath = path;
        SessionState.SetString(LastFile, path);
        message = "";
    }

    // 先完整验证新文件及预览资源，再替换当前已打开的研究片段。
    private void Load(string path)
    {
        var candidate = JsonUtility.FromJson<AnimationStudyClip>(File.ReadAllText(path));
        if (candidate == null) throw new InvalidDataException("文件为空或格式无效。");
        candidate.Validate();
        var next = new AnimationStudyTimeline(candidate);
        timeline?.Dispose();
        clip = candidate;
        timeline = next;
        filePath = path;
        SessionState.SetString(LastFile, path);
        message = "";
    }

    // 在当前模式建立预览及时间轴。
    private void BuildTimeline()
    {
        timeline = new AnimationStudyTimeline(clip);
        message = "";
    }

    // 将文件与资源错误显示在研究工具中，允许重新选择或保存。
    private void Guard(Action action)
    {
        try { action(); }
        catch (ExitGUIException) { throw; }
        catch (Exception error)
        {
            message = error.Message;
            Debug.LogWarning("动画流转研究：" + message);
        }
    }
}
