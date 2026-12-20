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
    private readonly AnimationStudyClip clip = new AnimationStudyClip();
    private readonly List<Transform> nodes = new List<Transform>(512);
    private readonly List<Renderer> renderers = new List<Renderer>();
    private readonly List<Material> materials = new List<Material>();
    private readonly List<AnimatorClipInfo> current = new List<AnimatorClipInfo>(16);
    private readonly List<AnimatorClipInfo> next = new List<AnimatorClipInfo>(16);
    private readonly Dictionary<AnimationClip, string> names = new Dictionary<AnimationClip, string>();
    private readonly HashSet<string> labels = new HashSet<string>();
    private readonly Dictionary<Transform, int> indices = new Dictionary<Transform, int>();
    private StudyRig layout;
    private RuntimeAnimatorController controller;
    private Surface[] surfaces;
    private int shapeCount;
    private double start;
    private bool disposed;

    internal int Count => clip.frames.Count;
    internal string Error { get; private set; }
    internal bool Ended => disposed || Error != null || !clock || !root || !animator;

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
            // 只保留模型子树和根节点到模型的安装链，不把旁边的相机、界面等录入。
            animator.GetComponentsInChildren(true, nodes);
            for (var node = animator.transform; node != root; node = node.parent)
                nodes.Insert(0, node.parent);
            animator.GetComponentsInChildren(true, renderers);
            renderers.RemoveAll(r => !(r is SkinnedMeshRenderer) && !(r is MeshRenderer));
            bool changed = controller != asset || !MatchesLayout(layerCount);
            if (changed) Rebuild(asset, layerCount);

            var frame = new StudyFrame
            {
                sourceFrame = Time.frameCount, time = now - start,
                pose = new StudyPose[nodes.Count], visible = new bool[surfaces.Length],
                shapes = new float[shapeCount], layers = new StudyLayer[layerCount]
            };
            root.GetPositionAndRotation(out frame.pose[0].position, out frame.pose[0].rotation);
            frame.pose[0].scale = root.lossyScale;
            for (int i = 1; i < nodes.Count; i++)
            {
                nodes[i].GetLocalPositionAndRotation(out frame.pose[i].position, out frame.pose[i].rotation);
                frame.pose[i].scale = nodes[i].localScale;
            }
            int shape = 0;
            for (int i = 0; i < surfaces.Length; i++)
            {
                var renderer = renderers[i];
                frame.visible[i] = renderer.enabled && !renderer.forceRenderingOff && renderer.gameObject.activeInHierarchy;
                if (renderer is SkinnedMeshRenderer skin)
                    for (int j = 0; j < layout.renderers[i].shapeCount; j++)
                        frame.shapes[shape++] = skin.GetBlendShapeWeight(j);
            }
            for (int i = 0; i < layerCount; i++) frame.layers[i] = ReadLayer(i);
            clip.Append(layout, frame);
        }
        catch (Exception error)
        {
            // 当前帧尚未加入录像，窗口仍可保存此前所有完整帧。
            Error = error.Message;
            clock.Sample -= Capture;
        }
    }

    // 仅在布局变化时查询子资源标识。保留真实引用以识别运行中换装、换材质与重绑骨骼。
    private struct Surface
    {
        public Renderer renderer;
        public Mesh mesh;
        public Material[] materials;
    }

    private bool MatchesLayout(int layerCount)
    {
        if (layout == null || nodes.Count != layout.nodes.Length || layerCount != layout.layers.Length ||
            renderers.Count != surfaces.Length) return false;
        for (int i = 1; i < nodes.Count; i++)
            if (nodes[i].parent != nodes[layout.parents[i]] || !indices.TryGetValue(nodes[i], out int index) ||
                index != i) return false;

        for (int i = 0; i < surfaces.Length; i++)
        {
            var cached = surfaces[i];
            var renderer = renderers[i];
            if (renderer != cached.renderer || MeshOf(renderer) != cached.mesh) return false;
            materials.Clear();
            renderer.GetSharedMaterials(materials);
            if (materials.Count != cached.materials.Length) return false;
            for (int j = 0; j < materials.Count; j++)
                if (materials[j] != cached.materials[j]) return false;
            if (!(renderer is SkinnedMeshRenderer skin)) continue;
            var record = layout.renderers[i];
            if (Node(skin.rootBone) != record.rootBone ||
                (cached.mesh ? cached.mesh.blendShapeCount : 0) != record.shapeCount) return false;
            // 代理骨骼可能只替换蒙皮引用而不改层级，录制期间每帧核对实际绑定。
            var bones = skin.bones;
            if (bones.Length != record.bones.Length) return false;
            for (int j = 0; j < bones.Length; j++)
                if (Node(bones[j]) != record.bones[j]) return false;
        }
        return true;
    }

    // 按当前实例而非名称建立索引。动态挂件、代理骨骼和同名节点均保留实际父子关系。
    private void Rebuild(RuntimeAnimatorController asset, int layerCount)
    {
        controller = asset;
        layout = new StudyRig
        {
            nodes = new string[nodes.Count], parents = new int[nodes.Count],
            renderers = new StudyRenderer[renderers.Count], layers = new string[layerCount]
        };
        indices.Clear();
        for (int i = 0; i < nodes.Count; i++)
        {
            indices.Add(nodes[i], i);
            layout.nodes[i] = nodes[i].name;
            layout.parents[i] = i == 0 ? -1 : indices[nodes[i].parent];
        }
        for (int i = 0; i < layerCount; i++) layout.layers[i] = animator.GetLayerName(i);
        shapeCount = 0;
        surfaces = new Surface[renderers.Count];
        for (int i = 0; i < renderers.Count; i++)
        {
            var renderer = renderers[i];
            var skin = renderer as SkinnedMeshRenderer;
            var mesh = MeshOf(renderer);
            var shared = renderer.sharedMaterials;
            surfaces[i] = new Surface { renderer = renderer, mesh = mesh, materials = shared };
            var record = new StudyRenderer
            {
                node = Node(renderer.transform), skinned = skin != null,
                rootBone = skin ? Node(skin.rootBone) : -1,
                bones = skin ? Array.ConvertAll(skin.bones, Node) : Array.Empty<int>(),
                shapeCount = skin && mesh ? mesh.blendShapeCount : 0,
                mesh = Asset(mesh), materials = Array.ConvertAll(shared, Asset)
            };
            shapeCount += record.shapeCount;
            layout.renderers[i] = record;
        }
    }

    private int Node(Transform node) => node && indices.TryGetValue(node, out int i) ? i : -1;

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
        Dispose();
        return Count > 0 ? clip : null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (!clock) return;
        clock.Sample -= Capture;
        Object.DestroyImmediate(clock.gameObject);
    }
}
