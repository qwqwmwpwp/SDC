using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// 从独立时钟读取画面帧末姿势。源对象上不挂脚本，也不驱动或修改其动画器。
internal sealed class AnimationStudyCapture : IDisposable
{
    private readonly Transform root;
    private readonly Animator animator;
    private readonly AnimationStudyFrameClock clock;
    private AnimationStudyClip clip = new AnimationStudyClip();
    private readonly List<Transform> nodes = new List<Transform>(512);
    private readonly List<Renderer> renderers = new List<Renderer>();
    private readonly List<Material> materials = new List<Material>();
    private readonly List<AnimatorClipInfo> current = new List<AnimatorClipInfo>(16);
    private readonly List<AnimatorClipInfo> next = new List<AnimatorClipInfo>(16);
    private readonly Dictionary<AnimationClip, string> names = new Dictionary<AnimationClip, string>();
    private readonly HashSet<string> labels = new HashSet<string>();
    private readonly Dictionary<Transform, int> indices = new Dictionary<Transform, int>();
    private readonly List<(Renderer renderer, Mesh mesh, Material[] materials, Transform rootBone, Transform[] bones)> bindings = new();
    private StudyRig layout;
    private RuntimeAnimatorController controller;
    private double start;

    internal int Count => clip?.frames.Count ?? 0;
    internal string Error { get; private set; }
    internal bool Ended => clip == null || Error != null || !clock || !root || !animator;

    internal AnimationStudyCapture(Transform root, Animator animator)
    {
        if (!root || !animator || !animator.transform.IsChildOf(root) ||
            !Application.IsPlaying(root.gameObject) || !Application.IsPlaying(animator.gameObject) ||
            !root.gameObject.scene.isLoaded || !animator.gameObject.activeInHierarchy)
            throw new InvalidOperationException("请选择运行场景中的活动根节点及其自身或子节点上的动画器。");

        this.root = root;
        this.animator = animator;
        var host = new GameObject("动画研究采样时钟") { hideFlags = HideFlags.HideAndDontSave };
        clock = host.AddComponent<AnimationStudyFrameClock>();
        clock.Sample += Capture;
    }

    // 同帧先检查外观布局，再读取姿势。即使动画器停用，物理及附属骨骼仍可更新。
    private void Capture()
    {
        if (Ended) return;
        try
        {
            if (!animator.transform.IsChildOf(root))
                throw new InvalidOperationException("目标动画器已移出录制层级。");
            double now = Time.unscaledTimeAsDouble;
            if (Count == 0) start = now;
            var asset = animator.isActiveAndEnabled && animator.isInitialized ? animator.runtimeAnimatorController : null;
            int layerCount = asset ? animator.layerCount : 0;
            animator.GetComponentsInChildren(true, renderers);
            renderers.RemoveAll(r => !(r is SkinnedMeshRenderer) && !(r is MeshRenderer));
            // 没有网格时，以整棵模型树显示骨架参考线。常规角色只在换绑时收集节点。
            if (renderers.Count == 0)
            {
                animator.GetComponentsInChildren(true, nodes);
                for (var node = animator.transform; node != root; node = node.parent)
                    nodes.Insert(0, node.parent);
            }
            if (controller != asset || !MatchesLayout(layerCount)) Rebuild(asset, layerCount);

            var frame = clip.BeginFrame(now - start, Time.frameCount, clip.rigs.Count - 1);
            var pose = clip.PoseBuffer(nodes.Count);
            root.GetPositionAndRotation(out pose[0].position, out pose[0].rotation);
            pose[0].scale = root.lossyScale;
            for (int i = 1; i < nodes.Count; i++)
            {
                nodes[i].GetLocalPositionAndRotation(out pose[i].position, out pose[i].rotation);
                pose[i].scale = nodes[i].localScale;
            }
            int shape = 0;
            for (int i = 0; i < renderers.Count; i++)
            {
                var renderer = renderers[i];
                frame.visible[i] = renderer.enabled && !renderer.forceRenderingOff && renderer.gameObject.activeInHierarchy;
                if (renderer is SkinnedMeshRenderer skin)
                    for (int j = 0; j < layout.renderers[i].shapeCount; j++)
                        frame.shapes[shape++] = skin.GetBlendShapeWeight(j);
            }
            for (int i = 0; i < layerCount; i++) frame.layers[i] = ReadLayer(i);
            clip.Append(frame);
        }
        catch (Exception error)
        {
            // 当前帧尚未加入录像，窗口仍可保存此前所有完整帧。
            Error = error.Message;
            clock.Sample -= Capture;
        }
    }

    private bool MatchesLayout(int layerCount)
    {
        if (layout == null || nodes.Count != layout.nodes.Length || layerCount != layout.layers.Length ||
            renderers.Count != bindings.Count) return false;
        for (int i = 1; i < nodes.Count; i++)
        {
            if (!nodes[i] || nodes[i].parent != nodes[layout.parents[i]]) return false;
            if (renderers.Count == 0 && (!indices.TryGetValue(nodes[i], out int index) || index != i)) return false;
        }
        for (int i = 0; i < renderers.Count; i++)
        {
            var cached = bindings[i];
            var renderer = renderers[i];
            if (renderer != cached.renderer || MeshOf(renderer) != cached.mesh) return false;
            materials.Clear();
            renderer.GetSharedMaterials(materials);
            if (materials.Count != cached.materials.Length) return false;
            for (int j = 0; j < materials.Count; j++)
                if (materials[j] != cached.materials[j]) return false;
            if (!(renderer is SkinnedMeshRenderer skin)) continue;
            // 代理骨骼可能只替换蒙皮引用，节点层级保持不变。
            if (skin.rootBone != cached.rootBone ||
                (cached.mesh ? cached.mesh.blendShapeCount : 0) != layout.renderers[i].shapeCount) return false;
            var bones = skin.bones;
            if (bones.Length != cached.bones.Length) return false;
            for (int j = 0; j < bones.Length; j++)
                if (!ReferenceEquals(bones[j], cached.bones[j])) return false;
        }
        return true;
    }

