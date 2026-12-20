using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// 只在隔离场景还原录到的几何体和最终姿势，不加载角色实例或重新求值动画。
internal sealed class AnimationStudyPreview : IDisposable
{
    private readonly AnimationStudyClip clip;
    private readonly Dictionary<string, Dictionary<long, Object>> assets = new Dictionary<string, Dictionary<long, Object>>();
    private readonly Vector3 origin;
    private readonly Quaternion axes;
    private PreviewRenderUtility scene;
    private Transform stage;
    private Transform[] nodes;
    private Renderer[] renderers;
    private Material fallback;
    private int index = -1, rigIndex = -1;
    private bool[] skeleton;
    internal string Warning { get; private set; } = "";

    internal AnimationStudyPreview(AnimationStudyClip clip)
    {
        if (clip == null || clip.frames.Count == 0) throw new ArgumentException("录像中没有可显示的帧。");
        this.clip = clip;
        var root = clip.frames[0].pose[0];
        origin = root.position;
        axes = clip.InverseHeading;
        scene = new PreviewRenderUtility();
        try
        {
            stage = CreateNode("录像预览", null);
            scene.AddSingleGO(stage.gameObject);
            var camera = scene.camera;
            camera.fieldOfView = 31f;
            camera.nearClipPlane = 0.02f;
            camera.farClipPlane = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.12f, 0.14f, 0.17f);
            scene.lights[0].intensity = 1.25f;
            scene.lights[0].transform.rotation = Quaternion.Euler(35f, -35f, 0f);
            scene.lights[1].intensity = 0.8f;
            scene.lights[1].transform.rotation = Quaternion.Euler(30f, 145f, 0f);
            Seek(0);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static Transform CreateNode(string name, Transform parent)
    {
        var node = EditorUtility.CreateGameObjectWithHideFlags(name, HideFlags.HideAndDontSave, Type.EmptyTypes).transform;
        if (parent) node.SetParent(parent, false);
        return node;
    }

    // 同一 FBX 或材质库只查一次，子资源严格按本地编号匹配，避免同名网格串用。
    private T Resolve<T>(StudyAsset key) where T : Object
    {
        if (string.IsNullOrEmpty(key.guid)) return null;
        if (!assets.TryGetValue(key.guid, out var entries))
        {
            entries = new Dictionary<long, Object>();
            assets.Add(key.guid, entries);
            string path = AssetDatabase.GUIDToAssetPath(key.guid);
            if (string.IsNullOrEmpty(path)) return null;
            var group = AssetDatabase.LoadAllAssetsAtPath(path);
            if (group == null) return null;
            foreach (var item in group)
            {
                if (!(item is Mesh || item is Material)) continue;
                if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(item, out string guid, out long id) && guid == key.guid)
                    entries[id] = item;
            }
        }
        return entries.TryGetValue(key.id, out var value) ? value as T : null;
    }

