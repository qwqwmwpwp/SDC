using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// 本机角色在绑定期间使用常驻材质副本。只有当前战斗相机绘制时才开启裁剪。
public sealed class CharacterCameraFade
{
    private static readonly int FadeEnabled = Shader.PropertyToID("_SDCCharacterCameraFade");
    private static CharacterCameraFade active;
    private readonly Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
    private readonly List<(SkinnedMeshRenderer skin, Material[] original)> bindings = new();
    private readonly Stack<float> cameraStates = new(2);
    private Camera output;

    internal CharacterCameraFade() { }

    // 只扫描场上外观实例。持枪挂点下的武器和枪焰不参与人体渐隐。
    internal void Bind(Player player, Camera camera, Shader shader)
    {
        Release();
        if (!player || !player.IsLocal || !camera) return;
        // 战场交接时先撤下旧角色的副本，防止同一相机开关同时影响两人。
        active?.Release();
        if (!shader || !shader.isSupported)
        {
            Debug.LogError("未配置可用的本机角色渐隐着色器。", camera);
            return;
        }

        var model = player.GetComponentInChildren<CharacterAppearance>(true);
        if (!model) return;
        foreach (var skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (player.WeaponMount && skin.transform.IsChildOf(player.WeaponMount.transform)) continue;
            var original = skin.sharedMaterials;
            var faded = (Material[])original.Clone();
            bool changed = false;
            for (int i = 0; i < original.Length; ++i)
            {
                var source = original[i];
                if (!source || source.shader.name != "Universal Render Pipeline/Lit") continue;
                if (!copies.TryGetValue(source, out var copy))
                    copies.Add(source, copy = CreateMaterial(source, shader));
                faded[i] = copy;
                changed = true;
            }
            if (!changed) continue;
            bindings.Add((skin, original));
            skin.sharedMaterials = faded;
        }
        if (bindings.Count == 0) return;
        active = this;
        output = camera;
        RenderPipelineManager.beginCameraRendering += BeginCamera;
        RenderPipelineManager.endCameraRendering += EndCamera;
    }

    // 相同原材质只创建一份副本，保留透明排序、裁剪、法线和原材质禁用的通道。
    private static Material CreateMaterial(Material source, Shader shader)
    {
        var copy = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        copy.CopyPropertiesFromMaterial(source);
        copy.shaderKeywords = source.shaderKeywords;
        copy.SetOverrideTag("RenderType", source.GetTag("RenderType", false));
        copy.SetShaderPassEnabled("ShadowCaster", source.GetShaderPassEnabled("ShadowCaster"));
        copy.SetShaderPassEnabled("DepthOnly", source.GetShaderPassEnabled("DepthOnly"));
        return copy;
    }

#if UNITY_EDITOR
    // 只在录像重建布局时查找原始资源，副本本身没有可供回放加载的 GUID。
    public static Material OriginalMaterial(Material material)
    {
        if (active != null && material)
            foreach (var pair in active.copies)
                if (pair.Value == material) return pair.Key;
        return material;
    }
#endif

    // URP 在剔除和深度预处理前调用。嵌套绘制的其他相机暂时关闭裁剪。
    private void BeginCamera(ScriptableRenderContext context, Camera camera)
    {
        if (camera != output && cameraStates.Count == 0) return;
        cameraStates.Push(Shader.GetGlobalFloat(FadeEnabled));
        Shader.SetGlobalFloat(FadeEnabled, camera == output ? 1f : 0f);
    }

    // 当前相机提交后恢复外层相机或绘制前的值。
    private void EndCamera(ScriptableRenderContext context, Camera camera)
    {
        if (cameraStates.Count > 0) Shader.SetGlobalFloat(FadeEnabled, cameraStates.Pop());
    }

    // 重绑、退场和镜头停用都释放本轮缓存，保留模型自身的材质资产。
    internal void Release()
    {
        RenderPipelineManager.beginCameraRendering -= BeginCamera;
        RenderPipelineManager.endCameraRendering -= EndCamera;
        while (cameraStates.Count > 0) Shader.SetGlobalFloat(FadeEnabled, cameraStates.Pop());
        if (active == this) active = null;
        output = null;
        foreach (var binding in bindings)
            if (binding.skin) binding.skin.sharedMaterials = binding.original;
        bindings.Clear();
        foreach (var copy in copies.Values) Object.Destroy(copy);
        copies.Clear();
    }
}
