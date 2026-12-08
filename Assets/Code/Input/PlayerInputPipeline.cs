using UnityEngine;
using UnityEngine.InputSystem;
using RPG4.LoadoutTemplate;

// 采样玩家动作资源，登记相机相对移动、瞄准及按键意愿。
public sealed class PlayerInputPipeline : CharacterInputPipeline
{
    [SerializeField] private InputActionAsset actions;

    private InputActionMap map;
    private InputAction move;
    private InputAction look;
    private InputAction aim;
    private InputAction walk;
    private LocalRoleBackpack backpack;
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
        backpack = GetComponentInParent<LocalRoleBackpack>();
        for (int i = 0; i < selections.Length; i++) selections[i] = map?.FindAction("Weapon" + (i + 1));
        if (move == null || aim == null || walk == null)
        {
            Debug.LogError("玩家输入管线需要输入资源中的 Player/Move、Aim 和 Walk 动作。", this);
            enabled = false;
        }
    }

    // 开始跟踪本实例的输入动作。
    private void OnEnable() => map?.Enable();

    // 暂停本实例的输入动作。
    private void OnDisable() => map?.Disable();

    // 释放运行时动作映射的绑定状态。
    private void OnDestroy() => map?.Dispose();

    // 用本帧水平视向换算移动和转身，镜头俯仰保留在观察目标上。
    public override void Collect(Vector3 characterForward, ShoulderCameraRig view, ref CharacterInputFrame frame)
    {
        if (view && look == null)
        {
            Debug.LogError("肩视角需要输入资源中的 Player/Look 动作。", this);
            enabled = false;
            return;
        }
        if (backpack && backpack.isActiveAndEnabled)
            for (int i = 0; i < selections.Length; i++)
                if (selections[i] != null && selections[i].WasPressedThisFrame())
                    backpack.Role.TrySelectWeapon(WeaponSlots[i], out _);
        bool browsing = backpack && backpack.IsOpen;
        Vector3 forward = view
            ? view.ApplyLook(browsing ? Vector2.zero : look.ReadValue<Vector2>())
            : ReadCameraForward(characterForward);
        Vector2 axis = move.ReadValue<Vector2>();
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        frame.MoveDirection = Vector3.ClampMagnitude(right * axis.x + forward * axis.y, 1f);
        frame.ViewForward = forward;
        frame.WantsAim = !browsing && aim.IsPressed();
        frame.WantsWalk = walk.IsPressed();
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