    private Material Placeholder()
    {
        if (!fallback)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            fallback = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, color = Color.gray };
        }
        return fallback;
    }

    // 只保留正在看的层级。更换装备等导致结构变化时重建，普通跳帧不重建。
    private void Build(StudyRig rig)
    {
        if (nodes != null && nodes[0]) Object.DestroyImmediate(nodes[0].gameObject);
        nodes = new Transform[rig.nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
            nodes[i] = CreateNode(rig.nodes[i], i == 0 ? stage : nodes[rig.parents[i]]);

        renderers = new Renderer[rig.renderers.Length];
        int missing = 0, substitutes = 0, changed = 0;
        skeleton = null;
        for (int i = 0; i < renderers.Length; i++)
        {
            var source = rig.renderers[i];
            var mesh = Resolve<Mesh>(source.mesh);
            if (!mesh || (source.skinned && mesh.bindposeCount != source.bones.Length))
            {
                missing++;
                // 只勾勒缺失的蒙皮及其父链，避免把 UI、碰撞体和约束目标画成骨骼。
                foreach (int bone in source.bones)
                {
                    skeleton ??= new bool[nodes.Length];
                    for (int j = bone; j > 0 && !skeleton[j]; j = rig.parents[j]) skeleton[j] = true;
                }
                continue;
            }
            var go = nodes[source.node].gameObject;
            Renderer renderer;
            if (source.skinned)
            {
                var skin = go.AddComponent<SkinnedMeshRenderer>();
                skin.sharedMesh = mesh;
                skin.rootBone = source.rootBone < 0 ? null : nodes[source.rootBone];
                skin.bones = Array.ConvertAll(source.bones, bone => bone < 0 ? null : nodes[bone]);
                skin.updateWhenOffscreen = true;
                skin.forceMatrixRecalculationPerRender = true;
                if (mesh.blendShapeCount != source.shapeCount) changed++;
                renderer = skin;
            }
            else
            {
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                renderer = go.AddComponent<MeshRenderer>();
            }
            var materials = new Material[source.materials.Length > 0 ? source.materials.Length : Mathf.Max(1, mesh.subMeshCount)];
            for (int j = 0; j < materials.Length; j++)
            {
                var material = j < source.materials.Length ? Resolve<Material>(source.materials[j]) : null;
                if (!material || !material.shader || !material.shader.isSupported)
                {
                    substitutes++;
                    material = Placeholder();
                }
                materials[j] = material;
            }
            renderer.sharedMaterials = materials;
            renderers[i] = renderer;
        }
        if (missing == renderers.Length && skeleton == null)
        {
            skeleton = new bool[nodes.Length];
            Array.Fill(skeleton, true);
        }
        var issues = new List<string>();
        if (missing > 0) issues.Add($"{missing} 个网格缺失或蒙皮不匹配");
        if (substitutes > 0) issues.Add($"{substitutes} 个材质槽使用灰色替代");
        if (changed > 0) issues.Add($"{changed} 个网格表情数量已变化");
        if (skeleton != null) issues.Add("显示骨架参考线");
        Warning = string.Join("，", issues);
    }

    // 帧数据是完整姿势。只对世界根消除首帧的位移和朝向，保留模型安装变换和所有局部缩放。
    internal void Seek(int index)
    {
        if (index == this.index) return;
        var frame = clip.frames[index];
        var rig = clip.rigs[frame.rig];
        if (frame.rig != rigIndex)
        {
            Build(rig);
            rigIndex = frame.rig;
        }
        for (int i = 0; i < nodes.Length; i++)
        {
            var pose = frame.pose[i];
            if (i == 0) nodes[i].SetLocalPositionAndRotation(axes * (pose.position - origin), axes * pose.rotation);
            else nodes[i].SetLocalPositionAndRotation(pose.position, pose.rotation);
            nodes[i].localScale = pose.scale;
        }
        int offset = 0;
        for (int i = 0; i < renderers.Length; i++)
        {
            var renderer = renderers[i];
            if (renderer) renderer.enabled = frame.visible[i];
            int count = rig.renderers[i].shapeCount;
            if (renderer is SkinnedMeshRenderer skin && count > 0 && skin.sharedMesh)
            {
                int available = Mathf.Min(count, skin.sharedMesh.blendShapeCount);
                for (int j = 0; j < available; j++)
                    skin.SetBlendShapeWeight(j, frame.shapes[offset + j]);
            }
            // 丢失网格也占据原表情数据区间。
            offset += count;
        }
        this.index = index;
    }

    internal void Draw(Rect rect, float yaw, float zoom)
    {
        if (Event.current.type != EventType.Repaint || rect.width < 2f || rect.height < 2f) return;
        var rotation = Quaternion.Euler(10f, yaw, 0f);
        var focus = nodes[0].position + Vector3.up * 0.95f;
        float distance = Mathf.Max(4.6f, 2.8f * rect.height / rect.width) / Mathf.Max(0.1f, zoom);
        var camera = scene.camera;
        camera.aspect = rect.width / rect.height;
        camera.transform.SetPositionAndRotation(focus - rotation * Vector3.forward * distance, rotation);
        scene.BeginPreview(rect, GUIStyle.none);
        try { scene.Render(true); }
        finally { GUI.DrawTexture(rect, scene.EndPreview(), ScaleMode.StretchToFill, false); }
        DrawGuides(rect, camera);
    }

    // 相机跟随根节点，屏幕上的短轨迹显示最近一秒的实际位移，拖动进度时按帧重新取样。
    private void DrawGuides(Rect rect, Camera camera)
    {
        Vector3 Project(Vector3 position)
        {
            var p = camera.WorldToViewportPoint(position);
            return new Vector3(p.x * rect.width, (1f - p.y) * rect.height, p.z);
        }
        void Line(Vector3 a, Vector3 b)
        {
            if (a.z <= camera.nearClipPlane || b.z <= camera.nearClipPlane) return;
            a.z = b.z = 0f;
            Handles.DrawLine(a, b, 1.5f);
        }
        GUI.BeginGroup(rect);
        try
        {
            using (new Handles.DrawingScope(new Color(0.25f, 0.88f, 0.95f), Matrix4x4.identity))
            {
                var root = Project(nodes[0].position);
                var last = root;
                double start = clip.frames[index].time - 1d;
                for (int i = index - 1; i >= 0 && clip.frames[i].time >= start; i--)
                {
                    var point = Project(axes * (clip.frames[i].pose[0].position - origin));
                    Line(last, point);
                    last = point;
                }
                if (root.z > camera.nearClipPlane)
                    EditorGUI.DrawRect(new Rect(root.x - 2f, root.y - 2f, 4f, 4f), Handles.color);
            }
            if (skeleton == null) return;
            using (new Handles.DrawingScope(new Color(1f, 0.77f, 0.4f), Matrix4x4.identity))
                for (int i = 1; i < nodes.Length; i++)
                    if (skeleton[i]) Line(Project(nodes[i].parent.position), Project(nodes[i].position));
        }
        finally { GUI.EndGroup(); }
    }

    public void Dispose()
    {
        if (stage) Object.DestroyImmediate(stage.gameObject);
        if (fallback) Object.DestroyImmediate(fallback);
        assets.Clear();
        scene?.Cleanup();
        scene = null;
    }
}
