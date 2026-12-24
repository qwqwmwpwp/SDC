using Cinemachine;
using UnityEngine;

// 只在第三人称跟随完成碰撞求解后构图，开镜不会改变下一帧的避障基准。
[DisallowMultipleComponent]
[RequireComponent(typeof(CinemachineVirtualCamera))]
public sealed class ShoulderCameraPlacement : CinemachineExtension
{
    [SerializeField, Min(0f)] private float aimDistance = 1.7f;
    [SerializeField, Range(1f, 179f)] private float aimFov = 50f;
    private float freeDistance;
    private float blend;

    // 先给横向扫掠提供本帧需要的机距，再用同一进度在实际可用空间内构图。
    internal float Prepare(float distance, float aimWeight)
    {
        freeDistance = distance;
        blend = Mathf.SmoothStep(0f, 1f, aimWeight);
        return DistanceWithin(distance);
    }

    // 空间比瞄准距离还窄时，仅改变视野。
    private float DistanceWithin(float available) => Mathf.Lerp(available, Mathf.Min(available, aimDistance), blend);

    // 沿原观察轴使用当前实际空间。近墙时即使已无推进距离，视野仍能连续变化。
    protected override void PostPipelineStageCallback(CinemachineVirtualCameraBase vcam,
        CinemachineCore.Stage stage, ref CameraState state, float deltaTime)
    {
        if (stage != CinemachineCore.Stage.Body || !vcam.Follow || freeDistance <= 0f) return;
        Vector3 pivot = vcam.Follow.position;
        Vector3 forward = state.RawOrientation * Vector3.forward;
        float available = Mathf.Clamp(Vector3.Dot(pivot - state.RawPosition, forward), 0f, freeDistance);
        state.RawPosition = pivot - forward * DistanceWithin(available);
        state.Lens.FieldOfView = Mathf.Lerp(state.Lens.FieldOfView, aimFov, blend);
    }
}
