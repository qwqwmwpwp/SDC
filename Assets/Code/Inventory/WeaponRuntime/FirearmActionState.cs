using System;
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
        private double nextSendTime;
        private double attackEnds;
        private double reloadStarted;
        private double latePressUntil;
        private ItemId selectedMagazine;
        private ItemId installedAtStart;

        private WeaponDefinitionFragment Definition => Item.WeaponState.Definition;
        public WeaponReloadStage ReloadStage { get; private set; }
        public float ReloadPhase { get; private set; }
        public string LastReloadError { get; private set; }
        public double NextShotTime => nextShotTime;
        public bool Reloading => action == WeaponActionKind.Reload;

        // 绑定枪械的库存事务端。
        public FirearmActionState(RuntimeItem item, IFirearmInventory inventory)
            : base(item)
        {
            this.inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
            if (item.WeaponState == null) throw new ArgumentException("缺少枪械持久状态。", nameof(item));
            Definition.Validate();
        }

        // 一次决定持续占位和本帧新请求，收势期间仍可接收新的按下边沿。
        public override WeaponActionPlan Describe(double now, WeaponActionInput input)
        {
            if (committing) return default;
            if (action == WeaponActionKind.Reload || WantsReload(input))
                return new WeaponActionPlan(WeaponActionKind.Reload, WeaponActionParts.UpperBody);

            bool held = input.FireHeld && Definition.FireMode == WeaponFireMode.Automatic;
            bool request = !input.WithdrawFire && !shotRequested && now >= nextShotTime &&
                (input.FirePressed || held || latePressUntil > now);
            bool active = action == WeaponActionKind.Attack;
            bool available = (request || active && held) && inventory.CanFire(ItemId);
            bool keep = active && (shotRequested && !input.WithdrawFire || now < attackEnds || held && available);
            if (!keep && !(request && available)) return default;
            return new WeaponActionPlan(WeaponActionKind.Attack, WeaponActionParts.UpperBody, request && available);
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
                // 本地进度刚走完，主机完成回执可能仍在途。短暂保留这一次点按，
                // 仍要在回执后重新通过行为申请，不能越过换弹提前开火。
                if (input.WithdrawFire) latePressUntil = 0;
                else if (!inventory.IsAuthority && input.FirePressed && ReloadPhase >= 1f)
                    latePressUntil = now + 0.25;
                return;
            }
            if (plan.Kind != WeaponActionKind.Attack || action == WeaponActionKind.Reload) return;
            if (!input.FireHeld || input.FirePressed) shotDuringHold = false;
            if (input.WithdrawFire)
            {
                shotRequested = false;
                return;
            }
            if (!plan.RequestShot) return;
            latePressUntil = 0;
            if (action == WeaponActionKind.None)
            {
                ActionRevision++;
                action = WeaponActionKind.Attack;
            }
            shotRequested = true;
            pendingSustained = input.FireHeld && !input.FirePressed && shotDuringHold;
        }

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
            return CommitRound(shotTime, pendingSustained, out shot);
        }

        // KCP 重传会让相隔数帧的射击一起到达。按原始发送间隔检查节拍，
        // 同时用主机时钟累计冷却，最多补两发且不超过 350 毫秒，不能逐包透支射速。
        public bool TryCommitRemoteShot(double now, double sent, float interval, out WeaponShot shot)
        {
            shot = default;
            if (!inventory.IsAuthority || committing || Reloading ||
                !(sent >= 0 && sent < double.PositiveInfinity) || sent + 0.015 < nextSendTime ||
                now + Math.Min(0.35, 2d * interval) < nextShotTime) return false;
            if (!CommitRound(Math.Max(now, nextShotTime), false, out shot)) return false;
            nextSendTime = Math.Max(nextSendTime, sent) + interval;
            return true;
        }

        private bool CommitRound(double time, bool sustained, out WeaponShot shot)
        {
            shot = default;
            // 事务可同步触发换枪，先固定动作身份并关闭二次提交入口。
            ItemId id = ItemId;
            ulong revision = ActionRevision;
            committing = true;
            try
            {
                if (!inventory.TryStartShot(id, out ConsumedRound round)) return false;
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

        // 仅在收到换弹意愿时读取可用的补给。
        private bool WantsReload(WeaponActionInput input) =>
            input.ReloadPressed && (CanChamber() || inventory.HasCompatibleMagazine(Item));

        // 检查当前空膛是否可以直接由已装弹匣供弹。
        private bool CanChamber() => FirearmAmmoRules.CanChamber(Item.WeaponState, inventory.Catalog);

        // 锁定本次换入的弹匣身份，开始动作时尚不改变库存。
        public void BeginReload(double now)
        {
            if (action != WeaponActionKind.None || committing) return;
            if (inventory.IsAuthority)
            {
                if (!inventory.TrySelectReloadMagazine(Item, out selectedMagazine) && !CanChamber()) return;
            }
            else if (!inventory.RequestReload(ItemId)) return;
            installedAtStart = Item.WeaponState.Magazine?.ItemId ?? ItemId.None;
            ActionRevision++;
            action = WeaponActionKind.Reload;
            reloadStarted = now;
            ReloadPhase = 0f;
            LastReloadError = null;
            ReloadStage = WeaponReloadStage.Started;
        }

        // 按定义的提交时点换匣、上膛并结束，各阶段通过同一角色库存分别提交。
        public void AdvanceReload(double now)
        {
            if (!Reloading) return;
            ulong revision = ActionRevision;
            ReloadPhase = (float)Math.Min(1d, (now - reloadStarted) / Definition.ReloadDuration);
            // 客户端只播放进度。实际装入了哪只弹匣、膛内弹和完成时点均由主机回传。
            if (!inventory.IsAuthority) return;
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
            }
            if (ReloadPhase < 1f) return;
            FinishReload();
        }

        // 仅拥有者副本接收主机结论。迟到的消息由库存端按请求号拦截。
        public void ResolveReload(bool completed)
        {
            if (inventory.IsAuthority || !Reloading) return;
            if (completed) FinishReload();
            else Cancel();
        }

        private void FinishReload()
        {
            action = WeaponActionKind.None;
            ReloadStage = WeaponReloadStage.Completed;
            ReloadPhase = 1f;
        }

        // 撤回待发和未完成的换弹阶段，保留已经提交的弹药、序号与下一次可开火时间。
        public override void Cancel()
        {
            bool wasReloading = action == WeaponActionKind.Reload;
            ActionRevision++;
            action = WeaponActionKind.None;
            pendingFrame = -1;
            shotRequested = false;
            attackEnds = 0d;
            latePressUntil = 0;
            shotDuringHold = false;
            selectedMagazine = ItemId.None;
            if (!wasReloading) return;
            if (!inventory.IsAuthority) inventory.CancelReload(ItemId);
            ReloadStage = WeaponReloadStage.None;
            ReloadPhase = 0f;
        }

        // 事务通知内或射速冷却内换枪时保留此枪的时钟。
        public bool NeedsRetention(double now) => committing || now < nextShotTime;
    }
}
