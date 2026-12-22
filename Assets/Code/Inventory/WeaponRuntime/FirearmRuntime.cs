using System;
using RPG4.Backpack.Items;

namespace RPG4.Backpack.Equipment
{
    // 一发已经过来源校准的报告。批次时间只用于比较同一射手的发送间隔。
    public readonly struct ReportedRound
    {
        public readonly double SentAt;
        public readonly ulong Sequence;
        public readonly int PelletCount;

        // 固定单发的发送时刻、弹药序号和弹丸数量。
        public ReportedRound(double sentAt, ulong sequence, int pelletCount)
        {
            SentAt = sentAt;
            Sequence = sequence;
            PelletCount = pelletCount;
        }
    }

    // 跟随物品的只有射速时钟。待发、收势和换弹均由正在执行的角色行为保存。
    public sealed class FirearmRuntime
    {
        private bool committing;
        private double nextSendTime;
        public RuntimeItem Item { get; private set; }
        public ItemId ItemId => Item.ItemId;
        public double NextShotTime { get; private set; }

        // 仅在首次装备时校验定义，库存工作副本替换不改变冷却。
        public FirearmRuntime(RuntimeItem item)
        {
            Item = item ?? throw new ArgumentNullException(nameof(item));
            if (item.WeaponState == null) throw new ArgumentException("缺少枪械持久状态。", nameof(item));
            item.WeaponState.Definition.Validate();
        }

        // 仅用相同身份的库存副本替换数据引用。
        public void Rebind(RuntimeItem item)
        {
            if (item == null || item.ItemId != ItemId)
                throw new ArgumentException("枪械只能重新绑定相同物品。", nameof(item));
            Item = item;
        }

        // 允许短时合批，但既要符合发送节拍，也不能在主机时钟上持续透支射速。
        private bool OnSchedule(IFirearmInventory inventory, double now, in ReportedRound report)
        {
            if (!inventory.IsAuthority || !(report.SentAt >= 0 && report.SentAt < double.PositiveInfinity) ||
                report.SentAt + 0.015 < nextSendTime ||
                !FirearmAmmoRules.TryPreviewShot(Item, inventory.Catalog, 0, out var preview) ||
                report.Sequence != preview.Sequence || report.PelletCount != preview.Parameters.Ammo.PelletCount)
                return false;
            return now + Math.Min(0.35, 2d * preview.Parameters.Interval) >= NextShotTime;
        }

        // 一次事务固定弹药、弹序和冷却。同步通知中的换枪不能让这发再次提交。
        public bool TryCommit(IFirearmInventory inventory, double now, bool sustained, ReportedRound? report,
            out WeaponShot shot, out double recoveryEnd)
        {
            shot = default;
            recoveryEnd = 0;
            if (committing || (report.HasValue ? !OnSchedule(inventory, now, report.Value) : now < NextShotTime))
                return false;
            var id = ItemId;
            committing = true;
            try
            {
                if (!inventory.TryStartShot(id, out ConsumedRound round)) return false;
                var parameters = round.Parameters;
                double time = Math.Max(now, NextShotTime);
                NextShotTime = time + parameters.Interval;
                if (report.HasValue)
                    nextSendTime = Math.Max(nextSendTime, report.Value.SentAt) + parameters.Interval;
                recoveryEnd = time + round.ShotDuration;
                shot = new WeaponShot(id, round.Sequence, time, sustained, parameters.Ammo.AmmoType, round.AmmoItemType,
                    parameters.Damage, round.Range, parameters.Spread, parameters.Ammo.PelletCount, round.RecoilPitch, round.RecoilYaw);
                return true;
            }
            finally { committing = false; }
        }

        // 事务内换枪时，时钟尚未写回也要保留这支枪。
        public bool NeedsRetention(double now) => committing || now < NextShotTime;
    }
}
