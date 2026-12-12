using UnityEngine;
using UnityEngine.InputSystem;
using RPG4.LoadoutTemplate;
using RPG4.Backpack.Equipment;

// 采样玩家动作资源，登记相机相对移动、瞄准及按键意愿。
public sealed class PlayerInputPipeline : CharacterInputPipeline
{
    [SerializeField] private InputActionAsset actions;
    [SerializeField] private ShoulderCameraRig shoulderView;

    private InputActionMap map;
    private InputAction move;
    private InputAction look;
    private InputAction aim;
    private InputAction walk;
    private InputAction fire;
    private InputAction reload;
    private Player character;
    private Vector2 angles;
    private int lookFrame = -1;
    private LocalRoleBackpack backpack;
    private bool HasShoulderView => shoulderView && shoulderView.isActiveAndEnabled;
    private readonly ReticleTarget reticle = new ReticleTarget();
    private readonly InputAction[] selections = new InputAction[4];
    private static readonly LoadoutSlotId[] WeaponSlots = { LoadoutSlotId.PrimaryWeapon1, LoadoutSlotId.PrimaryWeapon2,
        LoadoutSlotId.SecondaryWeapon, LoadoutSlotId.MeleeWeapon };

    // 创建本实例独立的动作映射并缓存绑定，避免角色之间互相启停输入。
    private void Awake()
    {
        map = actions ? actions.FindActionMap("Player")?.Clone() : null;
        move = map?.FindAction("Move");
        look = map?.FindAction("Look");
        aim = map?.FindAction("Aim");
        walk = map?.FindAction("Walk");
        fire = map?.FindAction("Attack");
        reload = map?.FindAction("Reload");
        character = GetComponentInParent<Player>();
        backpack = GetComponentInParent<LocalRoleBackpack>();
        for (int i = 0; i < selections.Length; i++) selections[i] = map?.FindAction("Weapon" + (i + 1));
        if (move == null || aim == null || walk == null)
        {
            Debug.LogError("玩家输入管线需要输入资源中的 Player/Move、Aim 和 Walk 动作。", this);
            enabled = false;
        }
    }

    // 开始跟踪本实例的输入动作。
    private void OnEnable()
    {
        map?.Enable();
        if (!backpack) return;
        backpack.WindowOpened += CancelWeaponInput;
        if (backpack.IsOpen) CancelWeaponInput();
    }

    // 窗口占用操作时阻止本帧尚未完成的提交。
    private void CancelWeaponInput()
    {
        if (character) character.Controls?.CancelWeaponInput();
    }

    // 停用输入源时只撤回未提交的执行许可。
    private void OnDisable()
    {
        CancelWeaponInput();
        if (backpack) backpack.WindowOpened -= CancelWeaponInput;
        map?.Disable();
    }

    // 释放运行时动作映射的绑定状态。
    private void OnDestroy() => map?.Dispose();

    // 用本帧水平视向换算移动和转身，镜头俯仰保留在观察目标上。
    public override void Collect(Vector3 characterForward, ref CharacterInputFrame frame)
    {
        if (HasShoulderView && look == null)
        {
            Debug.LogError("肩视角需要输入资源中的 Player/Look 动作。", this);
            enabled = false;
            return;
        }
        frame.HasLocalControl = true;
        for (int i = 0; i < selections.Length; i++)
        {
            if (selections[i] != null && selections[i].WasPressedThisFrame())
                frame.Selection = WeaponSlots[i];
        }
        bool browsing = backpack && backpack.IsOpen;
        frame.WeaponInputBlocked |= browsing;
        lookFrame = HasShoulderView ? Time.frameCount : -1;
        Vector3 forward = HasShoulderView
            ? shoulderView.ReadLook(browsing ? Vector2.zero : look.ReadValue<Vector2>(), out angles)
            : ReadCameraForward(characterForward);
        Vector2 axis = move.ReadValue<Vector2>();
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        frame.MoveDirection = Vector3.ClampMagnitude(right * axis.x + forward * axis.y, 1f);
        frame.ViewForward = forward;
        frame.WantsAim = aim.IsPressed();
        frame.WantsWalk = walk.IsPressed();
        frame.FirePressed = fire?.WasPressedThisFrame() == true;
        frame.FireHeld = fire?.IsPressed() == true;
        frame.ReloadPressed = reload?.WasPressedThisFrame() == true;
    }

    // 每帧先更新肩视角，再按姿态需求从同帧画面解析准星；无肩视角时沿用主摄像机。
    public override void AfterBehaviorUpdate(Transform character, bool isAiming, bool needsAimPoint,
        bool needsSightLine, ref Vector3? point, ref Ray? sightLine)
    {
        if (HasShoulderView)
            shoulderView.RefreshView(isAiming, lookFrame == Time.frameCount ? angles : (Vector2?)null);
        if (!needsAimPoint && !needsSightLine)
            return;
        Camera camera = HasShoulderView ? shoulderView.OutputCamera : Camera.main;
        if (needsSightLine)
            sightLine = camera ? camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)) : (Ray?)null;
        if (needsAimPoint)
            point = camera ? reticle.Resolve(camera, character) : (Vector3?)null;
    }

    // 未配置肩视角的场景沿用主摄像机的水平朝向。
    private static Vector3 ReadCameraForward(Vector3 characterForward)
    {
        Camera view = Camera.main;
        Vector3 forward = Vector3.ProjectOnPlane(view ? view.transform.forward : characterForward, Vector3.up);
        if (view && forward.sqrMagnitude < 0.0001f)
            forward = Vector3.ProjectOnPlane(view.transform.up, Vector3.up);
        return forward.normalized;
    }

    // 将实际扣弹并结算的一发后坐提交给当前肩视角。
    public override void ApplyShotRecoil(WeaponShot shot)
    {
        if (HasShoulderView)
            shoulderView.AddShotRecoil(shot.RecoilPitch, shot.RecoilYaw);
    }
}
