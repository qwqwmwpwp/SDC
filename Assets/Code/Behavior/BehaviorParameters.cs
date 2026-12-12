using RPG4.Backpack.Equipment;
using UnityEngine;

// 记录本轮最新的移动方向、速度档位和基础速度。
internal sealed class MovementParameters
{
    internal Vector3 Direction { get; private set; }
    internal bool Walking { get; private set; }
    internal float Speed { get; private set; }

    // 保留模拟输入强度，速度使用米每秒。
    internal void Capture(Vector3 direction, bool walking, float speed)
    {
        Direction = direction;
        Walking = walking;
        Speed = speed;
    }
}

// 瞄准和连续使用相同姿态的动作共用本轮视向与速度配置。
internal sealed class AimParameters
{
    internal bool Available { get; private set; }
    internal bool Requested { get; private set; }
    internal Vector3 Facing { get; private set; }
    internal MovementOverride Speeds { get; private set; }

    // 保存本轮实际视向与速度，输入源撤回时不再产生瞄准意愿。
    internal void Capture(bool requested, Vector3 facing, AimMovementSpeeds speeds, bool available)
    {
        Available = available;
        Requested = available && requested;
        Facing = facing;
        Speeds = speeds.Read();
    }

    // 外部操作取消时同时撤回已采集的瞄准申请。
    internal void Revoke() => Available = Requested = false;
}

// 保存本轮采集的装备与输入，供下一次角色更新时评估或提前撤销。
internal sealed class AttackParameters
{
    internal WeaponActionState Weapon { get; private set; }
    internal WeaponActionInput Input { get; private set; }

    // 输入源失效时使用空身份，已获准的旧操作随之失效。
    internal void Capture(WeaponActionState weapon, WeaponActionInput input)
    {
        Weapon = weapon;
        Input = input;
    }
}
