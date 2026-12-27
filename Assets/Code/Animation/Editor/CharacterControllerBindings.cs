using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using Layers = CharacterMotionLayers;

// 单个控制器的派生数据。先检查完整布局，失败时不写入角色或标定资源。
internal sealed class CharacterControllerBindings
{
    private static readonly ILookup<int, CharacterMotion> States = Enum.GetValues(typeof(CharacterMotion))
        .Cast<CharacterMotion>().Where(m => !Layers.IsNonState(m)).ToLookup(Layers.Layer);
    private readonly RunStopTiming[] stops = new RunStopTiming[Layers.StopCount];
    private readonly RunTurnTiming[] turns = new RunTurnTiming[Layers.TurnCount];
    private readonly InjuryMotionTiming[] injuries = new InjuryMotionTiming[Layers.BodyCount];
    private readonly AnimationClip[] bodyClips = new AnimationClip[Layers.BodyCount];
    private readonly FootTrackBaker tracks;
    private readonly AnimatorController controller;
    private readonly CharacterAnimationSet settings;
    private GaitMarkers markers;
    private string referencePath;

    internal CharacterControllerBindings(AnimatorController controller, CharacterAnimationSet settings)
    {
        this.controller = controller;
        this.settings = settings;
        tracks = new FootTrackBaker(settings);
        string error = ResolveController();
        if (error != null) throw new InvalidOperationException(error);
    }

    internal void Apply(List<ActorModel> models)
    {
        var poses = InjuryTrackBaker.Bake(models, bodyClips);
        using var data = new SerializedObject(settings);
        SetFloat(data.FindProperty("gaitStartPhase"), markers.leftContact);
        SetFloat(data.FindProperty("gaitRightContactPhase"), markers.rightContact);
        WriteArray(data.FindProperty("runStops"), stops, (slot, timing) =>
        {
            SetFloat(slot.FindPropertyRelative("duration"), timing?.duration ?? 0f);
            SetFloat(slot.FindPropertyRelative("frameRate"), timing?.frameRate ?? 0f);
            WriteArray(slot.FindPropertyRelative("remainingMeters"), timing?.remainingMeters ?? Array.Empty<float>(), SetFloat);
        });
        WriteArray(data.FindProperty("runTurns"), turns, (slot, timing) =>
        {
            var times = slot.FindPropertyRelative("angleTimes");
            if (!times.vector3Value.Equals(timing.angleTimes)) times.vector3Value = timing.angleTimes;
        });
        WriteArray(data.FindProperty("injuryTimings"), injuries, (slot, timing) =>
        {
            SetFloat(slot.FindPropertyRelative("duration"), timing.duration);
            SetFloat(slot.FindPropertyRelative("lowPoseTime"), timing.lowPoseTime);
        });
        WriteArray(data.FindProperty("injuryTracks"), poses, (slot, pose) =>
        {
            SetFloat(slot.FindPropertyRelative("radiusSquared"), pose.radiusSquared);
            WriteArray(slot.FindPropertyRelative("parts"), pose.parts, (item, part) =>
            {
                var region = item.FindPropertyRelative("region");
                if (region.intValue != (int)part.region) region.intValue = (int)part.region;
                WriteArray(item.FindPropertyRelative("centers"), part.centers, (point, center) =>
                {
                    if (point.vector3Value != center) point.vector3Value = center;
                });
            });
        });
        bool changed = data.ApplyModifiedPropertiesWithoutUndo();
        if (!tracks.Apply() && !changed) return;
        EditorUtility.SetDirty(settings);
        if (EditorUtility.IsPersistent(settings)) AssetDatabase.SaveAssetIfDirty(settings);
    }

