using Mirror;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using UnityEngine;

// 主机为每名远端操作者维护请求去重和进行中的换弹。射速时钟仍跟随枪械实例。
internal sealed class CombatAuthority
{
    private readonly Player actor;
    private readonly CharacterEquipment equipment;
    private readonly CharacterHealth health;
    private readonly CombatHitValidator validator = new CombatHitValidator();
    private ulong lastRequest;
    private FirearmActionState reloading;
    private CombatOrder reloadOrder;
    private double nextCorrection;

    internal CombatAuthority(Player actor)
    {
        this.actor = actor;
        equipment = actor.GetComponent<CharacterEquipment>();
        health = actor.GetComponent<CharacterHealth>();
    }

    private bool CanAct(in CombatOrder order) =>
        actor && actor.isActiveAndEnabled && actor.Owner != null && actor.ControlVersion == order.Control &&
        actor.CanUseWeapon && !actor.Inventory.IsOpen && health && health.isActiveAndEnabled && !health.IsDead &&
        equipment && equipment.isActiveAndEnabled && equipment.Role.IsAuthority &&
        equipment.CurrentWeapon?.ItemId.Value == order.Weapon;

    private bool Accept(in CombatOrder order)
    {
        if (order.Request <= lastRequest) return false;
        lastRequest = order.Request;
        // 镜头使用包含插值延迟的主机时间线。原始批次时间只比较间隔，不与主机绝对时钟混用。
        double age = NetworkTime.unscaledTime - order.Time;
        return age >= -0.25 && age <= 1.25 && CanAct(order);
    }

    internal bool TryFire(in CombatShotRequest request)
    {
        if (!Accept(request.Order) || equipment.CurrentWeapon is not FirearmActionState gun || gun.Reloading ||
            !equipment.TryCaptureShot(gun.ItemId, out var origin)) return false;
        // 保留开火包抵达前的瞄准方向，不能让随包的运动快照为同一发的视线作证。
        var priorAim = actor.AimDirection;
        if (!(request.Motion.Phase >= RifleRaiseMotion.ContactPhase && request.Motion.Phase <= 1f) ||
            !actor.TryLocateShot(request.Motion, origin, out var pose) ||
            !CombatHitValidator.PlausibleAim(priorAim, pose, request) ||
            !FirearmAmmoRules.TryPreviewShot(gun.Item, equipment.Role.ManifestCatalog, 0, out ConsumedRound round) ||
            request.Sequence != round.Sequence || request.Pellets?.Length != round.Parameters.Ammo.PelletCount ||
            !gun.TryCommitRemoteShot(Time.timeAsDouble, actor.Owner.remoteTimeStamp,
                round.Parameters.Interval, out WeaponShot shot)) return false;

        // 已通过开火许可的整发先扣弹。个别弹丸落在容差外只丢弃命中，不能让未命中免扣弹。
        var impacts = validator.Validate(health, pose, request, shot);
        equipment.PlayRemoteShot(origin);
        CombatNetwork.BroadcastShot(actor, shot);
        impacts.ApplyDamage();
        return true;
    }

    // 同一批预测失败只需一次完整校正，避免连续旧请求反复触发大型库存快照。
    internal void CorrectInventory()
    {
        if (!equipment || Time.unscaledTimeAsDouble < nextCorrection) return;
        nextCorrection = Time.unscaledTimeAsDouble + 0.25;
        actor.Inventory.SendTo(actor.Owner);
    }

    internal bool BeginReload(in CombatOrder order)
    {
        if (!Accept(order) || reloading != null || equipment.CurrentWeapon is not FirearmActionState gun) return false;
        gun.BeginReload(Time.timeAsDouble);
        if (!gun.Reloading) return false;
        reloadOrder = order;
        reloading = gun;
        return true;
    }

    internal void TickReload()
    {
        if (reloading == null) return;
        if (CanAct(reloadOrder) && equipment.CurrentWeapon == reloading)
            reloading.AdvanceReload(Time.timeAsDouble);
        else if (reloading.Reloading) reloading.Cancel();
        if (reloading == null || reloading.Reloading) return;
        bool completed = reloading.ReloadStage == WeaponReloadStage.Completed;
        reloading = null;
        if (actor && actor.Owner != null) CombatNetwork.ReplyReload(actor.Owner, reloadOrder, completed);
    }

    internal void Cancel(in CombatOrder order)
    {
        if (reloadOrder.Request == order.Request && reloadOrder.Weapon == order.Weapon) Cancel();
    }

    internal void Cancel()
    {
        var ending = reloading;
        reloading = null;
        if (ending?.Reloading == true) ending.Cancel();
    }
}
