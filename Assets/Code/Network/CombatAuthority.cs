using Mirror;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using UnityEngine;

// 连接归属在房间入口核对。这里只校准操作和射击依据，不持有攻击或换弹进度。
internal sealed class CombatAuthority
{
    private readonly PlayerSync sync;
    private readonly CharacterEquipment equipment;
    private readonly CombatHitValidator validator = new CombatHitValidator();
    private ulong lastRequest;
    private double nextCorrection;

    // 只在首次接到该操作者的战斗请求时绑定。
    internal CombatAuthority(PlayerSync sync)
    {
        this.sync = sync;
        equipment = sync.Actor.GetComponent<CharacterEquipment>();
    }

    // 可靠通道共用请求号。重复抵达的成功申请不能在第二次处理时被当作拒绝。
    internal bool Take(in CombatOrder order)
    {
        if (order.Request <= lastRequest) return false;
        lastRequest = order.Request;
        return true;
    }

    // 网络端只核对时效、控制期和物品标识，动作冲突留给行为判断。
    private bool Calibrate(in CombatOrder order, double maxAge, out double age, out FirearmRuntime gun)
    {
        age = NetworkTime.unscaledTime - order.Time;
        gun = equipment ? equipment.CurrentWeapon : null;
        return age >= -0.25 && age <= maxAge && sync.Owner != null && sync.ControlVersion == order.Control &&
            sync.Actor && sync.Actor.Combat != null && gun != null && gun.ItemId.Value == order.Weapon;
    }

    // 最新样本即刻受理，迟到样本只查已核准轨迹。拒绝射击不撤回独立成立的运动。
    internal bool TryFire(in CombatShotRequest request)
    {
        if (!Calibrate(request.Order, MotionSync.ShotHistoryWindow, out var age, out var gun) ||
            !equipment.TryCaptureShot(gun.ItemId, out var origin)) return false;
        sync.AcceptMotion(request.Motion);
        if (!sync.TryLocateShot(request, origin, age, out var pose)) return false;
        var report = new ReportedRound(sync.Owner.remoteTimeStamp, request.Sequence, request.Pellets?.Length ?? 0);
        var path = new ReportedPath(this, request, pose, age);
        return sync.Actor.Combat.SubmitRemote(gun, origin, path, report);
    }

    // 值类型携带当次证据，只有整发提交后才做逐颗复核。模型位置只供枪焰使用。
    private readonly struct ReportedPath : IShotPath
    {
        private readonly CombatAuthority authority;
        private readonly CombatShotRequest request;
        private readonly WeaponShotOrigin pose;
        private readonly double age;

        internal ReportedPath(CombatAuthority authority, in CombatShotRequest request, in WeaponShotOrigin pose, double age)
        {
            this.authority = authority;
            this.request = request;
            this.pose = pose;
            this.age = age;
        }

        public BulletImpacts Resolve(CharacterHealth health, in WeaponShotOrigin origin, in WeaponShot shot) =>
            authority.validator.Validate(authority.sync.Session, health, pose, request, shot, age);

        public void ConfirmHit(ShotOutcome outcome)
        {
            // 伤害回调期间可能断线，不能把旧连接的回执发给重连者。
            var sync = authority.sync;
            if (sync.RemoteCombat == authority && sync.Owner != null)
                CombatNetwork.ReplyHit(sync.Owner, request.Order, outcome);
        }
    }

    // 连续旧弹序只触发一次完整校正，每发仍有独立的拒绝回执。
    internal void CorrectInventory()
    {
        if (!equipment || Time.unscaledTimeAsDouble < nextCorrection) return;
        nextCorrection = Time.unscaledTimeAsDouble + 0.25;
        sync.Inventory.SendTo(sync.Owner);
    }

    // 换弹不涉及历史枪口，沿用操作请求时限。
    internal bool BeginReload(in CombatOrder order) =>
        Calibrate(order, 1.25, out _, out var gun) &&
        sync.Actor.Combat.BeginRemoteReload(gun, order.Request, ReplyReload);

    // 只向仍然在场的操作者交付阶段结果。
    private void ReplyReload(ItemId weapon, ulong request, bool completed)
    {
        if (sync.Owner != null)
            CombatNetwork.ReplyReload(sync.Owner, sync.Actor.ActorId, weapon.Value, request, completed);
    }

    // 按原枪和操作号撤销。断线时直接中断当前行为。
    internal void Cancel(in CombatOrder order) =>
        sync.Actor.Combat?.ResolveReload(new ItemId(order.Weapon), order.Request, false);

    // 连接失效时撤销尚未提交的武器动作。
    internal void Cancel()
    {
        if (sync.Actor) sync.Actor.CancelWeaponInput();
    }
}
