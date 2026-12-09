using Cinemachine;
using UnityEngine;

// 维护独立于角色转身的观察目标，并按已生效的瞄准行为调整镜头构图。
[DefaultExecutionOrder(-4)] // 在角色输入管线之后补刷未求值的镜头。
public sealed class ShoulderCameraRig : MonoBehaviour
{
    [SerializeField] private Player player;
    [SerializeField] private CinemachineVirtualCamera virtualCamera;
    [SerializeField] private CinemachineBrain brain;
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
    private int lastRefreshFrame = -1;
    private CursorLockMode previousLock;
    private bool previousVisibility;
    private bool ownsView;
    private CinemachineBrain.UpdateMethod previousUpdate;
    private CinemachineBrain.BrainUpdateMethod previousBlend;
    internal Camera OutputCamera => brain && brain.isActiveAndEnabled ? brain.OutputCamera : null;

    // 首次从角色朝向建立观察坐标，随后只接受玩家的观察输入。
    private void Awake()
    {
        follow = virtualCamera ? virtualCamera.GetCinemachineComponent<Cinemachine3rdPersonFollow>() : null;
        if (!brain && Camera.main)
            brain = Camera.main.GetComponent<CinemachineBrain>();
        if (!player || !brain || !follow || virtualCamera.Follow != transform)
        {
            Debug.LogError("肩视角需要玩家、输出相机 Brain 和跟随本观察目标的虚拟相机。", this);
            enabled = false;
            return;
        }

        yaw = player.transform.eulerAngles.y;
        ApplyPose();
    }

    // 接管鼠标及镜头求值时机。
    private void OnEnable()
    {
        previousUpdate = brain.m_UpdateMethod;
        previousBlend = brain.m_BlendUpdateMethod;
        brain.m_UpdateMethod = CinemachineBrain.UpdateMethod.ManualUpdate;
        brain.m_BlendUpdateMethod = CinemachineBrain.BrainUpdateMethod.LateUpdate;
        previousLock = Cursor.lockState;
        previousVisibility = Cursor.visible;
        ownsView = true;
        SetInventoryCursor(player.InventoryOpen);
    }

    // 肩视角持有鼠标期间在镜头观察和背包指针之间切换。
    internal void SetInventoryCursor(bool open)
    {
        if (!ownsView) return;
        Cursor.lockState = open ? CursorLockMode.None : CursorLockMode.Locked;
        Cursor.visible = open;
    }

    // 累加本帧鼠标像素位移，并将同一水平前向交给角色输入管线。
    public Vector3 ApplyLook(Vector2 mouseDelta)
    {
        yaw = Mathf.Repeat(yaw + mouseDelta.x * lookSensitivity, 360f);
        pitch = Mathf.Clamp(pitch - mouseDelta.y * lookSensitivity, -lookUpLimit, lookDownLimit);
        return Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
    }

    // 角色没有调度此镜头时仍保持跟随，并在绑定的角色被销毁时退出。
    private void Update()
    {
        if (!player)
        {
            enabled = false;
            return;
        }

        RefreshView(player.IsAiming);
    }

    // 按本帧生效的行为更新构图与避障，供玩家输入管线读取同一帧画面。
    internal void RefreshView(bool aiming)
    {
        if (lastRefreshFrame == Time.frameCount)
            return;
        lastRefreshFrame = Time.frameCount;
        aimWeight = Mathf.MoveTowards(aimWeight, aiming ? 1f : 0f,
            Time.deltaTime / (aiming ? aimInTime : aimOutTime));
        if (aimReticle)
            aimReticle.enabled = aiming;
        ApplyPose();
        if (brain.isActiveAndEnabled)
            brain.ManualUpdate();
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

    // 退出肩视角时恢复先前的镜头调度和光标状态。
    private void OnDisable()
    {
        if (aimReticle)
            aimReticle.enabled = false;
        if (ownsView)
        {
            if (brain)
            {
                brain.m_UpdateMethod = previousUpdate;
                brain.m_BlendUpdateMethod = previousBlend;
            }
            Cursor.lockState = previousLock;
            Cursor.visible = previousVisibility;
            ownsView = false;
        }
    }
}
