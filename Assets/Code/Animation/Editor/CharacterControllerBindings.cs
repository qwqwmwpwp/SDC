using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

// 从模型控制器生成运行时步态，并在导入结束后刷新项目玩家预制体。
internal sealed class CharacterControllerBindings : AssetPostprocessor
{
    private static readonly string[] PlayerPrefabs =
    {
        "5e247c19a142f674d9455fcb1a949e31", "b7fc254e7ade60b45812275b2ffd5fe2"
    };

    // 在资源导入完毕后合并刷新请求，确保派生曲线已经可读。
    private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom, bool didDomainReload)
    {
        if (didDomainReload || imported.Concat(deleted).Concat(moved).Concat(movedFrom).Any(IsBindingAsset))
            ScheduleRefresh();
    }

    // 识别可能改变状态或同源足部数据的资源。
    internal static bool IsBindingAsset(string path) =>
        path.EndsWith(".controller", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".gaitcycle", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".supportclip", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".riflepose", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".bodymotion", StringComparison.OrdinalIgnoreCase) ||
        PlayerPrefabs.Any(guid => path == AssetDatabase.GUIDToAssetPath(guid));

    // 避免多个资源保存或导入时对同一预制体重复写入。
    internal static void ScheduleRefresh()
    {
        EditorApplication.delayCall -= RefreshAfterImport;
        EditorApplication.delayCall += RefreshAfterImport;
    }

    // 在编辑状态报告无效状态绑定并清空失效的缓存。
    private static void RefreshAfterImport()
    {
        if (!EditorApplication.isPlayingOrWillChangePlaymode && !BuildPipeline.isBuildingPlayer)
            RefreshPlayerPrefab();
    }

    // 只在派生结果有变化时持久化项目玩家的步态绑定。
    internal static bool RefreshPlayerPrefab()
    {
        bool valid = true;
        foreach (var guid in PlayerPrefabs)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!prefab || !prefab.TryGetComponent<Player>(out var player))
            {
                Debug.LogError($"找不到玩家预制体 {guid} 或其 Player 组件。");
                valid = false;
                continue;
            }
            valid &= Synchronize(player);
        }
        return valid;
    }

    // 允许从组件菜单按选中角色自己的控制器重新生成绑定。
    [MenuItem("CONTEXT/Player/更新动画状态与步态")]
    private static void RefreshSelected(MenuCommand command) => Synchronize((Player)command.context);

    // 先解析全部状态，再一次替换绑定；无效配置使用空表以撤销旧结果。
    internal static bool Synchronize(Player player)
    {
        var serialized = new SerializedObject(player);
        var animator = serialized.FindProperty("modelAnimator").objectReferenceValue as Animator;
        var controller = animator ? animator.runtimeAnimatorController as AnimatorController : null;
        var stops = new RunStopTiming[2];
        var turns = new RunTurnTiming[CharacterMotionLayers.TurnCount];
        var injuries = new InjuryMotionTiming[CharacterMotionLayers.BodyCount];
        string problem = ResolveController(controller, stops, turns, injuries, out var markers);
        if (animator && !animator.GetComponent<FootSupportChannels>())
            problem = "模型 Animator 缺少双脚支撑通道。";
        var settings = serialized.FindProperty("gaitSettings").objectReferenceValue as CharacterAnimationSet;
        if (!settings)
            problem = "角色缺少步态速度标定。";
        else if (problem == null)
        {
            try
            {
                settings.ValidateBindings();
            }
            catch (ArgumentException error)
            {
                problem = error.Message;
            }
        }
        if (problem != null)
        {
            Debug.LogError($"{player.name}：{problem}", player);
            stops = Array.Empty<RunStopTiming>();
            turns = Array.Empty<RunTurnTiming>();
            injuries = Array.Empty<InjuryMotionTiming>();
            markers = default;
        }

        SetFloat(serialized.FindProperty("gaitStartPhase"), markers.leftContact);
        SetFloat(serialized.FindProperty("gaitRightContactPhase"), markers.rightContact);
        WriteStops(serialized.FindProperty("runStops"), stops);
        var turnSlots = serialized.FindProperty("runTurns");
        if (turnSlots.arraySize != turns.Length) turnSlots.arraySize = turns.Length;
        for (int i = 0; i < turns.Length; i++)
        {
            var slot = turnSlots.GetArrayElementAtIndex(i);
            var times = slot.FindPropertyRelative("angleTimes");
            var exit = slot.FindPropertyRelative("exitLeft");
            if (times.vector3Value != turns[i].angleTimes) times.vector3Value = turns[i].angleTimes;
            if (exit.boolValue != turns[i].exitLeft) exit.boolValue = turns[i].exitLeft;
        }
        var injurySlots = serialized.FindProperty("injuryTimings");
        if (injurySlots.arraySize != injuries.Length) injurySlots.arraySize = injuries.Length;
        for (int i = 0; i < injuries.Length; i++)
        {
            var slot = injurySlots.GetArrayElementAtIndex(i);
            SetFloat(slot.FindPropertyRelative("duration"), injuries[i].duration);
            SetFloat(slot.FindPropertyRelative("lowPoseTime"), injuries[i].lowPoseTime);
        }
        if (serialized.ApplyModifiedPropertiesWithoutUndo() && EditorUtility.IsPersistent(player))
        {
            var root = player.transform.root.gameObject;
            PrefabUtility.SavePrefabAsset(root, out bool saved);
            if (!saved)
            {
                Debug.LogError($"无法保存 {root.name} 的步态绑定。", root);
                return false;
            }
        }
        return problem == null;
    }

    // 只在值变化时登记序列化修改，避免保存预制体反复触发导入。
    private static void SetFloat(SerializedProperty property, float value)
    {
        if (property.floatValue != value)
            property.floatValue = value;
    }

    // 将实际片段的距离采样和时长同步到运行时使用的左右脚槽位。
    private static void WriteStops(SerializedProperty slots, RunStopTiming[] stops)
    {
        if (slots.arraySize != stops.Length)
            slots.arraySize = stops.Length;
        for (int i = 0; i < stops.Length; i++)
        {
            var slot = slots.GetArrayElementAtIndex(i);
            var timing = stops[i] ?? new RunStopTiming { remainingMeters = Array.Empty<float>() };
            SetFloat(slot.FindPropertyRelative("duration"), timing.duration);
            SetFloat(slot.FindPropertyRelative("frameRate"), timing.frameRate);
            var samples = slot.FindPropertyRelative("remainingMeters");
            if (samples.arraySize != timing.remainingMeters.Length)
                samples.arraySize = timing.remainingMeters.Length;
            for (int j = 0; j < samples.arraySize; j++)
                SetFloat(samples.GetArrayElementAtIndex(j), timing.remainingMeters[j]);
        }
    }

    // 按控制器实际层与状态读取循环和停步，维护各自的时间约定。
    private static string ResolveController(AnimatorController controller, RunStopTiming[] stops,
        RunTurnTiming[] turns, InjuryMotionTiming[] injuries, out GaitMarkers markers)
    {
        markers = default;
        string referencePath = null;
        if (!controller)
            return "模型缺少可解析的 Animator Controller。";
        var layers = controller.layers;
        var parameters = controller.parameters;
        var required = new[] { RifleRaiseMotion.TimeParameter, CharacterMotionLayers.StopTime,
            CharacterMotionLayers.TurnTime, CharacterMotionLayers.MoveX, CharacterMotionLayers.MoveZ,
            CharacterMotionLayers.RunWeight, CharacterMotionLayers.ArcWeight, CharacterMotionLayers.GaitSpeed };
        if (layers.Length != 2 || required.Any(key =>
            !parameters.Any(p => p.name == key && p.type == AnimatorControllerParameterType.Float)))
            return "需要基础层、上身层以及移动混合和动作时间浮点参数。";
        for (int i = 0; i < layers.Length; i++)
        {
            var layer = layers[i];
            bool upper = i == CharacterMotionLayers.Upper;
            var machine = layer.stateMachine;
            string name = upper ? CharacterMotionLayers.UpperName : CharacterMotionLayers.BaseName;
            var expectedDefault = upper ? CharacterMotion.Aim : CharacterMotion.Idle;
            if (layer.name != name || layer.syncedLayerIndex != -1 || layer.blendingMode != AnimatorLayerBlendingMode.Override ||
                (layer.avatarMask != null) != upper || !machine || !machine.defaultState ||
                machine.defaultState.name != expectedDefault.ToString() || machine.stateMachines.Length != 0 ||
                machine.entryTransitions.Length != 0 || machine.anyStateTransitions.Length != 0)
                return $"角色动画层 {name} 的默认状态、遮罩或层配置不匹配。";
            var children = machine.states;
            int expectedCount = 0;
            for (int j = 0; j < CharacterMotionLayers.MotionCount; j++)
            {
                var motion = (CharacterMotion)j;
                if (CharacterMotionLayers.Layer(motion) != i || CharacterMotionLayers.IsRecordingOnly(motion))
                    continue;
                var state = children.FirstOrDefault(child => child.state && child.state.name == motion.ToString()).state;
                if (!state && !CharacterMotionLayers.Required(motion)) continue;
                expectedCount++;
                string problem = ResolveState(state, motion, stops, turns, injuries, ref referencePath);
                if (problem != null && (CharacterMotionLayers.IsStop(motion) || CharacterMotionLayers.IsTurn(motion)))
                {
                    Debug.LogWarning($"{motion} 已回退到基础步态。{problem}", controller);
                    continue;
                }
                if (problem != null)
                    return $"动画状态 {name}.{motion}：{problem}";
            }
            if (children.Length != expectedCount)
                return $"角色动画层 {name} 的状态数量不匹配。";
        }
        markers = GaitCycleImporter.ReferenceMarkers(referencePath);
        return markers.leftContact >= 0f && markers.leftContact < 1f && markers.rightContact >= 0f &&
            markers.rightContact < 1f && markers.leftContact != markers.rightContact ? null : "参考步态接地相位无效。";
    }

    // 检查各层曲线所有权，并从实际播放片段提取时长和公共参考步态。
    private static string ResolveState(AnimatorState state, CharacterMotion motion,
        RunStopTiming[] stops, RunTurnTiming[] turns, InjuryMotionTiming[] injuries, ref string referencePath)
    {
        if (!state || state.transitions.Length != 0)
            return "应有同名状态且不配置切换连线。";
        if (!state.motion && CharacterMotionLayers.IsDeathIntro(motion)) return null;
        if (motion == CharacterMotion.Locomotion)
            return ResolveGaits(state, ref referencePath);
        var clip = state.motion as AnimationClip;
        bool stop = CharacterMotionLayers.IsStop(motion);
        bool turn = CharacterMotionLayers.IsTurn(motion);
        bool raise = motion == CharacterMotion.RifleRaise;
        if (!clip || state.speed != 1f || state.timeParameterActive != (stop || turn || raise) ||
            (raise && state.timeParameter != RifleRaiseMotion.TimeParameter) ||
            (turn && state.timeParameter != CharacterMotionLayers.TurnTime) ||
            (stop && state.timeParameter != CharacterMotionLayers.StopTime) || state.speedParameterActive ||
            state.cycleOffset != 0f || state.cycleOffsetParameterActive || state.mirror || state.mirrorParameterActive)
            return "需绑定正常速度、无镜像、无循环偏移的动画片段。";
        var left = AnimationUtility.GetEditorCurve(clip, FootSupportClip.Left);
        var right = AnimationUtility.GetEditorCurve(clip, FootSupportClip.Right);
        if (raise || motion == CharacterMotion.Aim)
        {
            if (raise && (!(AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(clip)) is RifleRaiseImporter) ||
                clip.isLooping || !Mathf.Approximately(clip.length, RifleRaiseMotion.Duration)))
                return "抬枪状态必须使用时长与抵肩标定一致的非循环步枪抬枪片段。";
            if (left != null || right != null)
                return "瞄准片段不能包含左右脚支撑曲线，双脚支撑由基础层驱动。";
            // 开启写入默认值，Animation Rigging 才能在瞄准时同步脚本设置的双臂权重。
            return state.writeDefaultValues ? null : "瞄准状态必须开启 Write Defaults，以便同步双手 IK 权重。";
        }
        if (!CoversClip(left, clip.length) || !CoversClip(right, clip.length))
            return "基础层片段需要覆盖完整时长的双脚支撑曲线。";
        if (CharacterMotionLayers.IsBodyMotion(motion) || CharacterMotionLayers.IsDeathIntro(motion))
        {
            string source = AssetDatabase.GetAssetPath(clip);
            if (!(AssetImporter.GetAtPath(source) is InjuryMotionImporter) || clip.name != motion.ToString() ||
                clip.isLooping || !IsConstant(left, 0f) || !IsConstant(right, 0f))
                return "请选择同名的非循环全身受击片段并释放双脚支撑。";
            if (CharacterMotionLayers.IsDeathIntro(motion)) return null;
            float low = InjuryMotionImporter.LowPoseTime(source);
            if (!(low >= 0f && low <= clip.length)) return "低姿分界超出了片段时长。";
            injuries[CharacterMotionLayers.BodyIndex(motion)] =
                new InjuryMotionTiming { duration = clip.length, lowPoseTime = low };
            return null;
        }
        if (motion == CharacterMotion.Idle)
            return IsConstant(left, 1f) && IsConstant(right, 1f) ? null : "待机双脚支撑应为 1。";

        string path = AssetDatabase.GetAssetPath(clip);
        if (turn)
        {
            if (!(AssetImporter.GetAtPath(path) is ConstantSupportClipImporter) || clip.isLooping ||
                AssetDatabase.LoadMainAssetAtPath(path) != clip)
                return "掉头需要非循环的 .supportclip 主片段。";
            int index = CharacterMotionLayers.TurnIndex(motion);
            var timing = ConstantSupportClipImporter.ReadTurnTiming(path);
            bool entryLeft = index % 2 == 1;
            if (!timing.IsValid() || (entryLeft ? left : right).Evaluate(0f) <= (entryLeft ? right : left).Evaluate(0f) ||
                (timing.exitLeft ? left : right).Evaluate(clip.length) <= (timing.exitLeft ? right : left).Evaluate(clip.length))
                return "掉头根骨转角标定或入口、出口支撑脚无效。";
            turns[index] = timing;
            return null;
        }
        if (stop)
        {
            if (!(AssetImporter.GetAtPath(path) is ConstantSupportClipImporter) || clip.isLooping ||
                AssetDatabase.LoadMainAssetAtPath(path) != clip)
                return "请选择非循环的 .supportclip 停步主片段。";
            bool leftBrake = motion == CharacterMotion.RunStopLeftFoot;
            if ((leftBrake ? right : left).Evaluate(0f) <= (leftBrake ? left : right).Evaluate(0f))
                return "停步入口的承重脚应与制动脚相反。";
            var timing = ConstantSupportClipImporter.ReadStopTiming(path, clip);
            if (timing == null || !timing.IsValid())
                return "停步片段的双脚曲线或剩余位移标定无效。";
            stops[leftBrake ? 0 : 1] = timing;
            return null;
        }
        return "未知动作。";
    }

    // 检查两档六方向混合与前跑弧线子树，基础层只需一个循环状态。
    private static string ResolveGaits(AnimatorState state, ref string referencePath)
    {
        if (!(state.motion is BlendTree root) || !state.speedParameterActive ||
            state.speedParameter != CharacterMotionLayers.GaitSpeed || state.speed != 1f ||
            state.timeParameterActive || state.mirror || state.cycleOffset != 0f ||
            root.blendType != BlendTreeType.Simple1D || root.blendParameter != CharacterMotionLayers.RunWeight)
            return "移动状态需使用走跑混合树与独立步频。";
        var bands = root.children;
        if (bands.Length != 2 || bands[0].threshold != 0f || bands[1].threshold != 1f)
            return "走跑权重端点应为 0 和 1。";
        var positions = new[] { Vector2.up, new Vector2(1, 1).normalized, Vector2.right,
            Vector2.down, Vector2.left, new Vector2(-1, 1).normalized };
        for (int band = 0; band < bands.Length; band++)
        {
            if (!(bands[band].motion is BlendTree tree) || tree.blendType != BlendTreeType.SimpleDirectional2D ||
                tree.blendParameter != CharacterMotionLayers.MoveX || tree.blendParameterY != CharacterMotionLayers.MoveZ)
                return "走路和跑步应按局部方向混合。";
            var children = tree.children;
            if (children.Length != positions.Length) return "走路和跑步各需六个方向。";
            foreach (var position in positions)
            {
                var child = children.FirstOrDefault(item => item.position == position);
                if (band == 1 && position == Vector2.up)
                {
                    if (!(child.motion is BlendTree arc) || arc.blendType != BlendTreeType.Simple1D ||
                        arc.blendParameter != CharacterMotionLayers.ArcWeight)
                        return "前跑需要弧线混合。";
                    var parts = arc.children;
                    if (parts.Length != 3) return "弧线需要左弧跑、直跑和右弧跑。";
                    for (int i = 0; i < parts.Length; i++)
                    {
                        if (parts[i].threshold != i - 1) return "弧线权重应为 -1、0、1。";
                        string error = CheckGait(parts[i], ref referencePath);
                        if (error != null) return error;
                    }
                }
                else
                {
                    string error = CheckGait(child, ref referencePath);
                    if (error != null) return error;
                }
            }
        }
        return null;
    }

    // 每个循环都必须覆盖完整支撑曲线，且沿用同一个公共相位参考。
    private static string CheckGait(ChildMotion child, ref string referencePath)
    {
        if (!(child.motion is AnimationClip clip) || !clip.isLooping || child.timeScale != 1f || child.mirror || child.cycleOffset != 0f)
            return "方向步态缺失或设置了额外的变速、镜像、相位偏移。";
        string path = AssetDatabase.GetAssetPath(clip);
        if (!(AssetImporter.GetAtPath(path) is GaitCycleImporter) || AssetDatabase.LoadMainAssetAtPath(path) != clip ||
            !CoversClip(AnimationUtility.GetEditorCurve(clip, FootSupportClip.Left), clip.length) ||
            !CoversClip(AnimationUtility.GetEditorCurve(clip, FootSupportClip.Right), clip.length))
            return $"步态 {clip.name} 需要完整的 .gaitcycle 支撑数据。";
        string reference = GaitCycleImporter.ReferencePath(path);
        if (referencePath != null && referencePath != reference) return "走跑片段应共用同一参考步态。";
        referencePath = reference;
        return null;
    }

    // 确认支撑曲线在片段秒制时间轴上有完整的首尾端点。
    private static bool CoversClip(AnimationCurve curve, float length) =>
        length > 0f && curve != null && curve.length >= 2 && Mathf.Approximately(curve[0].time, 0f) &&
        Mathf.Approximately(curve[curve.length - 1].time, length);

    // 固定支撑片段由零切线的常量曲线描述，以免关键帧之间发生漂移。
    private static bool IsConstant(AnimationCurve curve, float value) =>
        curve.keys.All(key => key.value == value && key.inTangent == 0f && key.outTangent == 0f);
}

