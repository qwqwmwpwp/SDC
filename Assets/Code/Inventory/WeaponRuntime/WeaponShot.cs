using RPG4.Backpack.Core;
using RPG4.Backpack.Items;

namespace RPG4.Backpack.Equipment
{
    /// <summary>预测或主机提交时固定的本发参数，不从后续可变配件或弹匣反查。</summary>
    public readonly struct WeaponShot
    {
        // 固定库存事务成功时的枪号、弹种以及本发的战斗参数。
        public WeaponShot(ItemId weaponId, ulong sequence, double time, bool sustained,
            BackpackTag ammoType, BackpackTag ammoItemType, float damage, float range,
            float spreadDegrees, int pelletCount, float recoilPitch, float recoilYaw)
        {
            WeaponId = weaponId; Sequence = sequence; Time = time; Sustained = sustained;
            AmmoType = ammoType; AmmoItemType = ammoItemType; Damage = damage; Range = range;
            SpreadDegrees = spreadDegrees; PelletCount = pelletCount;
            RecoilPitch = recoilPitch; RecoilYaw = recoilYaw;
        }
        public ItemId WeaponId { get; }
        public ulong Sequence { get; }
        public double Time { get; }
        public bool Sustained { get; }
        public BackpackTag AmmoType { get; }
        public BackpackTag AmmoItemType { get; }
        public float Damage { get; }
        public float Range { get; }
        public float SpreadDegrees { get; }
        public int PelletCount { get; }
        public float RecoilPitch { get; }
        public float RecoilYaw { get; }
    }
}
