using Cinemachine;
using UnityEngine;

// 维护独立于角色转身的观察目标，并按已生效的瞄准行为调整镜头构图。
[DefaultExecutionOrder(-10)]
public sealed class ShoulderCameraRig : MonoBehaviour
{
    [SerializeField] private Player player;
    [SerializeField] private CinemachineVirtualCamera virtualCamera;
    [SerializeField] private Canvas aimReticle;
    [SerializeField, Min(0f)] private float followHeight = 1.45f;
    [SerializeField, Min(0f)] private float lookSensitivity = 0.12f; // 每像素旋转角度。
    [SerializeField, Range(0f, 89f)] private float lookUpLimit = 65f;
    [SerializeField, Range(0f, 89f)] private float lookDownLimit = 50f;
    [SerializeField, Min(0f)] private float freeDistance = 3f;
    [SerializeField, Min(0f)] private float aimDistance = 1.7f;
    [SerializeField] private float freeSideOffset = 0.3f;
    [SerializeField] private float aimSideOffset = 0.5f;
    [SerializeField, Min(0.01f)] private float aimInTime = 0.16f;
    [SerializeField, Min(0.01f)] private float aimOutTime = 0.2f;

    private Cinemachine3rdPersonFollow follow;
    private float yaw;
    private float pitch;
    private float aimWeight;
    private CursorLockMode previousLock;
    private bool previousVisibility;
    private bool ownsCursor;

    // 首次从角色朝向建立观察坐标，随后只接受玩家的观察输入。
    private void Awake()
    {
        follow = virtualCamera ? virtualCamera.GetCinemachineComponent<Cinemachine3rdPersonFollow>() : null;
        if (!player || !follow || virtualCamera.Follow != transform)
        {
            Debug.LogError("肩视角需要玩家和使用本观察目标的第三人称跟随虚拟相机。", this);
            enabled = false;
            return;
        }

        yaw = player.transform.eulerAngles.y;
        ApplyPose();
    }

    // 接管鼠标以允许连续环视，并保存原有光标状态。
    private void OnEnable()
    {
        previousLock = Cursor.lockState;
        previousVisibility = Cursor.visible;
        ownsCursor = true;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    // 累加本帧鼠标像素位移，并将同一水平前向交给角色输入管线。
    public Vector3 ApplyLook(Vector2 mouseDelta)
    {
        yaw = Mathf.Repeat(yaw + mouseDelta.x * lookSensitivity, 360f);
        pitch = Mathf.Clamp(pitch - mouseDelta.y * lookSensitivity, -lookUpLimit, lookDownLimit);
        return Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
    }

    // 在镜头调度器运行前，从渲染位置和当前上半身行为更新观察目标及构图。
    private void LateUpdate()
    {
        if (!player)
        {
            enabled = false;
            return;
        }

        bool aiming = player.CurrentBehaviors.Upper is AimBehavior;
        aimWeight = Mathf.MoveTowards(aimWeight, aiming ? 1f : 0f,
            Time.deltaTime / (aiming ? aimInTime : aimOutTime));
        if (aimReticle)
            aimReticle.enabled = aiming;
        ApplyPose();
    }

    // 以同一过渡权重更新距离和肩偏移，观察方向始终采用玩家的世界角度。
    private void ApplyPose()
    {
        transform.SetPositionAndRotation(player.transform.position + Vector3.up * followHeight,
            Quaternion.Euler(pitch, yaw, 0f));
        float blend = Mathf.SmoothStep(0f, 1f, aimWeight);
        follow.CameraDistance = Mathf.Lerp(freeDistance, aimDistance, blend);
        follow.ShoulderOffset.x = Mathf.Lerp(freeSideOffset, aimSideOffset, blend);
    }

    // 停用时隐藏准星并归还进入肩视角前的光标状态。
    private void OnDisable()
    {
        if (aimReticle)
            aimReticle.enabled = false;
        if (ownsCursor)
        {
            Cursor.lockState = previousLock;
            Cursor.visible = previousVisibility;
            ownsCursor = false;
        }
    }
}
