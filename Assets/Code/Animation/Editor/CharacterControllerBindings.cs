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
    private const string PlayerPrefabGuid = "5e247c19a142f674d9455fcb1a949e31";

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
        path == AssetDatabase.GUIDToAssetPath(PlayerPrefabGuid);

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
        var path = AssetDatabase.GUIDToAssetPath(PlayerPrefabGuid);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (!prefab || !prefab.TryGetComponent<Player>(out var player))
        {
            Debug.LogError("找不到项目玩家预制体或其 Player 组件。");
            return false;
        }
        return Synchronize(player);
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
        var expected = new GaitFootContacts[CharacterMotionLayers.GaitCount];
        string problem = ResolveController(controller, expected);
        if (!serialized.FindProperty("gaitSettings").objectReferenceValue)
            problem = "角色缺少步态速度和待机接触标定。";
        if (problem != null)
        {
            Debug.LogError($"{player.name}：{problem}", player);
            expected = Array.Empty<GaitFootContacts>();
        }

        var bindings = serialized.FindProperty("controllerGaits");
        if (bindings.arraySize != expected.Length)
            bindings.arraySize = expected.Length;
        for (int i = 0; i < expected.Length; i++)
        {
            var slot = bindings.GetArrayElementAtIndex(i);
            if (slot.objectReferenceValue != expected[i])
                slot.objectReferenceValue = expected[i];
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

    // 按控制器实际层与状态读取片段，维护播放代码依赖的层、遮罩和时间约定。
    private static string ResolveController(AnimatorController controller, GaitFootContacts[] result)
    {
        if (!controller)
            return "模型缺少可解析的 Animator Controller。";
        var layers = controller.layers;
        if (layers.Length != 2 || controller.parameters.Length != 0)
            return "角色控制器应包含基础层和上身层，切换参数应为空。";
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
            for (int j = 0; j < CharacterMotionLayers.MotionCount; j++)
            {
                var motion = (CharacterMotion)j;
                if (CharacterMotionLayers.Layer(motion) != i)
                    continue;
                var state = children.FirstOrDefault(child => child.state && child.state.name == motion.ToString()).state;
                string problem = ResolveState(state, motion, result);
                if (problem != null)
                    return $"动画状态 {name}.{motion}：{problem}";
            }
            if (children.Length != (upper ? 1 : CharacterMotionLayers.MotionCount - 1))
                return $"角色动画层 {name} 的状态数量不匹配。";
        }
        return null;
    }

    // 走跑状态取同一制作文件的足部数据，其余状态只校验播放设置。
    private static string ResolveState(AnimatorState state, CharacterMotion motion, GaitFootContacts[] result)
    {
        if (!state || state.transitions.Length != 0)
            return "应有同名状态且不配置切换连线。";
        var clip = state.motion as AnimationClip;
        if (!clip || state.speed != 1f || state.timeParameterActive || state.speedParameterActive ||
            state.cycleOffset != 0f || state.cycleOffsetParameterActive || state.mirror || state.mirrorParameterActive)
            return "需绑定正常速度、无镜像、无循环偏移的动画片段。";
        if (!CharacterMotionLayers.IsGait(motion))
            return null;

        string path = AssetDatabase.GetAssetPath(clip);
        if (!(AssetImporter.GetAtPath(path) is GaitCycleImporter) || AssetDatabase.LoadMainAssetAtPath(path) != clip)
            return $"片段 {clip.name} 缺少配套足部数据，请选择 .gaitcycle 生成的主片段。";
        var contacts = AssetDatabase.LoadAllAssetsAtPath(path).OfType<GaitFootContacts>().ToArray();
        if (contacts.Length != 1 || contacts[0].duration <= 0f || contacts[0].duration != clip.length ||
            contacts[0].left == null || contacts[0].right == null)
            return $"片段 {clip.name} 的足部曲线或烘焙时长无效（{path}）。";
        result[CharacterMotionLayers.GaitIndex(motion)] = contacts[0];
        return null;
    }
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
