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
        burstSize = 0;
        resumeAt = 0d;
        AllowsShot = false;
        InventoryChanged();
    }

    // 登记本帧武器输入，实际弹数达到本轮目标时通知走位决策。
    internal bool Collect(CharacterEquipment equipment, bool engaged, bool visible, bool aligned,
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
            burstSize = 0;
            return false;
        }

        double now = Time.timeAsDouble;
        WeaponItemState item = weapon.Item.WeaponState;
        if (burstSize > 0 && item.ShotSequence >= startSequence && item.ShotSequence - startSequence >= (ulong)burstSize)
        {
            burstSize = 0;
            float shortest = Mathf.Max(0f, burstPause.x);
            resumeAt = now + Random.Range(shortest, Mathf.Max(shortest, burstPause.y));
            return true;
        }
        if (!ReadyToShoot(equipment, visible, now, ref frame) || !aligned)
        {
            burstSize = 0;
            return false;
        }
        SubmitTrigger(item, visible, now, ref frame);
        return false;
    }

    // 检查库存变动后的实际供弹条件，换弹期间把上半身交给已获批的武器动作。
    private bool ReadyToShoot(CharacterEquipment equipment, bool visible, double now, ref CharacterInputFrame frame)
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
            var reload = new WeaponActionInput(false, false, true);
            frame.ReloadPressed = weapon.Describe(now, reload).Kind == WeaponActionKind.Reload;
        }
        return canFire;
    }

    // 每轮开始只按下一次扳机，自动武器继续按住；遮挡期间只延续已经开始的一轮。
    private void SubmitTrigger(WeaponItemState item, bool visible, double now, ref CharacterInputFrame frame)
    {
        bool starting = burstSize == 0;
        bool automatic = item.Definition.FireMode == WeaponFireMode.Automatic;
        if (starting)
        {
            if (!visible || now < resumeAt || now < weapon.NextShotTime) return;
            int minimum = Mathf.Max(1, minBurst);
            burstSize = automatic ? Random.Range(minimum, Mathf.Max(minimum, maxBurst) + 1) : 1;
            startSequence = item.ShotSequence;
        }
        AllowsShot = true;
        frame.WithdrawFire = false;
        frame.FireHeld = automatic;
        frame.FirePressed = starting;
    }
}