    // 只登记实际变化，避免保存标定资源反复触发导入。
    private static void WriteArray<T>(SerializedProperty slots, T[] values, Action<SerializedProperty, T> write)
    {
        if (slots.arraySize != values.Length) slots.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++)
            write(slots.GetArrayElementAtIndex(i), values[i]);
    }

    private static void SetFloat(SerializedProperty property, float value)
    {
        if (property.floatValue != value) property.floatValue = value;
    }

    // 按控制器实际层与状态读取循环和停步，维护各自的时间约定。
    private string ResolveController()
    {
        var layers = controller.layers;
        var parameters = controller.parameters;
        var required = new[] { RifleRaiseMotion.TimeParameter, Layers.StopTime,
            Layers.TurnTime, Layers.MoveX, Layers.MoveZ,
            Layers.RunWeight, Layers.ArcWeight, Layers.GaitSpeed };
        if (layers.Length < Layers.Count || layers.Length > Layers.Count + 1 || required.Any(key =>
            !parameters.Any(p => p.name == key && p.type == AnimatorControllerParameterType.Float)))
            return "需要基础、步态、跑停、掉头、上身五个核心层和对应的浮点参数，末尾可附加受击层。";
        for (int i = 0; i < Layers.Count; i++)
        {
            var layer = layers[i];
            bool upper = i == Layers.Upper;
            var machine = layer.stateMachine;
            string name = Layers.Name(i);
            bool optional = i == Layers.Stop || i == Layers.Turn;
            if (layer.name != name || layer.syncedLayerIndex != -1 || layer.blendingMode != AnimatorLayerBlendingMode.Override ||
                layer.defaultWeight != (i == Layers.Base ? 1f : 0f) || (layer.avatarMask != null) != upper ||
                !machine || machine.stateMachines.Length != 0 ||
                machine.entryTransitions.Length != 0 || machine.anyStateTransitions.Length != 0)
                return $"角色动画层 {name} 的权重、遮罩或层配置不匹配。";
            var states = machine.states.ToDictionary(child => child.state.name, child => child.state);
            // 跑停、掉头显式进入选定动作，允许层为空或使用该层任一默认状态。
            if (optional && states.Count == 0) continue;
            var initial = machine.defaultState;
            if (!initial || !states.TryGetValue(initial.name, out var entry) || entry != initial ||
                (!optional && initial.name != Layers.Default(i).ToString()))
                return $"角色动画层 {name} 的默认状态无效。";

            foreach (var motion in States[i])
            {
                if (!states.Remove(motion.ToString(), out var state) && !Layers.Required(motion)) continue;
                if (!state || state.transitions.Length != 0)
                    return $"动画状态 {name}.{motion}：应有同名状态且不配置切换连线。";
                string problem;
                try { problem = ResolveState(state, motion); }
                catch (Exception error) when (optional) { problem = error.Message; }
                if (problem == null) continue;
                if (!optional) return $"动画状态 {name}.{motion}：{problem}";
                Debug.LogWarning($"已停用 {name}.{motion}，其余动作不受影响。{problem}", controller);
            }
            if (states.Count != 0) return $"角色动画层 {name} 含未知状态 {states.Keys.First()}。";
        }
        string hitError = HitMotionImporter.CheckLayer(controller, layers.ElementAtOrDefault(HitReactionLayer.Index));
        if (hitError != null) return hitError;
        markers = GaitCycleImporter.ReferenceMarkers(referencePath);
        return markers.leftContact >= 0f && markers.leftContact < 1f && markers.rightContact >= 0f &&
            markers.rightContact < 1f && markers.leftContact != markers.rightContact ? null : "参考步态接地相位无效。";
    }

    // 检查各层曲线所有权，并从实际播放片段提取时长和公共参考步态。
    private string ResolveState(AnimatorState state, CharacterMotion motion)
    {
        if (!state.motion && Layers.IsDeathIntro(motion)) return null;
        if (motion == CharacterMotion.Locomotion)
            return ResolveGaits(state);
        var clip = state.motion as AnimationClip;
        int stopIndex = Layers.StopIndex(motion);
        bool stop = stopIndex >= 0;
        bool turn = Layers.IsTurn(motion);
        bool raise = motion == CharacterMotion.RifleRaise;
        if (!clip || state.speed != 1f || state.timeParameterActive != (stop || turn || raise) ||
            (raise && state.timeParameter != RifleRaiseMotion.TimeParameter) ||
            (turn && state.timeParameter != Layers.TurnTime) ||
            (stop && state.timeParameter != Layers.StopTime) || state.speedParameterActive ||
            state.cycleOffset != 0f || state.cycleOffsetParameterActive || state.mirror || state.mirrorParameterActive)
            return "需绑定正常速度、无镜像、无循环偏移的动画片段。";
        string path = AssetDatabase.GetAssetPath(clip);
        var left = AnimationUtility.GetEditorCurve(clip, FootSupportClip.Left);
        var right = AnimationUtility.GetEditorCurve(clip, FootSupportClip.Right);
        if (raise || motion == CharacterMotion.Aim)
        {
            if (raise && (!(AssetImporter.GetAtPath(path) is RifleRaiseImporter) ||
                clip.isLooping || !Mathf.Approximately(clip.length, RifleRaiseMotion.Duration)))
                return "抬枪状态必须使用时长与抵肩标定一致的非循环步枪抬枪片段。";
            if (left != null || right != null)
                return "瞄准片段不能覆盖基础层和移动片段的双脚支撑曲线。";
            // 开启写入默认值，Animation Rigging 才能在瞄准时同步脚本设置的双臂权重。
            return state.writeDefaultValues ? null : "瞄准状态必须开启 Write Defaults，以便同步双手 IK 权重。";
        }
        if (!CoversClip(left, clip.length) || !CoversClip(right, clip.length))
            return "全身片段需要覆盖完整时长的双脚支撑曲线。";
        if (Layers.IsBodyMotion(motion) || Layers.IsDeathIntro(motion))
        {
            if (!(AssetImporter.GetAtPath(path) is InjuryMotionImporter) || clip.name != motion.ToString() ||
                clip.isLooping || !IsConstant(left, 0f) || !IsConstant(right, 0f))
                return "请选择同名的非循环全身受击片段并释放双脚支撑。";
            if (Layers.IsDeathIntro(motion)) return null;
            float low = InjuryMotionImporter.LowPoseTime(path);
            if (!(low >= 0f && low <= clip.length)) return "低姿分界超出了片段时长。";
            int slot = Layers.BodyIndex(motion);
            bodyClips[slot] = clip;
            injuries[slot] = new InjuryMotionTiming { duration = clip.length, lowPoseTime = low };
            return null;
        }
        if (motion == CharacterMotion.Idle)
        {
            if (!IsConstant(left, 1f) || !IsConstant(right, 1f)) return "待机双脚支撑应为 1。";
            if (AssetImporter.GetAtPath(path) is ConstantSupportClipImporter) tracks.Add(motion, clip, left, right);
            return null;
        }
        if (!(AssetImporter.GetAtPath(path) is ConstantSupportClipImporter) ||
            clip.isLooping || AssetDatabase.LoadMainAssetAtPath(path) != clip)
            return "跑停和掉头需要非循环的 .supportclip 主片段。";
        // 可选动作先完成采样，再登记时间标定。失败时该槽自然保持无效。
        if (turn)
        {
            var timing = ConstantSupportClipImporter.ReadTurnTiming(path);
            if (!timing.IsValid() || !HasSupport(left, right, timing.TimeAt(0f) * clip.length, timing.TimeAt(1f) * clip.length))
                return "掉头根骨转角标定无效，或实际转角采样区间没有足部支撑。";
            tracks.Add(motion, clip, left, right);
            turns[Layers.TurnIndex(motion)] = timing;
        }
        else if (stop)
        {
            var timing = ConstantSupportClipImporter.ReadStopTiming(path, clip);
            if (timing == null || !timing.IsValid() ||
                !HasSupport(left, right, 0f, (timing.remainingMeters.Length - 1) / timing.frameRate))
                return "跑停剩余位移标定无效，或制动采样区间没有足部支撑。";
            tracks.Add(motion, clip, left, right);
            stops[stopIndex] = timing;
        }
        else return "未知动作。";
        return null;
    }

    // 检查两档六方向混合与前跑弧线子树，步态层只需一个循环状态。
    private string ResolveGaits(AnimatorState state)
    {
        if (!(state.motion is BlendTree root) || !state.speedParameterActive ||
            state.speedParameter != Layers.GaitSpeed || state.speed != 1f ||
            state.timeParameterActive || state.mirror || state.cycleOffset != 0f ||
            root.blendType != BlendTreeType.Simple1D || root.blendParameter != Layers.RunWeight)
            return "移动状态需使用走跑混合树与独立步频。";
        var bands = root.children;
        if (bands.Length != 2 || bands[0].threshold != 0f || bands[1].threshold != 1f)
            return "走跑权重端点应为 0 和 1。";
        var directions = new[]
        {
            (Vector2.up, CharacterMotion.WalkForward, CharacterMotion.RunForward),
            (new Vector2(1, 1).normalized, CharacterMotion.WalkForwardRight, CharacterMotion.RunForwardRight),
            (Vector2.right, CharacterMotion.WalkRight, CharacterMotion.RunRight),
            (Vector2.down, CharacterMotion.WalkBackward, CharacterMotion.RunBackward),
            (Vector2.left, CharacterMotion.WalkLeft, CharacterMotion.RunLeft),
            (new Vector2(-1, 1).normalized, CharacterMotion.WalkForwardLeft, CharacterMotion.RunForwardLeft)
        };
        for (int band = 0; band < bands.Length; band++)
        {
            if (!(bands[band].motion is BlendTree tree) || tree.blendType != BlendTreeType.SimpleDirectional2D ||
                tree.blendParameter != Layers.MoveX || tree.blendParameterY != Layers.MoveZ)
                return "走路和跑步应按局部方向混合。";
            var children = tree.children;
            if (children.Length != directions.Length) return "走路和跑步各需六个方向。";
            foreach (var (position, walk, run) in directions)
            {
                var child = children.FirstOrDefault(item => item.position == position);
                var motion = band == 0 ? walk : run;
                string error = motion == CharacterMotion.RunForward ? CheckArc(child.motion) : CheckGait(child, motion);
                if (error != null) return error;
            }
        }
        return null;
    }

    private string CheckArc(Motion motion)
    {
        if (!(motion is BlendTree arc) || arc.blendType != BlendTreeType.Simple1D || arc.blendParameter != Layers.ArcWeight)
            return "前跑需要弧线混合。";
        var parts = arc.children;
        if (parts.Length != 3 || parts[0].threshold != -1 || parts[1].threshold != 0 || parts[2].threshold != 1)
            return "左弧跑、直跑和右弧跑的权重应为 -1、0、1。";
        return CheckGait(parts[0], CharacterMotion.RunArcLeft) ??
            CheckGait(parts[1], CharacterMotion.RunForward) ?? CheckGait(parts[2], CharacterMotion.RunArcRight);
    }

    // 每个循环都必须覆盖完整支撑曲线，且沿用同一个公共相位参考。
    private string CheckGait(ChildMotion child, CharacterMotion motion)
    {
        if (!(child.motion is AnimationClip clip) || !clip.isLooping || child.timeScale != 1f || child.mirror || child.cycleOffset != 0f)
            return "方向步态缺失或设置了额外的变速、镜像、相位偏移。";
        string path = AssetDatabase.GetAssetPath(clip);
        var left = AnimationUtility.GetEditorCurve(clip, FootSupportClip.Left);
        var right = AnimationUtility.GetEditorCurve(clip, FootSupportClip.Right);
        if (!(AssetImporter.GetAtPath(path) is GaitCycleImporter) || AssetDatabase.LoadMainAssetAtPath(path) != clip ||
            !CoversClip(left, clip.length) || !CoversClip(right, clip.length))
            return $"步态 {clip.name} 需要完整的 .gaitcycle 支撑数据。";
        string reference = GaitCycleImporter.ReferencePath(path);
        if (referencePath != null && referencePath != reference) return "走跑片段应共用同一参考步态。";
        referencePath = reference;
        tracks.Add(motion, clip, left, right);
        return null;
    }

    // 首尾覆盖完整片段，所有支撑权重有效。
    private static bool CoversClip(AnimationCurve curve, float length) =>
        length > 0f && curve != null && curve.length >= 2 && Mathf.Approximately(curve[0].time, 0f) &&
        Mathf.Approximately(curve[curve.length - 1].time, length) &&
        curve.keys.All(key => key.value >= 0f && key.value <= 1f);

    // 只要求实际采样区间内存在支撑，允许腾空、双脚同时着地及任一支撑脚切入。
    private static bool HasSupport(AnimationCurve left, AnimationCurve right, float start, float end)
    {
        bool Loaded(AnimationCurve curve) => curve.Evaluate(start) > 0f || curve.Evaluate(end) > 0f ||
            curve.keys.Any(key => key.time > start && key.time < end && key.value > 0f);
        return start >= 0f && end > start && (Loaded(left) || Loaded(right));
    }

    // 固定支撑片段由零切线的常量曲线描述，以免关键帧之间发生漂移。
    private static bool IsConstant(AnimationCurve curve, float value) =>
        curve.keys.All(key => key.value == value && key.inTangent == 0f && key.outTangent == 0f);
}

