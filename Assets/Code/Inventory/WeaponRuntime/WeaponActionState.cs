using System;
using RPG4.Backpack.Items;

namespace RPG4.Backpack.Equipment
{
    // 描述武器向角色申请的身体部位，近战等状态可以一次申请全身。
    [Flags]
    public enum WeaponActionParts { None = 0, UpperBody = 1, LowerBody = 2, FullBody = UpperBody | LowerBody }

    // 区分攻击和换弹，具体攻击阶段由当前武器自己维护。
    public enum WeaponActionKind { None, Attack, Reload }

    // 保留当次输入的边沿和持续状态，供审批与实际进入分别使用。
    public readonly struct WeaponActionInput
    {
        public readonly bool FirePressed, FireHeld, ReloadPressed, WithdrawFire;

        // 普通按键采样保留已经锁存的点射。
        public WeaponActionInput(bool firePressed, bool fireHeld, bool reloadPressed)
            : this(firePressed, fireHeld, reloadPressed, false) { }

        // 固定本次武器输入采样和输入源明确撤回待发射击的决定。
        public WeaponActionInput(bool firePressed, bool fireHeld, bool reloadPressed, bool withdrawFire)
        {
            FirePressed = firePressed;
            FireHeld = fireHeld;
            ReloadPressed = reloadPressed;
            WithdrawFire = withdrawFire;
        }
    }

    // 描述武器本次申请的动作和身体部位，空值表示没有合适的动作。
    public readonly struct WeaponActionPlan
    {
        public readonly WeaponActionKind Kind;
        public readonly WeaponActionParts Parts;

        // 将动作类型和占用部位绑定到同一次申请。
        public WeaponActionPlan(WeaponActionKind kind, WeaponActionParts parts)
        {
            Kind = kind;
            Parts = parts;
        }
    }

    // 维护一件武器的动作实例，向角色提供查询、推进和中断入口。
    public abstract class WeaponActionState
    {
        public RuntimeItem Item { get; private set; }
        public ItemId ItemId => Item.ItemId;
        public ulong ActionRevision { get; protected set; }

        // 绑定此动作状态所属的物品身份。
        protected WeaponActionState(RuntimeItem item) => Item = item ?? throw new ArgumentNullException(nameof(item));

        // 库存事务替换实例时保留同一件武器的动作和冷却。
        public void Rebind(RuntimeItem item)
        {
            if (item == null || item.ItemId != ItemId)
                throw new ArgumentException("武器状态只能重新绑定相同物品。", nameof(item));
            Item = item;
        }

        // 查询新动作是否可以申请，查询本身不改变动作或库存。
        public abstract WeaponActionPlan Describe(double now, WeaponActionInput input);

        // 查询当前动作是否还需继续占位，包括两发之间的等待。
        public abstract bool CanContinue(double now, WeaponActionInput input);

        // 在获准的部位上开始或推进同一次动作，每帧只接受一次。
        public abstract void Run(double now, int frame, WeaponActionInput input, WeaponActionPlan plan);

        // 立即撤回当前动作及其尚未提交的攻击。
        public abstract void Cancel();

        // 允许需要抵肩的武器在本帧姿态就绪后准备射击。
        public virtual void PrepareShoulderedShot(double now, int frame) { }

        // 查询是否需要在当前帧采集枪口并提交一发射击。
        public virtual bool HasPendingShot(int frame) => false;

        // 仅有射击动作的实现可以提交本帧排队的一发。
        public virtual bool TryCommitShot(int frame, out WeaponShot shot)
        {
            shot = default;
            return false;
        }
    }
}
