using UnityEngine;
using UnityEngine.InputSystem;
using RPG4.LoadoutTemplate;

// 采样玩家动作资源，登记相机相对移动、瞄准及按键意愿。
public sealed class PlayerInputPipeline : CharacterInputPipeline
{
    [SerializeField] private InputActionAsset actions;
    private ShoulderCameraRig shoulderView;
    internal bool MenuBlocked { get; set; }

    private InputActionMap map;
    private InputAction move;
    private InputAction look;
    private InputAction aim;
    private InputAction walk;
    private InputAction fire;
    private InputAction reload;
    private Player character;
    private LocalRoleBackpack backpack;
    private bool HasShoulderView => shoulderView && shoulderView.isActiveAndEnabled;
    private readonly InputAction[] selections = new InputAction[4];
    private static readonly LoadoutSlotId[] WeaponSlots = { LoadoutSlotId.PrimaryWeapon1, LoadoutSlotId.PrimaryWeapon2,
        LoadoutSlotId.SecondaryWeapon, LoadoutSlotId.MeleeWeapon };

    // 角色激活前完成本机镜头接线。远端玩家无需创建输入映射。
    internal void Bind(ShoulderCameraRig rig) => shoulderView = rig;

    // 创建本实例独立的动作映射并缓存绑定，避免角色之间互相启停输入。
    private void Awake()
    {
        if (!enabled) return;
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
        if (character) character.CancelWeaponInput();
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
        if (MenuBlocked)
        {
            frame.HasLocalControl = frame.WeaponInputBlocked = true;
            frame.FireHeld = fire?.IsPressed() == true;
            return;
        }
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
        var camera = HasShoulderView ? shoulderView : null;
        Vector2 angles = default;
        Vector3 forward = camera
            ? camera.ReadLook(browsing ? Vector2.zero : look.ReadValue<Vector2>(), out angles)
            : ReadCameraForward(characterForward);
        View = new ViewIntent(camera, angles);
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

    // 未配置肩视角的场景沿用主摄像机的水平朝向。
    private static Vector3 ReadCameraForward(Vector3 characterForward)
    {
        Camera view = Camera.main;
        Vector3 forward = Vector3.ProjectOnPlane(view ? view.transform.forward : characterForward, Vector3.up);
        if (view && forward.sqrMagnitude < 0.0001f)
            forward = Vector3.ProjectOnPlane(view.transform.up, Vector3.up);
        return forward.normalized;
    }
}