// 先逐个核对实例绑定，再按标定资源烘焙一次。禁止不同控制器先后覆盖同一份轨迹和时序。
[InitializeOnLoad]
internal sealed class CharacterGaitBuildCheck : IPreprocessBuildWithReport, IProcessSceneWithReport
{
    private static readonly string[] AssetRoots = { "Assets" };
    private static readonly Dictionary<CharacterAnimationSet, AnimatorController> BuildSources = new();
    private static bool fullRefresh;

    private static IEnumerable<T> AssetsOfType<T>(string filter) where T : UnityEngine.Object =>
        AssetDatabase.FindAssets(filter, AssetRoots).Select(AssetDatabase.GUIDToAssetPath)
            .Select(path => AssetDatabase.LoadAssetAtPath<T>(path)).Where(asset => asset);

    // 只检查独立的表现资源。逻辑模板无需控制器。
    private static IEnumerable<ActorModel> Prefabs() =>
        AssetsOfType<GameObject>("t:Prefab").Select(root => root.GetComponent<ActorModel>()).Where(model => model);

    private static bool Refresh(IEnumerable<ActorModel> extra = null, bool building = false)
    {
        var sources = building ? BuildSources : new Dictionary<CharacterAnimationSet, AnimatorController>();
        sources.Clear();
        var models = new Dictionary<CharacterAnimationSet, List<ActorModel>>();
        bool valid = true;
        foreach (var model in Prefabs())
        {
            try
            {
                var (controller, settings) = CharacterPrefabBindings.Check(model);
                if (!models.TryGetValue(settings, out var group)) models.Add(settings, group = new List<ActorModel>());
                group.Add(model);
                if (sources.TryGetValue(settings, out var other))
                {
                    if (!other || other == controller) continue;
                    // 本组停止写入，其他使用独立标定资源的角色仍可更新。
                    sources[settings] = null;
                    throw new InvalidOperationException($"{other.name} 和 {controller.name} 不能共用 {settings.name}，请分别指定标定资源。");
                }
                sources[settings] = controller;
            }
            catch (Exception error)
            {
                Debug.LogError($"{model.name} 角色绑定失败：{error.Message}", model);
                valid = false;
            }
        }

        // 模型被删除或资源键过期时，单独扫描模型无法发现大厅目录断链。
        foreach (var lobby in AssetsOfType<LobbyAssets>("t:LobbyAssets"))
            try { lobby.ValidateModels(); }
            catch (Exception error)
            {
                Debug.LogError($"{lobby.name} 的角色登记或外观无效：{error.Message}", lobby);
                valid = false;
            }

        if (extra != null && !CheckInstances(extra, sources)) valid = false;
        foreach (var pair in sources)
        {
            if (!pair.Value) continue;
            try
            {
                pair.Key.ValidateBindings();
                new CharacterControllerBindings(pair.Value, pair.Key).Apply(models[pair.Key]);
            }
            catch (Exception error)
            {
                Debug.LogError($"{pair.Key.name} 动画标定失败：{error.Message}", pair.Key);
                valid = false;
            }
        }
        return valid;
    }

