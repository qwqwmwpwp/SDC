using UnityEngine;
using UnityEngine.InputSystem;

// 采样玩家动作资源，登记相机相对移动、瞄准及按键意愿。
public sealed class PlayerInputPipeline : CharacterInputPipeline
{
    [SerializeField] private InputActionAsset actions;
    [SerializeField] private ShoulderCameraRig shoulderCamera;

    private InputActionMap map;
    private InputAction move;
    private InputAction look;
    private InputAction aim;
    private InputAction walk;
    private InputAction roll;

    // 创建本实例独立的动作映射并缓存绑定，避免角色之间互相启停输入。
    private void Awake()
    {
        map = actions ? actions.FindActionMap("Player")?.Clone() : null;
        move = map?.FindAction("Move");
        look = map?.FindAction("Look");
        aim = map?.FindAction("Aim");
        walk = map?.FindAction("Walk");
        roll = map?.FindAction("Roll");
        if (move == null || aim == null || walk == null || roll == null)
        {
            Debug.LogError("玩家输入管线需要输入资源中的 Player/Move、Aim、Walk 和 Roll 动作。", this);
            enabled = false;
        }
        if (shoulderCamera && look == null)
        {
            Debug.LogError("肩视角需要输入资源中的 Player/Look 动作。", this);
            enabled = false;
        }
    }

    // 开始跟踪本实例的输入动作。
    private void OnEnable() => map?.Enable();

    // 暂停本实例的输入动作。
    private void OnDisable() => map?.Disable();

    // 释放运行时动作映射的绑定状态。
    private void OnDestroy() => map?.Dispose();

    // 将二维移动换算到水平世界坐标，登记持续输入与本帧翻滚点按。
    public override void Collect(Vector3 characterForward, ref CharacterInputFrame frame)
    {
        Vector3 forward = shoulderCamera && shoulderCamera.isActiveAndEnabled
            ? shoulderCamera.ApplyLook(look.ReadValue<Vector2>())
            : ReadCameraForward(characterForward);
        Vector2 axis = move.ReadValue<Vector2>();
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        frame.MoveDirection = Vector3.ClampMagnitude(right * axis.x + forward * axis.y, 1f);
        frame.AimDirection = forward;
        frame.WantsAim = aim.IsPressed();
        frame.WantsWalk = walk.IsPressed();
        frame.RollPressed |= roll.WasPressedThisFrame();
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
