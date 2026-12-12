using System;
using RPG4.Backpack.Core;
using RPG4.Backpack.Items;

namespace RPG4.Backpack.Equipment
{
    // 记录换弹已完成的库存阶段，用于中断后保留已经发生的交换或上膛。
    public enum WeaponReloadStage { None, Started, MagazineCommitted, Chambered, Completed }

    // 维护一件枪械的开火节拍、未提交射击、动作收势和换弹时序。
    public sealed class FirearmActionState : WeaponActionState
    {
        private readonly IFirearmInventory inventory;
        private WeaponActionKind action;
        private int lastRunFrame = -1;
        private bool shotRequested;
        private int pendingFrame = -1;
        private ulong pendingRevision;
        private bool pendingSustained;
        private bool shotDuringHold;
        private bool committing;
        private double shotTime;
        private double nextShotTime;
        private double attackEnds;
        private double reloadStarted;
        private ItemId selectedMagazine;
        private ItemId installedAtStart;

        private WeaponDefinitionFragment Definition => Item.WeaponState.Definition;
        public WeaponReloadStage ReloadStage { get; private set; }
        public float ReloadPhase { get; private set; }
        public double ReloadStartedAt => reloadStarted;
        public string LastReloadError { get; private set; }
        public double NextShotTime => nextShotTime;

        // 绑定枪械的库存事务端。
        public FirearmActionState(RuntimeItem item, IFirearmInventory inventory)
            : base(item)
        {
            this.inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
            if (item.WeaponState == null) throw new ArgumentException("缺少枪械持久状态。", nameof(item));
            Definition.Validate();
        }

        // 查询当次换弹或开火申请，单发只接受按下边沿，连发也接受持续按住。
        public override WeaponActionPlan Describe(double now, WeaponActionInput input)
        {
            if (action == WeaponActionKind.Reload || committing) return default;
            if (WantsReload(input))
                return new WeaponActionPlan(WeaponActionKind.Reload, WeaponActionParts.UpperBody);
            if (action == WeaponActionKind.Attack || !CanFire(now, input)) return default;
            return new WeaponActionPlan(WeaponActionKind.Attack, WeaponActionParts.UpperBody);
        }

        // 在换弹、射击收势或仍有弹的连发等待期间保持当前占用。
        public override bool CanContinue(double now, WeaponActionInput input)
        {
            if (action == WeaponActionKind.Reload) return true;
            return action == WeaponActionKind.Attack && (shotRequested || pendingFrame >= 0 || now < attackEnds
                || input.FireHeld && Definition.FireMode == WeaponFireMode.Automatic && inventory.CanFire(ItemId));
        }

        // 推进换弹或锁存待发请求，点射可保留至抵肩，显式停火会撤回旧请求。
        public override void Run(double now, int frame, WeaponActionInput input, WeaponActionPlan plan)
        {
            if (frame <= lastRunFrame || committing || plan.Parts != WeaponActionParts.UpperBody) return;
            lastRunFrame = frame;
            pendingFrame = -1;
            if (plan.Kind == WeaponActionKind.Reload)
            {
                if (action == WeaponActionKind.None && input.ReloadPressed) BeginReload(now);
                if (action == WeaponActionKind.Reload) AdvanceReload(now);
                return;
            }
            if (plan.Kind != WeaponActionKind.Attack || action == WeaponActionKind.Reload) return;
            if (!input.FireHeld || input.FirePressed) shotDuringHold = false;
            if (input.WithdrawFire || WantsReload(input))
            {
                shotRequested = false;
                return;
            }
            if (shotRequested || !CanFire(now, input)) return;
            if (action == WeaponActionKind.None)
            {
                ActionRevision++;
                action = WeaponActionKind.Attack;
            }
            shotRequested = true;
            pendingSustained = input.FireHeld && !input.FirePressed && shotDuringHold;
        }

        // 按开火模式、射速时间点及此枪当前的持久弹药状态检查本发。
        private bool CanFire(double now, WeaponActionInput input)
            => !input.WithdrawFire && (input.FirePressed || input.FireHeld && Definition.FireMode == WeaponFireMode.Automatic)
                && now >= nextShotTime && inventory.CanFire(ItemId);

        // 角色在本帧抵肩后才将锁存请求转为一次可提交射击。
        public override void PrepareShoulderedShot(double now, int frame)
        {
            if (!shotRequested || lastRunFrame != frame || action != WeaponActionKind.Attack) return;
            shotRequested = false;
            if (now < nextShotTime || !inventory.CanFire(ItemId)) return;
            pendingRevision = ActionRevision;
            pendingFrame = frame;
            shotTime = now;
        }

        // 本帧的同一次动作尚未被中断或提交时才需要采集枪口。
        public override bool HasPendingShot(int frame) => pendingFrame == frame && pendingFrame >= 0
            && action == WeaponActionKind.Attack && !committing && pendingRevision == ActionRevision;

