using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using UnityEngine;

// 按当前枪械的真实弹药、成功出枪数和敌人的观察结果生成扳机与换弹输入。
[System.Serializable]
internal sealed class EnemyFireControl
{
    [SerializeField, Min(1)] private int minBurst = 2;
    [SerializeField, Min(1)] private int maxBurst = 3;
    [SerializeField] private Vector2 burstPause = new Vector2(0.45f, 0.85f);
    private FirearmActionState weapon;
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
        weapon = null;
        waitingForFirst = false;
        burstSize = 0;
        resumeAt = 0d;
        AllowsShot = false;
        InventoryChanged();
    }

    // 登记本帧武器输入，实际弹数达到本轮目标时通知走位决策。
    internal bool Collect(CharacterEquipment equipment, bool executing, bool engaged, bool visible, bool aligned,
        ref CharacterInputFrame frame)
    {
        FirearmActionState current = equipment ? equipment.CurrentWeapon as FirearmActionState : null;
        if (weapon != current)
        {
            Reset();
            weapon = current;
        }
        frame.WithdrawFire = true;
        AllowsShot = false;
        if (!engaged || weapon == null)
        {
            waitingForFirst = false;
            burstSize = 0;
            return false;
        }

        double now = Time.timeAsDouble;
        WeaponItemState item = weapon.Item.WeaponState;
        // 申请被替换时允许重新发起，只有实际提交了第一发才开始计算本轮数量。
        if (waitingForFirst && item.ShotSequence > startSequence)
        {
            waitingForFirst = false;
            int minimum = Mathf.Max(1, minBurst);
            burstSize = item.Definition.FireMode == WeaponFireMode.Automatic
                ? Random.Range(minimum, Mathf.Max(minimum, maxBurst) + 1) : 1;
        }
        if (burstSize > 0 && item.ShotSequence >= startSequence && item.ShotSequence - startSequence >= (ulong)burstSize)
        {
            burstSize = 0;
            float shortest = Mathf.Max(0f, burstPause.x);
            resumeAt = now + Random.Range(shortest, Mathf.Max(shortest, burstPause.y));
            return true;
        }
        if (!executing)
        {
            waitingForFirst = false;
            burstSize = 0;
        }
        if (!ReadyToShoot(equipment, visible, ref frame) || !aligned)
        {
            waitingForFirst = false;
            burstSize = 0;
            return false;
        }
        SubmitTrigger(item, visible, now, ref frame);
        return false;
    }

    // 检查库存变动后的实际供弹条件，换弹期间把上半身交给已获批的武器动作。
    private bool ReadyToShoot(CharacterEquipment equipment, bool visible, ref CharacterInputFrame frame)
    {
        if (weapon.ReloadStage is WeaponReloadStage.Started or WeaponReloadStage.MagazineCommitted or WeaponReloadStage.Chambered)
            return false;
        if (ammoDirty)
        {
            ammoDirty = false;
            canFire = equipment.Role.CanFire(weapon.ItemId);
        }
        if (!canFire && weapon.Item.WeaponState.ChamberAmmo.IsEmpty && visible && !checkedReload)
        {
            checkedReload = true;
            // 输入只登记意愿，下次角色更新时再仲裁。
            frame.ReloadPressed = true;
        }
        return canFire;
    }

    // 每轮开始只按下一次扳机，自动武器继续按住；遮挡期间只延续已经开始的一轮。
    private void SubmitTrigger(WeaponItemState item, bool visible, double now, ref CharacterInputFrame frame)
    {
        bool starting = !waitingForFirst && burstSize == 0;
        bool automatic = item.Definition.FireMode == WeaponFireMode.Automatic;
        if (starting)
        {
            if (!visible || now < resumeAt || now < weapon.NextShotTime) return;
            waitingForFirst = true;
            startSequence = item.ShotSequence;
        }
        AllowsShot = true;
        frame.WithdrawFire = false;
        frame.FireHeld = automatic;
        frame.FirePressed = starting;
    }
}
