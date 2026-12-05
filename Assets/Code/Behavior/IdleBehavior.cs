// 在下半身空闲时持续待机，直到其他行为接管。
public sealed class IdleBehavior : BehaviorBase
{
    public override ActionIntent Animation => new ActionIntent(CharacterAction.Ground);
    public override bool AllowsFacingOverride => true;

    // 将待机的占用范围固定为下半身。
    public IdleBehavior() : base(BehaviorParts.LowerBody) { }

    // 允许调度器随时用待机补齐下半身。
    public override bool CanEnter() => true;

    // 保持待机并接受其他行为的接管请求。
    public override bool CanExit(BehaviorExitRequest request) => request.IsInterruption;

    // 开始本次待机。
    public override void Enter() { }

    // 维持本帧待机。
    public override void Update() { }

    // 结束本次待机。
    public override void End() { }
}