        // 仅消费本帧、同一动作的待发请求，事务成功后即使回调中断也返回已提交的快照。
        public override bool TryCommitShot(int frame, out WeaponShot shot)
        {
            shot = default;
            if (!HasPendingShot(frame)) return false;
            pendingFrame = -1;
            // 事务可同步触发换枪，先固定动作身份并关闭二次提交入口。
            ItemId id = ItemId;
            double time = shotTime;
            ulong revision = ActionRevision;
            bool sustained = pendingSustained;
            committing = true;
            try
            {
                if (!inventory.TryConsumeShot(id, out ConsumedRound round, out _)) return false;
                WeaponCombatParameters parameters = round.Parameters;
                nextShotTime = time + parameters.Interval;
                if (ActionRevision == revision)
                {
                    attackEnds = time + round.ShotDuration;
                    shotDuringHold = true;
                }
                shot = new WeaponShot(id, round.Sequence, time, sustained, parameters.Ammo.AmmoType, round.AmmoItemType,
                    parameters.Damage, round.Range, parameters.Spread, parameters.Ammo.PelletCount, round.RecoilPitch, round.RecoilYaw);
                return true;
            }
            finally { committing = false; }
        }

        // 换弹能够获准时优先撤销等待抵肩的点射，两处审批共用同一条件。
        private bool WantsReload(WeaponActionInput input) =>
            input.ReloadPressed && (CanChamber() || inventory.HasCompatibleMagazine(Item));

        // 检查当前空膛是否可以直接由已装弹匣供弹。
        private bool CanChamber() => FirearmAmmoRules.CanChamber(Item.WeaponState, inventory.Catalog);

        // 锁定本次换入的弹匣身份，开始动作时尚不改变库存。
        private void BeginReload(double now)
        {
            if (!inventory.TrySelectReloadMagazine(Item, out selectedMagazine) && !CanChamber()) return;
            installedAtStart = Item.WeaponState.Magazine?.ItemId ?? ItemId.None;
            ActionRevision++;
            action = WeaponActionKind.Reload;
            reloadStarted = now;
            ReloadPhase = 0f;
            LastReloadError = null;
            ReloadStage = WeaponReloadStage.Started;
            PublishReload();
        }

        // 按定义的提交时点换匣、上膛并结束，各阶段通过同一角色库存分别提交。
        private void AdvanceReload(double now)
        {
            ulong revision = ActionRevision;
            ReloadPhase = (float)Math.Min(1d, (now - reloadStarted) / Definition.ReloadDuration);
            if (ReloadStage == WeaponReloadStage.Started && ReloadPhase >= Definition.ReloadCommitFraction)
            {
                if ((Item.WeaponState.Magazine?.ItemId ?? ItemId.None) != installedAtStart)
                {
                    Cancel();
                    return;
                }
                if (selectedMagazine.IsValid && !inventory.TryExchangeMagazine(ItemId, selectedMagazine, out string error))
                {
                    LastReloadError = error;
                    Cancel();
                    return;
                }
                if (ActionRevision != revision) return;
                ReloadStage = WeaponReloadStage.MagazineCommitted;
                PublishReload();
                if (ActionRevision != revision) return;
            }
            if (ReloadStage == WeaponReloadStage.MagazineCommitted && ReloadPhase >= Definition.ChamberFraction)
            {
                ItemId expected = selectedMagazine.IsValid ? selectedMagazine : installedAtStart;
                if ((Item.WeaponState.Magazine?.ItemId ?? ItemId.None) != expected)
                {
                    Cancel();
                    return;
                }
                if (Item.WeaponState.ChamberAmmo.IsEmpty && !inventory.TryChamberRound(ItemId, out string error))
                {
                    LastReloadError = error;
                    Cancel();
                    return;
                }
                if (ActionRevision != revision) return;
                ReloadStage = WeaponReloadStage.Chambered;
                PublishReload();
                if (ActionRevision != revision) return;
            }
            if (ReloadPhase < 1f) return;
            action = WeaponActionKind.None;
            ReloadStage = WeaponReloadStage.Completed;
            PublishReload();
        }

        // 通知观察者换弹动作阶段已经推进。
        private void PublishReload() => EventBus.Global.Publish(InvChannels.WeaponActionChanged, this);

        // 撤回待发和未完成的换弹阶段，保留已经提交的弹药、序号与下一次可开火时间。
        public override void Cancel()
        {
            bool wasReloading = action == WeaponActionKind.Reload;
            ActionRevision++;
            action = WeaponActionKind.None;
            pendingFrame = -1;
            shotRequested = false;
            attackEnds = 0d;
            shotDuringHold = false;
            selectedMagazine = ItemId.None;
            if (!wasReloading) return;
            ReloadStage = WeaponReloadStage.None;
            ReloadPhase = 0f;
            PublishReload();
        }

        // 事务通知内或射速冷却内换枪时保留此枪的时钟。
        public bool NeedsRetention(double now) => committing || now < nextShotTime;
    }
}