// 捕获编辑器内保存控制器的情况，覆盖原生资源无需重新导入的保存路径。
internal sealed class CharacterControllerSaveHook : AssetModificationProcessor
{
    // 等控制器保存完毕后更新其派生数据。
    private static string[] OnWillSaveAssets(string[] paths)
    {
        if (paths.Any(CharacterControllerBindings.IsBindingAsset))
            CharacterControllerBindings.ScheduleRefresh();
        return paths;
    }
}

// 进入运行或构建前按实际控制器更新预制体及场景覆盖。
[InitializeOnLoad]
internal sealed class CharacterGaitBuildCheck : IPreprocessBuildWithReport, IProcessSceneWithReport
{
    public int callbackOrder => 0;

    // 编辑器域重载后登记进入运行模式的检查。
    static CharacterGaitBuildCheck() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

    // 在场景开始运行前刷新预制体与所有已加载场景中的角色。
    private static void OnPlayModeChanged(PlayModeStateChange change)
    {
        if (change != PlayModeStateChange.ExitingEditMode)
            return;
        bool valid = CharacterControllerBindings.RefreshPlayerPrefab();
        for (int i = 0; i < SceneManager.sceneCount; i++)
            valid &= RefreshScene(SceneManager.GetSceneAt(i));
        if (!valid)
            EditorApplication.isPlaying = false;
    }

    // 构建开始时校验项目玩家，供运行时实例化使用。
    public void OnPreprocessBuild(BuildReport report)
    {
        if (!CharacterControllerBindings.RefreshPlayerPrefab())
            throw new BuildFailedException("项目玩家的步态绑定无效，详见控制台。");
    }

    // 在构建场景副本上解析实际组件配置，包括覆盖控制器的预制体实例。
    public void OnProcessScene(Scene scene, BuildReport report)
    {
        if (report != null && !RefreshScene(scene))
            throw new BuildFailedException($"{scene.path} 的角色步态绑定无效，详见控制台。");
    }

    // 包含尚未激活的角色，防止后续启用时使用旧缓存。
    private static bool RefreshScene(Scene scene)
    {
        if (!scene.isLoaded)
            return true;
        bool valid = true;
        foreach (var root in scene.GetRootGameObjects())
            foreach (var player in root.GetComponentsInChildren<Player>(true))
                valid &= CharacterControllerBindings.Synchronize(player);
        return valid;
    }
}
