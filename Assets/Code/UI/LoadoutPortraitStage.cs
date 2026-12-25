using UnityEngine;

// 展示台只保存机位、灯光和握点布局，角色、武器和渲染纹理由当前预览持有。
[DisallowMultipleComponent]
internal sealed class LoadoutPortraitStage : MonoBehaviour
{
    [SerializeField] internal Transform orbit;
    [SerializeField] internal Camera portraitCamera;
    [SerializeField] internal Transform modelAnchor;
    [Tooltip("初始位置为相对胸肩中心的右腕偏移，初始旋转为持枪朝向。")]
    [SerializeField] internal Transform mount;
    [SerializeField] internal Transform left, right;

    internal bool IsValid => orbit && portraitCamera && modelAnchor && mount && left && right;
}
