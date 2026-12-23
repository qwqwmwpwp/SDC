using RPG4.Backpack.Items;
using UnityEngine;

// 按当前枪械的真实弹药、成功出枪数和敌人的观察结果生成扳机与换弹输入。
[System.Serializable]
internal sealed class EnemyFireControl
{
    [SerializeField, Min(1)] private int minBurst = 2;
    [SerializeField, Min(1)] private int maxBurst = 3;
    [SerializeField] private Vector2 burstPause = new Vector2(0.45f, 0.85f);
    private ItemId weapon;
    private ulong startSequence;
    private bool waitingForFirst;
    private int burstSize;
    private double resumeAt;
    private bool ammoDirty = true, canFire, checkedReload;
    internal bool AllowsShot { get; private set; }

    // 库存事务完成后再检查枪膛与备用弹匣，空库存不会逐帧触发换弹申请。
    internal void InventoryChanged()
    {
        ammoDirty = true;
        checkedReload = false;
    }

    // 结束本轮并清除旧武器的计数，恢复控制时重新检查装备。
    internal void Reset()
    {
        weapon = ItemId.None;
        waitingForFirst = false;
        burstSize = 0;
        resumeAt = 0d;
        AllowsShot = false;
        InventoryChanged();
    }

    // 登记本帧武器输入，实际弹数达到本轮目标时通知走位决策。
    internal bool Collect(in CharacterCombatStatus status, bool engaged, bool visible, bool aligned, ref CharacterInputFrame frame)
    {
        var current = status.AllowsWeapon ? status.WeaponId : ItemId.None;
        if (weapon != current)
        {
            Reset();
            weapon = current;
        }
        frame.WithdrawFire = true;
        AllowsShot = false;
        if (!engaged || weapon.IsNone)
        {
            waitingForFirst = false;
            burstSize = 0;
            return false;
        }

        double now = Time.timeAsDouble;
        ulong sequence = status.ShotSequence;
        // 申请被替换时允许重新发起，只有实际提交了第一发才开始计算本轮数量。
        if (waitingForFirst && sequence > startSequence)
        {
            waitingForFirst = false;
            int minimum = Mathf.Max(1, minBurst);
            burstSize = status.Automatic
                ? Random.Range(minimum, Mathf.Max(minimum, maxBurst) + 1) : 1;
        }
        if (burstSize > 0 && sequence >= startSequence && sequence - startSequence >= (ulong)burstSize)
        {
            burstSize = 0;
            float shortest = Mathf.Max(0f, burstPause.x);
            resumeAt = now + Random.Range(shortest, Mathf.Max(shortest, burstPause.y));
            return true;
        }
        if (!status.IsAttacking)
        {
            waitingForFirst = false;
            burstSize = 0;
        }
        if (status.Reloading || !ReadyToShoot(status, visible, ref frame) || !aligned)
        {
            waitingForFirst = false;
            burstSize = 0;
            return false;
        }
        SubmitTrigger(status, visible, now, ref frame);
        return false;
    }

    // 检查库存变动后的实际供弹条件，换弹期间把上半身交给已获批的武器动作。
    private bool ReadyToShoot(in CharacterCombatStatus status, bool visible, ref CharacterInputFrame frame)
    {
        if (ammoDirty)
        {
            ammoDirty = false;
            canFire = status.CanFire();
        }
        if (!canFire && status.ChamberEmpty && visible && !checkedReload)
        {
            checkedReload = true;
            // 输入只登记意愿，下次角色更新时再仲裁。
            frame.ReloadPressed = true;
        }
        return canFire;
    }

    // 每轮开始只按下一次扳机，自动武器继续按住；遮挡期间只延续已经开始的一轮。
    private void SubmitTrigger(in CharacterCombatStatus status, bool visible, double now, ref CharacterInputFrame frame)
    {
        bool starting = !waitingForFirst && burstSize == 0;
        if (starting)
        {
            if (!visible || now < resumeAt || now < status.NextShotTime) return;
            waitingForFirst = true;
            startSequence = status.ShotSequence;
        }
        AllowsShot = true;
        frame.WithdrawFire = false;
        frame.FireHeld = status.Automatic;
        frame.FirePressed = starting;
    }
}
