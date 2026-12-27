using System;
using RPG4.Backpack.Core;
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

    /// <summary>预测或主机提交时固定的本发参数，不从后续可变配件或弹匣反查。</summary>
    public readonly struct WeaponShot
    {
        // 固定库存事务成功时的枪号、弹种以及本发的战斗参数。
        public WeaponShot(ItemId weaponId, ulong sequence, double time,
            BackpackTag ammoType, BackpackTag ammoItemType, float damage, float range,
            float spreadDegrees, int pelletCount, float recoilPitch, float recoilYaw)
        {
            WeaponId = weaponId; Sequence = sequence; Time = time;
            AmmoType = ammoType; AmmoItemType = ammoItemType; Damage = damage; Range = range;
            SpreadDegrees = spreadDegrees; PelletCount = pelletCount;
            RecoilPitch = recoilPitch; RecoilYaw = recoilYaw;
        }
        public ItemId WeaponId { get; }
        public ulong Sequence { get; }
        public double Time { get; }
        public BackpackTag AmmoType { get; }
        public BackpackTag AmmoItemType { get; }
        public float Damage { get; }
        public float Range { get; }
        public float SpreadDegrees { get; }
        public int PelletCount { get; }
        public float RecoilPitch { get; }
        public float RecoilYaw { get; }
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

        // 一次事务固定弹药、弹序和冷却。同步通知中的换枪不能让这发再次提交。
        public bool TryCommit(IFirearmInventory inventory, double now, ReportedRound? report,
            out WeaponShot shot, out double recoveryEnd)
        {
            shot = default;
            recoveryEnd = 0;
            if (committing) return false;
            ShotRequirements? requirements = null;
            if (report is ReportedRound remote)
            {
                // 先筛掉无效的发送时间。依赖弹药与配件的条件留给库存，在扣弹前一次核对。
                if (!inventory.IsAuthority || !(remote.SentAt >= 0 && remote.SentAt < double.PositiveInfinity) ||
                    remote.SentAt + 0.015 < nextSendTime) return false;
                requirements = new ShotRequirements(remote.Sequence, remote.PelletCount, now, NextShotTime);
            }
            else if (now < NextShotTime) return false;
            var id = ItemId;
            committing = true;
            try
            {
                if (!inventory.TryStartShot(id, out ConsumedRound round, requirements)) return false;
                var parameters = round.Parameters;
                double time = Math.Max(now, NextShotTime);
                NextShotTime = time + parameters.Interval;
                if (report.HasValue)
                    nextSendTime = Math.Max(nextSendTime, report.Value.SentAt) + parameters.Interval;
                recoveryEnd = time + round.ShotDuration;
                shot = new WeaponShot(id, round.Sequence, time, parameters.Ammo.AmmoType, round.AmmoItemType,
                    parameters.Damage, round.Range, parameters.Spread, parameters.Ammo.PelletCount, round.RecoilPitch, round.RecoilYaw);
                return true;
            }
            finally { committing = false; }
        }

        // 事务内换枪时，时钟尚未写回也要保留这支枪。
        public bool NeedsRetention(double now) => committing || now < NextShotTime;
    }
}
