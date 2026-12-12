using RPG4.Backpack.Equipment;

// 分开保存已进入的动作身份和跨帧申请，装备事务及视角采样由执行端负责。
internal sealed class AttackBehavior : BehaviorBase, IApplyBehavior, ICommitBehavior
{
    private readonly AttackParameters parameters;
    private readonly AimParameters aim;
    private readonly CharacterWeaponActions actions;
    private WeaponActionState active;
    private WeaponActionKind kind;
    private WeaponActionPlan nextPlan;
    private WeaponActionInput nextInput;
    private bool nextAimCamera;

    internal bool IsAttacking => active != null && kind == WeaponActionKind.Attack;

    // 交接前参数仍指向上次采集的身份，换装或输入源撤销都会清空它。
    internal override bool RequestValid => parameters.Weapon != null;

    // 只绑定本轮动作输入、共用瞄准参数与本行为可调用的执行能力。
    internal AttackBehavior(AttackParameters parameters, AimParameters aim, CharacterWeaponActions actions)
    {
        this.parameters = parameters;
        this.aim = aim;
        this.actions = actions;
    }

    // 在新输入覆盖前保存上轮的按键边沿和视角意愿，供获准的动作使用。
    internal override BehaviorDecision Evaluate()
    {
        var selected = parameters.Weapon;
        nextInput = parameters.Input;
        nextAimCamera = aim.Requested;
        nextPlan = selected?.Describe(UnityEngine.Time.timeAsDouble, nextInput) ?? default;
        if (nextPlan.Parts == WeaponActionParts.None) return default;
        return new BehaviorDecision(this, (BehaviorParts)nextPlan.Parts,
            active != selected || kind != nextPlan.Kind);
    }

    // 已经开始的动作可以由受伤反应打断。
    internal override bool CanBeInterruptedBy(BehaviorBase candidate) => candidate is InjuryBehavior;

    // 交接先于新一轮输入采集，锁定提出申请时的同一件装备。
    internal override void Enter(in BehaviorDecision decision)
    {
        active = parameters.Weapon;
        kind = nextPlan.Kind;
    }

    // 姿态使用本轮视向，采集期间换装时旧操作不能再驱动新模型。
    internal override BehaviorOutput Update()
    {
        if (active != parameters.Weapon || !aim.Available) return BehaviorOutput.Relaxed;
        return IsAttacking || nextAimCamera ? BehaviorOutput.Aim(aim, nextAimCamera) : BehaviorOutput.Relaxed;
    }

    // 本轮获准的边沿只执行一次，新输入仍可显式撤回等待中的请求。
    void IApplyBehavior.Apply()
    {
        if (active != parameters.Weapon) return;
        var input = nextInput;
        if (parameters.Input.WithdrawFire)
            input = new WeaponActionInput(false, false, input.ReloadPressed, true);
        actions.Apply(active, input, nextPlan);
    }

    // 帧末只消费与本动作身份一致的请求。
    void ICommitBehavior.Commit() => actions.Commit(active);

    // 同步通知可能停用角色，因此先清空本行为持有的身份。
    internal override void End()
    {
        var ending = active;
        active = null;
        kind = WeaponActionKind.None;
        actions.Cancel(ending);
    }
}
