using UnityEngine;

// 发布角色本帧的持续输入，并保存待消费的翻滚点按现场。
public sealed class CharacterCommand
{
    private CharacterInputFrame current;
    private (Vector3 move, Vector3 forward)? pendingRoll;

    public Vector3 MoveDirection => current.MoveDirection;
    public Vector3 AimDirection => current.AimDirection;
    public bool WantsAim => current.WantsAim;
    public bool WantsWalk => current.WantsWalk;
    public bool WantsRoll => pendingRoll.HasValue;

    // 在所有管线登记完毕后发布输入，点按只锁存第一份尚未消费的现场。
    public void Apply(CharacterInputFrame frame, Vector3 characterForward)
    {
        current = frame;
        if (frame.RollPressed && !pendingRoll.HasValue)
            pendingRoll = (frame.MoveDirection, characterForward);
    }

    // 在翻滚进入时交出点按当帧的移动和朝向，同时释放待处理请求。
    public (Vector3 move, Vector3 forward) ConsumeRoll()
    {
        var request = pendingRoll.Value;
        pendingRoll = null;
        return request;
    }

    // 角色停用时清空持续输入与尚未消费的请求。
    public void Clear()
    {
        current = default;
        pendingRoll = null;
    }
}
