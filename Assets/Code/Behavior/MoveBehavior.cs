using UnityEngine;

// 根据当前输入提供自由移动或瞄准侧移的运动目标。
public sealed class MoveBehavior : BehaviorBase
{
    private readonly CharacterCommand command;
    private readonly float walkSpeed;
    private readonly float runSpeed;
    public override ActionIntent Animation => new ActionIntent(CharacterAction.Ground);
    public override bool AllowsFacingOverride => true;
    public override MotionTarget Motion => new MotionTarget(
        command.MoveDirection * (command.WantsWalk ? walkSpeed : runSpeed), command.MoveDirection);

    // 保存移动输入和走跑速度，申请下半身。
    public MoveBehavior(CharacterCommand command, float walkSpeed, float runSpeed) : base(BehaviorParts.LowerBody)
    {
        this.command = command;
        this.walkSpeed = walkSpeed;
        this.runSpeed = runSpeed;
    }

    // 有移动方向时请求接管下半身。
    public override bool CanEnter() => command.MoveDirection.sqrMagnitude > 0f;

    // 松开移动或有其他动作申请接管时让位。
    public override bool CanExit(BehaviorExitRequest request) => request.IsInterruption || !CanEnter();

    // 移动从当前输入连续开始。
    public override void Enter() { }

    // 运动目标由本帧输入直接求得。
    public override void Update() { }

    // 结束时由新行为提供下一份目标。
    public override void End() { }
}
