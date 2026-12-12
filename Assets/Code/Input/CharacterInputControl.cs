using RPG4.Backpack.Equipment;
using UnityEngine;

// 汇集输入、执行选槽并冻结各行为的参数，取消通知可以即时撤回本轮提交资格。
internal sealed class CharacterInputControl
{
    private readonly CharacterInputPipeline[] pipelines;
    private readonly CharacterEquipment equipment;
    private readonly CharacterWeaponMount mount;
    private CharacterInputFrame input;
    private bool cancelled, waitForTriggerRelease;
    internal readonly MovementParameters Movement = new MovementParameters();
    internal readonly AimParameters Aim = new AimParameters();
    internal readonly AttackParameters Attack = new AttackParameters();
    internal bool Active { get; private set; }
    internal bool InterruptPose { get; private set; }
    internal bool LocalControl => input.HasLocalControl;
    internal bool AllowsWeapon => Active && !cancelled && !input.WeaponInputBlocked;

    // 参数对象在注册前一次分配，后续每轮只更新值。
    internal CharacterInputControl(CharacterInputPipeline[] pipelines, CharacterEquipment equipment,
        CharacterWeaponMount mount)
    {
        this.pipelines = pipelines;
        this.equipment = equipment;
        this.mount = mount;
    }

    // 每次启用只订阅一次本角色的装备变化。
    internal void Enable()
    {
        Active = true;
        if (equipment) equipment.WeaponChanged += CancelWeaponInput;
    }

    // 每帧从空白输入开始，不保留上帧的按键边沿。
    internal void BeginFrame() => input = default;

    // 身体占用不影响输入采样，玩家与 AI 都可以继续更新意愿。
    internal void Collect(Vector3 forward)
    {
        if (!Active) return;
        foreach (var pipeline in pipelines)
        {
            if (pipeline && pipeline.isActiveAndEnabled) pipeline.Collect(forward, ref input);
            if (!Active) return;
        }
    }

    // 所有输入源采集完成后才提交独立的选槽操作。
    internal void PrepareEquipment()
    {
        if (input.Selection.HasValue && equipment)
            equipment.TrySelectWeapon(input.Selection.Value, out _);
    }

    // 连续参数供本轮执行，动作意愿留到下次更新开始时评估。
    internal void Capture(float walkSpeed, float runSpeed, AimMovementSpeeds speeds, bool hasAnimation)
    {
        if (!Active) return;
        Movement.Capture(input.MoveDirection, input.WantsWalk, input.WantsWalk ? walkSpeed : runSpeed);

        bool blocked = input.WeaponInputBlocked || cancelled;
        bool supportsAim = mount && mount.SupportsAim;
        Aim.Capture(input.WantsAim, input.ViewForward, speeds, !blocked && supportsAim);

        var weapon = !blocked && equipment && equipment.isActiveAndEnabled ? equipment.CurrentWeapon : null;
        if (weapon == null)
            waitForTriggerRelease = input.FireHeld;
        else if (!input.FireHeld || input.FirePressed)
            waitForTriggerRelease = false;

        bool acceptFire = weapon != null && !waitForTriggerRelease && supportsAim && hasAnimation;
        Attack.Capture(weapon, new WeaponActionInput(acceptFire && input.FirePressed,
            acceptFire && input.FireHeld, weapon != null && input.ReloadPressed, input.WithdrawFire));
        InterruptPose = cancelled;
        cancelled = false;
    }

    // 在采样后或下一轮交接前发生取消时，立即作废锁存输入和提交许可。
    internal void CancelWeaponInput()
    {
        if (!Active) return;
        cancelled = true;
        waitForTriggerRelease |= input.FireHeld || Attack.Input.FireHeld;
        Aim.Revoke();
        Attack.Capture(null, default);
    }

    // 撤销订阅和持有的装备身份，下一次启用要求重新确认持续输入。
    internal void Stop()
    {
        if (equipment) equipment.WeaponChanged -= CancelWeaponInput;
        Active = cancelled = InterruptPose = false;
        waitForTriggerRelease = true;
        input = default;
        Aim.Revoke();
        Attack.Capture(null, default);
    }
}
