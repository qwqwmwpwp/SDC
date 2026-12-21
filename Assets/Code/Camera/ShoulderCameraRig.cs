using Cinemachine;
using SDC.Presentation;
using UnityEngine;

// 维护独立于角色转身的观察目标、镜头构图和输出相机的射击偏角。
[DefaultExecutionOrder(-4)] // 在角色输入管线之后补刷未求值的镜头。
public sealed class ShoulderCameraRig : MonoBehaviour
{
    private Player player;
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
    [SerializeField, Min(0.01f)] private float recoilReturnTime = 0.07f; // 镜头后坐偏角衰减的时间常数（秒）。

    private Cinemachine3rdPersonFollow follow;
    private float yaw;
    private float pitch;
    private float aimWeight;
    private Vector2 recoil; // X 为抬升角度，Y 为向右偏移角度。
    private Camera recoilOutput;
    private Quaternion baseOutputRotation;
    private int lastRefreshFrame = -1;
    private bool ownsView;
    private bool followingPelvis;
    private Vector3 pelvisOffset;
    private CinemachineBrain.UpdateMethod previousUpdate;
    private CinemachineBrain.BrainUpdateMethod previousBlend;
    internal Camera OutputCamera => brain && brain.isActiveAndEnabled ? brain.OutputCamera : null;
    internal float SensitivityScale { get; set; } = 1f;

    // 场景相机先等待本机角色生成，远端角色不会接管观察目标。
    private void Awake()
    {
        follow = virtualCamera ? virtualCamera.GetCinemachineComponent<Cinemachine3rdPersonFollow>() : null;
        if (!brain && Camera.main)
            brain = Camera.main.GetComponent<CinemachineBrain>();
        enabled = false;
        if (!brain || !follow || virtualCamera.Follow != transform)
        {
            Debug.LogError("肩视角需要输出相机 Brain 和跟随本观察目标的虚拟相机。", this);
        }
    }

    // 重新入场时不继承上一角色的后坐、倒地跟随和镜头插值。
    internal void Bind(Player owner)
    {
        enabled = false;
        player = owner;
        if (!owner || !brain || !follow || virtualCamera.Follow != transform) return;
        pitch = aimWeight = 0f;
        lastRefreshFrame = -1;
        followingPelvis = false;
        yaw = owner.transform.eulerAngles.y;
        ApplyPose();
        virtualCamera.PreviousStateIsValid = false;
        enabled = true;
    }

    // 接管鼠标及镜头求值时机。
    private void OnEnable()
    {
        previousUpdate = brain.m_UpdateMethod;
        previousBlend = brain.m_BlendUpdateMethod;
        brain.m_UpdateMethod = CinemachineBrain.UpdateMethod.ManualUpdate;
        brain.m_BlendUpdateMethod = CinemachineBrain.BrainUpdateMethod.LateUpdate;
        ownsView = true;
        ObservationView.Register(this, () => OutputCamera);
        LocalCursor.SetViewActive(true);
    }

    // 采集阶段只预测角度和水平前向，不改变读者正在使用的镜头。
    internal Vector3 ReadLook(Vector2 mouseDelta, out Vector2 angles)
    {
        mouseDelta *= SensitivityScale;
        angles = new Vector2(Mathf.Repeat(yaw + mouseDelta.x * lookSensitivity, 360f),
            Mathf.Clamp(pitch - mouseDelta.y * lookSensitivity, -lookUpLimit, lookDownLimit));
        return Quaternion.Euler(0f, angles.x, 0f) * Vector3.forward;
    }

    // 本发已经结算后立即施加镜头后坐，下一帧在同一输出上继续恢复。
    internal void AddShotRecoil(float pitchDegrees, float yawDegrees)
    {
        if (!isActiveAndEnabled || !recoilOutput)
            return;

        recoil += new Vector2(pitchDegrees, yawDegrees);
        ApplyOutputRecoil();
    }

    // 角色没有调度此镜头时仍保持跟随，并在绑定的角色被销毁时退出。
    private void Update()
    {
        if (!player)
        {
            enabled = false;
            return;
        }

        RefreshView(player.UsesAimCamera);
    }

    // 更新镜头跟随和剩余后坐，供输入管线从本帧实际画面读取准星。
    internal void RefreshView(bool aiming, Vector2? angles = null)
    {
        if (lastRefreshFrame == Time.frameCount)
            return;
        lastRefreshFrame = Time.frameCount;
        if (angles.HasValue)
        {
            yaw = angles.Value.x;
            pitch = angles.Value.y;
        }
        aimWeight = Mathf.MoveTowards(aimWeight, aiming ? 1f : 0f,
            Time.deltaTime / (aiming ? aimInTime : aimOutTime));
        if (aimReticle)
            aimReticle.enabled = aiming;
        ApplyPose();
        if (brain.isActiveAndEnabled)
            brain.ManualUpdate();

        recoilOutput = OutputCamera;
        if (recoilOutput)
        {
            baseOutputRotation = recoilOutput.transform.rotation;
            recoil *= Mathf.Exp(-Time.deltaTime / recoilReturnTime);
            ApplyOutputRecoil();
        }
    }

    // 在已经求解避障和构图的输出相机上叠加偏角，保留原始观察角度和跟随位置。
    private void ApplyOutputRecoil()
    {
        recoilOutput.transform.rotation = baseOutputRotation * Quaternion.Euler(-recoil.x, recoil.y, 0f);
    }

    // 以同一过渡权重更新距离和肩偏移，观察方向始终采用玩家的世界角度。
    private void ApplyPose()
    {
        // 交接时保留上一帧镜头目标与骨盆的距离，尸体滚动、坠落时跟随位移而不跟随翻转。
        Vector3 position = player.BodyPosition + player.VisualOffset;
        if (player.RagdollActive && !followingPelvis)
            pelvisOffset = transform.position - position;
        followingPelvis = player.RagdollActive;
        transform.SetPositionAndRotation(position + (followingPelvis ? pelvisOffset : Vector3.up * followHeight),
            Quaternion.Euler(pitch, yaw, 0f));
        float blend = Mathf.SmoothStep(0f, 1f, aimWeight);
        follow.CameraDistance = Mathf.Lerp(freeDistance, aimDistance, blend);
        follow.ShoulderOffset.x = Mathf.Lerp(freeSideOffset, aimSideOffset, blend);
    }

    // 退出肩视角时恢复先前的镜头调度和光标状态。
    private void OnDisable()
    {
        ObservationView.Unregister(this);
        if (recoilOutput)
            recoilOutput.transform.rotation = baseOutputRotation;
        recoilOutput = null;
        recoil = Vector2.zero;
        if (aimReticle)
            aimReticle.enabled = false;
        if (ownsView)
        {
            if (brain)
            {
                brain.m_UpdateMethod = previousUpdate;
                brain.m_BlendUpdateMethod = previousBlend;
            }
            LocalCursor.SetViewActive(false);
            ownsView = false;
        }
    }
}