    // 场景只消费预制体已经登记的组合。编辑器运行和打包遵循相同的覆盖规则。
    private static bool CheckInstances(IEnumerable<ActorModel> models, Dictionary<CharacterAnimationSet, AnimatorController> sources)
    {
        bool valid = true;
        foreach (var model in models)
        {
            try
            {
                var (controller, settings) = CharacterPrefabBindings.Check(model);
                if (sources.TryGetValue(settings, out var expected) && !expected) continue;
                if (controller != expected)
                    throw new InvalidOperationException("场景覆盖与预制体烘焙的控制器或标定资源不一致。");
            }
            catch (Exception error)
            {
                Debug.LogError($"{model.name} 场景绑定失败：{error.Message}", model);
                valid = false;
            }
        }
        return valid;
    }

    private static IEnumerable<ActorModel> InScene(Scene scene) => scene.isLoaded
        ? scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ActorModel>(true))
        : Enumerable.Empty<ActorModel>();

    [MenuItem("CONTEXT/ActorModel/更新动画状态与步态")]
    private static void RefreshSelected(MenuCommand command)
    {
        var model = (ActorModel)command.context;
        Refresh(EditorUtility.IsPersistent(model) ? null : new[] { model });
    }

    // 同轮变更以完整校验为先。单改局部受击片段或遮罩时不实例化角色烘焙全身轨迹。
    internal static void ScheduleRefresh(IEnumerable<string> paths, bool reload = false)
    {
        if (reload || paths.Any(IsBindingAsset)) fullRefresh = true;
        else if (!paths.Any(path => path.EndsWith(".hitmotion", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".mask", StringComparison.OrdinalIgnoreCase))) return;
        EditorApplication.delayCall -= RefreshAfterImport;
        EditorApplication.delayCall += RefreshAfterImport;
    }

    private static bool IsBindingAsset(string path) =>
        path.EndsWith(".controller", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".gaitcycle", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".supportclip", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".riflepose", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".bodymotion", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) &&
            (AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(CharacterAnimationSet) ||
             AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(LobbyAssets));

    private static void RefreshAfterImport()
    {
        bool refreshAll = fullRefresh;
        fullRefresh = false;
        if (EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer) return;
        if (refreshAll)
        {
            Refresh();
            return;
        }
        foreach (var controller in AssetsOfType<AnimatorController>("t:AnimatorController"))
        {
            var layer = controller.layers.ElementAtOrDefault(HitReactionLayer.Index);
            if (layer?.name != HitReactionLayer.Name) continue;
            string error = HitMotionImporter.CheckLayer(controller, layer);
            if (error != null) Debug.LogError($"{controller.name} 局部受击配置无效：{error}", controller);
        }
    }

    static CharacterGaitBuildCheck() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

    private static void OnPlayModeChanged(PlayModeStateChange change)
    {
        if (change != PlayModeStateChange.ExitingEditMode) return;
        var scenes = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt);
        if (!Refresh(scenes.SelectMany(InScene))) EditorApplication.isPlaying = false;
    }

    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        if (!Refresh(building: true)) throw new BuildFailedException("角色或动画绑定无效，详见控制台。");
    }

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        if (report != null && !CheckInstances(InScene(scene), BuildSources))
            throw new BuildFailedException($"{scene.path} 的角色绑定无效，详见控制台。");
    }
}

internal sealed class CharacterControllerImportHook : AssetPostprocessor
{
    private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom, bool didDomainReload) =>
        CharacterGaitBuildCheck.ScheduleRefresh(imported.Concat(deleted).Concat(moved).Concat(movedFrom), didDomainReload);
}

// 也覆盖保存控制器时未重新导入的情况。
internal sealed class CharacterControllerSaveHook : AssetModificationProcessor
{
    private static string[] OnWillSaveAssets(string[] paths)
    {
        CharacterGaitBuildCheck.ScheduleRefresh(paths);
        return paths;
    }
}