    // 重绑时才解析子资源和父子索引。录像只保留编号，场景引用随下一次重绑释放。
    private void Rebuild(RuntimeAnimatorController asset, int layerCount)
    {
        controller = asset;
        indices.Clear();
        bindings.Clear();
        if (renderers.Count == 0)
        {
            for (int i = 0; i < nodes.Count; i++) indices.Add(nodes[i], i);
        }
        else
        {
            nodes.Clear();
            Node(animator.transform);
        }
        layout = new StudyRig { renderers = new StudyRenderer[renderers.Count], layers = new string[layerCount] };
        for (int i = 0; i < layerCount; i++) layout.layers[i] = animator.GetLayerName(i);
        for (int i = 0; i < renderers.Count; i++)
        {
            var renderer = renderers[i];
            var skin = renderer as SkinnedMeshRenderer;
            var mesh = MeshOf(renderer);
            // 逐帧比较场上实际绑定，只在写入录像资源编号时还原镜头材质副本。
            var shared = renderer.sharedMaterials;
            var rootBone = skin ? skin.rootBone : null;
            var bones = skin ? skin.bones : Array.Empty<Transform>();
            bindings.Add((renderer, mesh, shared, rootBone, bones));
            layout.renderers[i] = new StudyRenderer
            {
                node = Node(renderer.transform), skinned = skin != null,
                rootBone = Node(rootBone), bones = Array.ConvertAll(bones, Node),
                shapeCount = skin && mesh ? mesh.blendShapeCount : 0,
                mesh = Asset(mesh), materials = Array.ConvertAll(shared, m => Asset(CharacterCameraFade.OriginalMaterial(m)))
            };
        }
        layout.nodes = new string[nodes.Count];
        layout.parents = new int[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
        {
            layout.nodes[i] = nodes[i].name;
            layout.parents[i] = i == 0 ? -1 : indices[nodes[i].parent];
        }
        clip.AddRig(layout);
    }

    // 从渲染器和其实际引用的骨骼向上补全父链，不采集无关的碰撞体、约束目标等节点。
    private int Node(Transform node)
    {
        if (!node) return -1;
        if (indices.TryGetValue(node, out int i)) return i;
        if (node != root && Node(node.parent) < 0) return -1;
        indices.Add(node, nodes.Count);
        nodes.Add(node);
        return nodes.Count - 1;
    }

    private static Mesh MeshOf(Renderer renderer) => renderer is SkinnedMeshRenderer skin
        ? skin.sharedMesh : renderer.TryGetComponent<MeshFilter>(out var filter) ? filter.sharedMesh : null;

    private static StudyAsset Asset(Object value) =>
        value && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value, out string guid, out long id)
            ? new StudyAsset { guid = guid, id = id } : default;

    private StudyLayer ReadLayer(int index)
    {
        var state = animator.GetCurrentAnimatorStateInfo(index);
        var layer = new StudyLayer
        {
            current = state.fullPathHash, phase = state.normalizedTime,
            weight = animator.GetLayerWeight(index), transition = animator.IsInTransition(index)
        };
        current.Clear();
        next.Clear();
        animator.GetCurrentAnimatorClipInfo(index, current);
        if (layer.transition)
        {
            var destination = animator.GetNextAnimatorStateInfo(index);
            layer.next = destination.fullPathHash;
            layer.nextPhase = destination.normalizedTime;
            layer.progress = animator.GetAnimatorTransitionInfo(index).normalizedTime;
            animator.GetNextAnimatorClipInfo(index, next);
        }
        layer.clips = current.Count + next.Count == 0 ? Array.Empty<StudyMotion>() :
            new StudyMotion[current.Count + next.Count];
        for (int i = 0; i < current.Count; i++) layer.clips[i] = Motion(current[i], false);
        for (int i = 0; i < next.Count; i++) layer.clips[current.Count + i] = Motion(next[i], true);
        return layer;
    }

    private StudyMotion Motion(AnimatorClipInfo info, bool destination)
    {
        var source = info.clip;
        string name = "";
        if (source && !names.TryGetValue(source, out name))
        {
            // 不同资源可以同名。分配录像内可辨识的显示名，不保存控制器或资源实例 ID。
            string title = source.name;
            name = string.IsNullOrEmpty(title) ? "未命名片段" : title;
            for (int i = 2; !labels.Add(name); i++) name = $"{title} ({i})";
            names.Add(source, name);
        }
        return new StudyMotion { name = name, weight = info.weight, next = destination };
    }

    internal AnimationStudyClip Finish()
    {
        if (Count == 0) return null;
        var result = clip;
        clip = null;
        return result;
    }

    public void Dispose()
    {
        clip?.Dispose();
        clip = null;
        if (!clock) return;
        clock.Sample -= Capture;
        Object.DestroyImmediate(clock.gameObject);
    }
}
