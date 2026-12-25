using System;
using RPG4.Backpack.Items;
using RPG4.Combat;
using RPG4.LoadoutTemplate;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// 每次选枪持有一个纯展示副本。原枪、草稿和悬停候选共用机位，绝不操作角色身上的武器。
internal sealed class GunsmithStage : IDisposable
{
    private const int PreviewLayer = 30; // 与角色展示台共用模型层，两座展示台不在同一取景范围。
    private readonly RawImage target;
    private readonly GameObject stage;
    private readonly Transform pivot;
    private readonly Camera camera;
    private readonly WeaponView weapon;
    private readonly ItemAssemblyModelView assembly;
    private readonly UniversalRenderPipeline.SingleCameraRequest request = new();
    private readonly Vector3 frame;
    private RuntimeItem shown;
    private int structureRevision;
    private float yaw, pitch, zoom = 1f;
    private bool dirty;

    internal GunsmithStage(RawImage target, RoleLoadoutController role, ItemDisplayData entry)
    {
        this.target = target;
        var source = CharacterEquipment.ResolveGrips(role, entry);
        if (!source || !source.AimAxis || !source.ShotView)
            throw new InvalidOperationException("该武器缺少手持外观、瞄准轴或武器视图。");

        stage = new GameObject("改枪展示台");
        try
        {
            if (stage.scene != target.gameObject.scene)
                SceneManager.MoveGameObjectToScene(stage, target.gameObject.scene);
            stage.transform.position = Vector3.down * 64f;
            pivot = Child("观察中心");
            var model = Object.Instantiate(source, pivot, false);
            weapon = model.ShotView;
            assembly = weapon.GetComponent<ItemAssemblyModelView>();
            if (!assembly) throw new InvalidOperationException("武器预览缺少装配挂点。");

            model.transform.localPosition = Vector3.zero;
            model.transform.rotation = Quaternion.LookRotation(Vector3.left) *
                Quaternion.Inverse(model.AimAxis.rotation) * model.transform.rotation;
            foreach (var node in model.GetComponentsInChildren<Transform>(true))
                node.gameObject.layer = PreviewLayer;
            foreach (var effect in model.GetComponentsInChildren<ParticleSystem>(true))
                effect.gameObject.SetActive(false);

            // 在绑定装配树前按裸枪确定边界，避免试装、卸件或对比时枪身左右跳动。
            var bounds = BodyBounds(model);
            float length = bounds.size.x;
            model.transform.position += pivot.position - bounds.center;
            // 沿前方多留枪口空间，上下预留镜座、瞄具和弹匣。
            model.transform.localPosition += new Vector3(.08f, -.025f, 0f) * length;
            frame = bounds.extents + new Vector3(.08f, .11f, 0f) * length;
            camera = Child("改枪相机").gameObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.nearClipPlane = .01f;
            camera.farClipPlane = 5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.useOcclusionCulling = false;
            camera.cullingMask = 1 << PreviewLayer;
            // 低画质关闭 URP 附加光，主光仍须能独立照亮主体。
            var key = Child("主光").gameObject.AddComponent<Light>();
            key.type = LightType.Directional;
            key.transform.rotation = Quaternion.LookRotation(new Vector3(.35f, -.65f, 1f));
            key.cullingMask = camera.cullingMask;
            key.color = new Color(1f, .96f, .91f);
            key.intensity = 2.2f;
            var rim = Child("轮廓光").gameObject.AddComponent<Light>();
            rim.type = LightType.Point;
            rim.transform.localPosition = new Vector3(.2f, .55f, .35f);
            rim.cullingMask = camera.cullingMask;
            rim.color = new Color(.61f, .82f, 1f);
            rim.range = 2.2f;
            rim.intensity = 1.45f;
            Show(entry.RuntimeItem);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private Transform Child(string name)
    {
        var node = new GameObject(name);
        node.transform.SetParent(stage.transform, false);
        return node.transform;
    }

    private static Bounds BodyBounds(WeaponGrips model)
    {
        Bounds bounds = default;
        bool found = false;
        foreach (var renderer in model.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled || !(renderer is MeshRenderer || renderer is SkinnedMeshRenderer)) continue;
            if (found) bounds.Encapsulate(renderer.bounds);
            else bounds = renderer.bounds;
            found = true;
        }
        if (!found || bounds.size.x < .001f) throw new InvalidOperationException("武器预览没有可用的枪身网格。");
        return bounds;
    }

    internal void Show(RuntimeItem root)
    {
        if (root?.WeaponState == null) throw new ArgumentException("预览需要完整的枪械根物品。", nameof(root));
        if (ReferenceEquals(root, shown) && structureRevision == root.StructureRevision) return;
        // 让新生成的子视图完成生命周期注册，即使本帧内又被另一个候选替换，也能正常解绑。
        stage.SetActive(true);
        try { weapon.ApplyItemState(root); }
        finally { stage.SetActive(false); }
        shown = root;
        structureRevision = root.StructureRevision;
        dirty = true;
    }

    internal void Rotate(Vector2 delta)
    {
        var rect = target.rectTransform.rect;
        if (rect.width <= 0 || rect.height <= 0) return;
        yaw = (yaw - 280f * delta.x / rect.width) % 360f;
        pitch = Mathf.Clamp(pitch + 130f * delta.y / rect.height, -80f, 80f);
        // 先绕枪身长轴翻看上下，再绕展示台转向。正对枪口时也不会将整条长轴翻到竖直方向。
        pivot.localRotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(pitch, 0f, 0f);
        dirty = true;
    }

    internal void Zoom(float delta)
    {
        zoom = Mathf.Clamp(zoom * Mathf.Pow(1.14f, delta), .65f, 2.6f);
        dirty = true;
    }

    // UI 在投影卡片前调用，合并同帧的试装、鼠标操作和窗口缩放。静止时不提交相机。
    internal bool Refresh()
    {
        if (!target || !target.isActiveAndEnabled || !target.canvas) return false;
        var size = target.rectTransform.rect.size;
        if (size.x <= 0 || size.y <= 0) return false;
        float scale = Mathf.Min(target.canvas.scaleFactor, 2560f / Mathf.Max(size.x, size.y));
        int width = Mathf.Max(1, Mathf.RoundToInt(size.x * scale));
        int height = Mathf.Max(1, Mathf.RoundToInt(size.y * scale));
        var texture = request.destination;
        if (!texture || texture.width != width || texture.height != height)
        {
            ReleaseTexture();
            texture = request.destination = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                { name = "武器构建", wrapMode = TextureWrapMode.Clamp };
            target.texture = texture;
            dirty = true;
        }
        if (!texture.IsCreated())
        {
            if (!texture.Create()) throw new InvalidOperationException("无法创建武器预览纹理。");
            dirty = true;
        }
        if (!dirty) return false;

        camera.aspect = (float)width / height;
        camera.orthographicSize = Mathf.Max(frame.x / (.91f * camera.aspect), frame.y / .67f) / zoom;
        camera.transform.localPosition = new Vector3(0, .14f * camera.orthographicSize, -2f);
        // 独立请求只渲染这一台相机。主场景开始渲染前同时撤下模型和灯，避免泄露灯光或阴影。
        stage.SetActive(true);
        try { RenderPipeline.SubmitRenderRequest(camera, request); }
        finally { stage.SetActive(false); }
        dirty = false;
        return true;
    }

    internal bool TryProject(ItemId parent, string slot, out Vector2 normalized)
    {
        normalized = default;
        var mount = assembly.GetSlotMount(parent, slot, out var installed);
        if (!mount) return false;
        // 空槽标在插口，已装件标在自身主体中央，避免弹匣标到机匣或瞄具标到下方镜座。
        var body = installed ? installed.GetComponentInChildren<MeshRenderer>(true) : null;
        var position = body ? body.transform.TransformPoint(body.localBounds.center) : mount.position;
        Vector3 point = camera.WorldToViewportPoint(position);
        normalized = point;
        return point.z > 0;
    }

    private void ReleaseTexture()
    {
        var texture = request.destination;
        if (!texture) return;
        if (target && target.texture == texture) target.texture = null;
        request.destination = null;
        texture.Release();
        Object.Destroy(texture);
    }

    public void Dispose()
    {
        shown = null;
        if (weapon) weapon.Unbind();
        if (stage)
        {
            stage.SetActive(false);
            Object.Destroy(stage);
        }
        ReleaseTexture();
    }
}
