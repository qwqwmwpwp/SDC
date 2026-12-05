using UnityEngine;

// 锁定本次翻滚方向，在恢复操控前独占全身。
public sealed class RollBehavior : BehaviorBase
{
    private readonly CharacterCommand command;
    private readonly float speed;
    private readonly float duration;
    private Vector3 direction;
    private float endTime;
    private uint sequence;
    public override ActionIntent Animation => new ActionIntent(CharacterAction.Roll, sequence);
    public override MotionTarget Motion => new MotionTarget(direction * speed, direction);

    // 设置翻滚的运动速度和接管时长。
    public RollBehavior(CharacterCommand command, float speed, float duration) : base(BehaviorParts.FullBody)
    {
        this.command = command;
        this.speed = speed;
        this.duration = duration;
    }

    // 已收到翻滚点按时申请两个槽位。
    public override bool CanEnter() => command.WantsRoll;

    // 翻滚结束时恢复行为接管。
    public override bool CanExit(BehaviorExitRequest request) => Time.time >= endTime;

    // 消费点按并按当时的移动或朝向锁定翻滚方向，开始本次计时。
    public override void Enter()
    {
        var request = command.ConsumeRoll();
        direction = request.move.sqrMagnitude > 0f ? request.move.normalized : request.forward;
        endTime = Time.time + duration;
        sequence++;
    }

    // 翻滚期间保持进入时确定的运动目标。
    public override void Update() { }

    // 槽位交接时释放本次翻滚。
    public override void End() { }
}
