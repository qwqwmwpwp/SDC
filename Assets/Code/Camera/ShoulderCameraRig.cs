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
    [SerializeField] private GameObject aimDot;
    [SerializeField] private GameObject blockedMark;
    [SerializeField] private Shader characterFadeShader;
    [SerializeField, Min(0f)] private float followHeight = 1.45f;
    [SerializeField, Min(0f)] private float shoulderWidth = 0.45f;
    [SerializeField, Min(0.01f)] private float swapTime = 0.22f;
    [SerializeField, Min(0.001f)] private float heightSmoothing = 0.065f;
    [SerializeField, Min(0f)] private float maxHeightLag = 0.12f;
    [SerializeField, Min(0f)] private float maxTravelLag = 0.12f;
    [SerializeField, Min(0f)] private float lookSensitivity = 0.12f; // 每像素旋转角度。
    [SerializeField, Range(0f, 89f)] private float lookUpLimit = 65f;
    [SerializeField, Range(0f, 89f)] private float lookDownLimit = 50f;
    [SerializeField, Min(0.01f)] private float aimInTime = 0.16f;
    [SerializeField, Min(0.01f)] private float aimOutTime = 0.2f;
    [SerializeField, Min(0.01f)] private float recoilReturnTime = 0.07f; // 镜头后坐偏角衰减的时间常数（秒）。

    private Cinemachine3rdPersonFollow follow;
    private ShoulderCameraPlacement placement;
    private readonly CharacterCameraFade fade = new CharacterCameraFade();
    private const float Clearance = 0.002f;
    private RaycastHit[] armHits = new RaycastHit[4];
    private CapsuleCollider capsule;
    private float freeDistance;
    private bool leftShoulder;
    private float sideOffset;
    private float travelLag;
    private float postureHeight;
    private Vector3 center;
    private Vector3 pelvisOffset;
    private bool followingPelvis;
    private float yaw;
    private float pitch;
    private float aimWeight;
    private Vector2 recoil; // X 为抬升角度，Y 为向右偏移角度。
    private Camera recoilOutput;
    private Quaternion baseOutputRotation;
    private int lastRefreshFrame = -1;
    private bool ownsView;
    private CinemachineBrain.UpdateMethod previousUpdate;
    private CinemachineBrain.BrainUpdateMethod previousBlend;
    internal Camera OutputCamera => brain && brain.isActiveAndEnabled ? brain.OutputCamera : null;
    internal float SensitivityScale { get; set; } = 1f;

    // 场景相机先等待本机角色生成，远端角色不会接管观察目标。
    private void Awake()
    {
        follow = virtualCamera ? virtualCamera.GetCinemachineComponent<Cinemachine3rdPersonFollow>() : null;
        placement = virtualCamera ? virtualCamera.GetComponent<ShoulderCameraPlacement>() : null;
        if (!brain && Camera.main)
            brain = Camera.main.GetComponent<CinemachineBrain>();
        enabled = false;
        if (!brain || !follow || !placement || virtualCamera.Follow != transform)
            Debug.LogError("肩视角需要输出相机 Brain、第三人称跟随和构图扩展。", this);
    }

    // 重新入场时不继承上一角色的后坐、倒地跟随和镜头插值。
    internal void Bind(Player owner)
    {
        enabled = false;
        player = owner;
        if (!owner || !brain || !follow || !placement || virtualCamera.Follow != transform) return;
        enabled = true;
    }

    // 接管鼠标及镜头求值时机。
    private void OnEnable()
    {
        if (!player) { enabled = false; return; }
        capsule = player.GetComponent<CapsuleCollider>();
        pitch = aimWeight = travelLag = 0f;
        leftShoulder = followingPelvis = false;
        sideOffset = shoulderWidth;
        lastRefreshFrame = -1;
        yaw = player.transform.eulerAngles.y;
        postureHeight = TargetHeight();
        center = player.BodyPosition + player.VisualOffset + Vector3.up * postureHeight;
        // 给纵向惯性留出探测余量。整次绑定期间探测长度固定，开镜只在已探明的范围内构图。
        freeDistance = follow.CameraDistance;
        follow.CameraDistance = freeDistance + maxTravelLag;
        virtualCamera.PreviousStateIsValid = false;
        previousUpdate = brain.m_UpdateMethod;
        previousBlend = brain.m_BlendUpdateMethod;
        brain.m_UpdateMethod = CinemachineBrain.UpdateMethod.ManualUpdate;
        brain.m_BlendUpdateMethod = CinemachineBrain.BrainUpdateMethod.LateUpdate;
        ownsView = true;
        ObservationView.Register(this, () => OutputCamera);
        LocalCursor.SetViewActive(true);
        fade.Bind(player, OutputCamera, characterFadeShader);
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

    // 正常输入在 Player.Update 内已完成求值。晚于该阶段才入场、菜单接管或死亡时在这里补刷。
    private void LateUpdate()
    {
        if (!player)
        {
            enabled = false;
            return;
        }

        RefreshView(player.UsesAimCamera);
        // Player.LateUpdate 已完成姿态采样和本发结算，直接开火时也可单独显示受阻标志。
        bool blocked = player.Combat?.IsMuzzleBlocked() == true;
        if (aimReticle) aimReticle.enabled = blocked || player.UsesAimCamera && player.CanUseWeapon &&
            player.Input.AllowsWeapon;
        if (blockedMark && blockedMark.activeSelf != blocked) blockedMark.SetActive(blocked);
        if (aimDot && aimDot.activeSelf == blocked) aimDot.SetActive(!blocked);
    }

    // 更新镜头跟随和剩余后坐，供输入管线从本帧实际画面读取准星。
    internal void RefreshView(bool aiming, Vector2? angles = null, bool swapShoulder = false)
    {
        if (lastRefreshFrame == Time.frameCount)
            return;
        lastRefreshFrame = Time.frameCount;
        if (swapShoulder) leftShoulder = !leftShoulder;
        if (angles.HasValue)
        {
            yaw = angles.Value.x;
            pitch = angles.Value.y;
        }
        aimWeight = Mathf.MoveTowards(aimWeight, aiming ? 1f : 0f,
            Time.deltaTime / (aiming ? aimInTime : aimOutTime));
        UpdateShoulder(Time.deltaTime);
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

    // 击倒与起身沿用已经生效的动作进度，不让头部动画逐帧带动镜头。
    private float TargetHeight() => Mathf.Lerp(followHeight, capsule ? capsule.radius : 0.32f,
        player.BodyProgress.FallFraction ?? 0f);

    // 横移直接跟随。高度只滤掉短促起伏，纵向惯性沿观察轴改变机距，不横推准星。
    private void UpdateShoulder(float dt)
    {
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 body = player.BodyPosition;
        bool ragdoll = player.RagdollActive;
        if (ragdoll && !followingPelvis) pelvisOffset = center - body;
        followingPelvis = ragdoll;
        // 死亡会清空击倒进度。保留最后的姿态高度，直到释放骨骼后改为跟随骨盆位移。
        if (!player.IsDead) postureHeight = TargetHeight();
        Vector3 target = ragdoll ? body + pelvisOffset : body + player.VisualOffset + Vector3.up * postureHeight;
        Vector3 movement = target - center;
        float heightLag = Mathf.Clamp(movement.y * Mathf.Exp(-dt / heightSmoothing), -maxHeightLag, maxHeightLag);
        center = target - Vector3.up * heightLag;
        movement.y = 0f;
        float advance = Vector3.Dot(movement, rotation * Vector3.forward);
        travelLag = Mathf.Clamp((travelLag + advance) * Mathf.Exp(-dt / 0.07f), -maxTravelLag, maxTravelLag);

        // 选侧不受墙面改变。换肩与离墙均从上一帧实际位置出发，途中可直接反向。
        float length = placement.Prepare(freeDistance + travelLag, aimWeight);
        float step = 2f * shoulderWidth * dt / swapTime;
        float next = Mathf.MoveTowards(sideOffset, leftShoulder ? -shoulderWidth : shoulderWidth, step);
        Vector3 right = rotation * Vector3.right;
        sideOffset = LimitArmTravel(next, right, rotation * Vector3.back, length, step);
        Vector3 shoulder = center + right * sideOffset;
        transform.SetPositionAndRotation(ConstrainShoulder(body, shoulder), rotation);
    }

    // 用上一帧实际机位在本帧横轴上的投影覆盖角色横移和转向。只允许收肩，不替玩家换边。
    private float LimitArmTravel(float next, Vector3 right, Vector3 back, float reach, float step)
    {
        if (follow.CameraCollisionFilter.value == 0 || reach <= Clearance) return next;
        float start = 0f;
        float previousReach = 0f;
        if (recoilOutput)
        {
            Vector3 eye = recoilOutput.transform.position;
            previousReach = Vector3.Distance(eye, transform.position);
            float projected = Vector3.Dot(eye - center, right);
            start = Mathf.Clamp(projected, Mathf.Min(0f, Mathf.Min(sideOffset, next)),
                Mathf.Max(0f, Mathf.Max(sideOffset, next)));
        }
        // 退镜时即使肩侧不动也可能需要收肩，才能让镜头从门框前伸回去。
        if (Mathf.Abs(next - start) <= 0.0001f && previousReach + Clearance >= reach) return next;

        float depth = ArmDepth(center + right * start, back, reach);
        float margin = follow.CameraRadius * 0.5f;
        if (start != 0f && reach - depth > margin)
        {
            // 斜靠整面墙时不要为几厘米的空间突然换到中心轴。旧机位仍安全时按换肩速度回收。
            float middle = ArmDepth(center, back, reach);
            if (middle - depth > margin)
            {
                float limit = SweepArm(0f, next, right, back, middle);
                if (depth + margin < Mathf.Min(previousReach, reach)) return limit;
                return Mathf.MoveTowards(sideOffset, limit, step);
            }
        }
        return SweepArm(start, next, right, back, depth);
    }

    // 整段镜头臂平移，门框只挡住镜头后半段时也能在碰撞前停住。
    private float SweepArm(float start, float next, Vector3 right, Vector3 back, float depth)
    {
        if (depth <= Clearance || Mathf.Abs(next - start) <= 0.0001f) return next;
        Vector3 pivot = center + right * start;
        Vector3 end = pivot + back * depth;
        float sign = Mathf.Sign(next - start);
        float travel = Mathf.Abs(next - start);
        int count;
        while (true)
        {
            count = Physics.CapsuleCastNonAlloc(pivot, end, follow.CameraRadius, right * sign, armHits,
                travel, follow.CameraCollisionFilter, QueryTriggerInteraction.Ignore);
            if (count < armHits.Length) break;
            System.Array.Resize(ref armHits, armHits.Length * 2);
        }
        for (int i = 0; i < count; i++)
        {
            var hit = armHits[i];
            if (!string.IsNullOrEmpty(follow.IgnoreTag) && hit.collider.CompareTag(follow.IgnoreTag)) continue;
            travel = Mathf.Min(travel, Mathf.Max(0f, hit.distance - Clearance));
        }
        return start + sign * travel;
    }

    // 只测扫掠起点的可用长度，最终后方避障和离墙恢复仍由 Cinemachine 求解。
    private float ArmDepth(Vector3 pivot, Vector3 back, float reach) =>
        RuntimeUtility.SphereCastIgnoreTag(pivot, follow.CameraRadius, back, out var hit, reach,
            follow.CameraCollisionFilter, follow.IgnoreTag) ? Mathf.Max(0f, hit.distance - Clearance) : reach;

    // 从真实胶囊内向期望肩点扫，联机纠偏与跟随误差也必须经过同一次检测。
    private Vector3 ConstrainShoulder(Vector3 body, Vector3 shoulder)
    {
        int mask = follow.CameraCollisionFilter;
        if (mask == 0) return shoulder;
        float radius = follow.CameraRadius * 1.05f;
        Vector3 origin = body;
        if (capsule && capsule.enabled)
        {
            float span = capsule.direction == 1 ? Mathf.Max(0f, capsule.height * 0.5f - capsule.radius) : 0f;
            float height = Mathf.Clamp(center.y - body.y, capsule.center.y - span, capsule.center.y + span);
            origin.y += height;
        }
        else origin.y += radius;

        // 布娃娃、初始穿插或移动障碍可能使球扫起点无效，优先回到身体中部或上帧安全肩点。
        if (Physics.CheckSphere(origin, radius, mask, QueryTriggerInteraction.Ignore))
        {
            Vector3 middle = capsule && capsule.enabled ? body + capsule.center : body + Vector3.up * (2f * radius);
            if (!Physics.CheckSphere(middle, radius, mask, QueryTriggerInteraction.Ignore))
                origin = middle;
            else if (virtualCamera.PreviousStateIsValid &&
                !Physics.CheckSphere(transform.position, radius, mask, QueryTriggerInteraction.Ignore))
                origin = transform.position;
        }
        Vector3 arm = shoulder - origin;
        float length = arm.magnitude;
        if (length < 0.0001f || !RuntimeUtility.SphereCastIgnoreTag(origin, radius, arm / length,
                out var hit, length, mask, follow.IgnoreTag)) return shoulder;
        float fraction = Mathf.Clamp01((hit.distance - Clearance) / length);
        sideOffset *= fraction;
        return origin + arm * fraction;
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
        if (blockedMark) blockedMark.SetActive(false);
        if (aimDot) aimDot.SetActive(true);
        if (ownsView)
        {
            fade.Release();
            if (follow) follow.CameraDistance = freeDistance;
            if (placement) placement.Prepare(0f, 0f);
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
