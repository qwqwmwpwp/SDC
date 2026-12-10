// 在下半身空闲时持续提供地面运动目标，零输入自然回到静止。
public sealed class MoveBehavior : FixedPartsBehavior
{
    private readonly CharacterCommand command;
    private readonly System.Func<bool, float> readSpeed;
    public override ActionIntent Animation => new ActionIntent(CharacterAction.Ground);
    public override bool AllowsFacingOverride => true;
    public override MotionTarget Motion => new MotionTarget(
        command.MoveDirection * readSpeed(command.WantsWalk), command.MoveDirection);

    // 绑定当前输入和有效走跑速度的读取入口。
    public MoveBehavior(CharacterCommand command, System.Func<bool, float> readSpeed) : base(BehaviorParts.LowerBody)
    {
        this.command = command;
        this.readSpeed = readSpeed;
    }

    // 随时可以补齐空闲的下半身。
    public override bool CanEnter() => true;

    // 仅在其他行为需要下半身时让位。
    public override bool CanExit(BehaviorExitRequest request) => request.IsInterruption;

    // 接管时直接使用最新输入。
    public override void Enter(BehaviorRequest approved) { }

    // 运动目标由本帧输入直接求得。
    public override void Update() { }

    // 结束时由新行为提供下一份目标。
    public override void End() { }
}
