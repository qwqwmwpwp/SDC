using System;
using RPG4.Backpack.Core;
using UnityEngine;

namespace RPG4.Backpack.Items
{
    internal static class WeaponDefinitionValidation
    {
        internal static void Number(float value, float minimum, string path)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < minimum)
                throw new InvalidOperationException(path + " 数值非法。");
        }

        internal static void Tag(BackpackTag tag, bool optional, string path)
        {
            if (optional && tag.IsEmpty) return;
            if (!tag.IsValid || tag.Name.Length > RuntimeItemSnapshot.MaxItemTypeLength)
                throw new InvalidOperationException(path + " 标签非法。");
        }
    }

    public enum WeaponFireMode
    {
        Automatic = 0,
        SemiAutomatic = 1
    }

    /// <summary>武器的射击与换弹定义；运行状态由装备层持有。</summary>
    [Serializable]
    public sealed class WeaponDefinitionFragment : InventoryItemFragment
    {
        [SerializeField] private WeaponFireMode fireMode = WeaponFireMode.Automatic;
        [SerializeField, Min(0.01f)] private float shotInterval = 0.16f;
        [SerializeField, Min(0.01f)] private float shotDuration = 0.24f;
        [SerializeField, Min(0f)] private float fadeOutDuration = 0.12f;
        [SerializeField, Min(0.01f)] private float reloadDuration = 1.6f;
        [SerializeField] private BackpackTag ammoType;
        [SerializeField] private BackpackTag magazineType;
        [SerializeField, Min(0.01f)] private float maxDurability = 100f;
        [SerializeField, Min(0f)] private float durabilityPerShot = 1f;
        [SerializeField, Min(0f)] private float baseDamage = 20f;
        [SerializeField, Min(0.01f)] private float range = 100f;
        [SerializeField, Min(0.1f), Tooltip("无模型射击与网络校验使用的抵肩至枪口距离（米）。")]
        private float shoulderToMuzzle = 0.9f;
        [SerializeField, Min(0f)] private float spreadAngle;
        [SerializeField, Min(0f)] private float recoilPitch = 1f;
        [SerializeField, Min(0f)] private float recoilYaw;
        [SerializeField, Range(0f, 1f)] private float reloadCommitFraction = 0.6f;
        [SerializeField, Range(0f, 1f)] private float chamberFraction = 0.9f;

        public WeaponDefinitionFragment() : base(FragmentTags.WeaponDefinition) { }

        public WeaponFireMode FireMode => fireMode;
        public float ShotInterval => shotInterval;
        public float ShotDuration => shotDuration;
        public float FadeOutDuration => fadeOutDuration;
        public float ReloadDuration => reloadDuration;
        public BackpackTag AmmoType => ammoType;
        public BackpackTag MagazineType => magazineType;
        public float MaxDurability => maxDurability;
        public float DurabilityPerShot => durabilityPerShot;
        public float BaseDamage => baseDamage;
        public float Range => range;
        public float ShoulderToMuzzle => shoulderToMuzzle;
        public float SpreadAngle => spreadAngle;
        public float RecoilPitch => recoilPitch;
        public float RecoilYaw => recoilYaw;
        public float ReloadCommitFraction => reloadCommitFraction;
        public float ChamberFraction => chamberFraction;

        // 所有武器参数均为值类型，复制后由清单统一校验。
        public override ItemFragment DeepCopy() => (WeaponDefinitionFragment)MemberwiseClone();

        /// <summary>供装备程序集在绑定运行时物品时验证定义。</summary>
        public void Validate() => ValidateConfiguration(nameof(WeaponDefinitionFragment));

        internal override void ValidateConfiguration(string path)
        {
            ValidateExpectedTag(FragmentTags.WeaponDefinition, path);
            if (fireMode != WeaponFireMode.Automatic && fireMode != WeaponFireMode.SemiAutomatic)
                throw new InvalidOperationException($"{path}.FireMode 无效。");
            ValidateDuration(shotInterval, 0.01f, path + ".ShotInterval");
            ValidateDuration(shotDuration, 0.01f, path + ".ShotDuration");
            ValidateDuration(fadeOutDuration, 0f, path + ".FadeOutDuration");
            ValidateDuration(reloadDuration, 0.01f, path + ".ReloadDuration");
            WeaponDefinitionValidation.Tag(ammoType, true, path + ".AmmoType");
            WeaponDefinitionValidation.Tag(magazineType, true, path + ".MagazineType");
            ValidateDuration(maxDurability, 0.01f, path + ".MaxDurability");
            ValidateDuration(durabilityPerShot, 0f, path + ".DurabilityPerShot");
            ValidateDuration(baseDamage, 0f, path + ".BaseDamage");
            ValidateDuration(range, 0.01f, path + ".Range");
            ValidateDuration(ShoulderToMuzzle, 0.1f, path + ".ShoulderToMuzzle");
            ValidateDuration(spreadAngle, 0f, path + ".SpreadAngle");
            ValidateDuration(recoilPitch, 0f, path + ".RecoilPitch");
            ValidateDuration(recoilYaw, 0f, path + ".RecoilYaw");
            ValidateDuration(reloadCommitFraction, 0f, path + ".ReloadCommitFraction");
            ValidateDuration(chamberFraction, 0f, path + ".ChamberFraction");
            if (reloadCommitFraction > chamberFraction || chamberFraction > 1f || spreadAngle > 90f)
                throw new InvalidOperationException(path + " 的换弹时点顺序或散布角无效。");
        }

        private static void ValidateDuration(float value, float minimum, string path)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < minimum)
                throw new InvalidOperationException($"{path} 必须是大于等于 {minimum} 的有限数。");
        }
    }

    [Serializable]
    public sealed class AmmoDefinitionFragment : InventoryItemFragment
    {
        [SerializeField] private BackpackTag ammoType;
        [SerializeField] private float damageMultiplier = 1f;
        [SerializeField] private int pelletCount = 1;
        [SerializeField] private float spreadMultiplier = 1f;
        public BackpackTag AmmoType => ammoType;
        public float DamageMultiplier => damageMultiplier;
        public int PelletCount => pelletCount;
        public float SpreadMultiplier => spreadMultiplier;
        public AmmoDefinitionFragment() : base(FragmentTags.AmmoDefinition) { }
        public AmmoDefinitionFragment(BackpackTag ammoType, float damageMultiplier = 1f, int pelletCount = 1, float spreadMultiplier = 1f)
            : this() { this.ammoType = ammoType; this.damageMultiplier = damageMultiplier; this.pelletCount = pelletCount; this.spreadMultiplier = spreadMultiplier; ValidateConfiguration(nameof(AmmoDefinitionFragment)); }
        public override ItemFragment DeepCopy() => new AmmoDefinitionFragment(ammoType, damageMultiplier, pelletCount, spreadMultiplier);
        internal override void ValidateConfiguration(string path)
        {
            ValidateExpectedTag(FragmentTags.AmmoDefinition, path);
            WeaponDefinitionValidation.Tag(ammoType, false, path);
            WeaponDefinitionValidation.Number(damageMultiplier, 0f, path);
            WeaponDefinitionValidation.Number(spreadMultiplier, 0f, path);
            if (pelletCount < 1 || pelletCount > 32) throw new InvalidOperationException(path + " 弹丸数须在1..32。");
        }
    }

    [Serializable]
    public sealed class MagazineDefinitionFragment : InventoryItemFragment
    {
        [SerializeField] private BackpackTag magazineType;
        [SerializeField] private BackpackTag ammoType;
        [SerializeField] private int capacity = 30;
        [SerializeField] private BackpackTag initialAmmoType;
        [SerializeField] private int initialRoundCount;
        public BackpackTag MagazineType => magazineType;
        public BackpackTag AmmoType => ammoType;
        public int Capacity => capacity;
        public BackpackTag InitialAmmoType => initialAmmoType;
        public int InitialRoundCount => initialRoundCount;
        public MagazineDefinitionFragment() : base(FragmentTags.MagazineDefinition) { }
        public MagazineDefinitionFragment(BackpackTag magazineType, BackpackTag ammoType, int capacity,
            BackpackTag initialAmmoType = default, int initialRoundCount = 0) : this()
        { this.magazineType = magazineType; this.ammoType = ammoType; this.capacity = capacity; this.initialAmmoType = initialAmmoType; this.initialRoundCount = initialRoundCount; ValidateConfiguration(nameof(MagazineDefinitionFragment)); }
        public override ItemFragment DeepCopy() => new MagazineDefinitionFragment(magazineType, ammoType, capacity, initialAmmoType, initialRoundCount);
        internal override void ValidateConfiguration(string path)
        {
            ValidateExpectedTag(FragmentTags.MagazineDefinition, path);
            WeaponDefinitionValidation.Tag(magazineType, false, path);
            WeaponDefinitionValidation.Tag(ammoType, false, path);
            WeaponDefinitionValidation.Tag(initialAmmoType, initialRoundCount == 0, path);
            if (capacity < 1 || capacity > MagazineStateSnapshot.MaxRounds || initialRoundCount < 0 || initialRoundCount > capacity)
                throw new InvalidOperationException($"{path} 容量/初始弹数非法（容量1..{MagazineStateSnapshot.MaxRounds}）。");
        }
    }

    [Serializable]
    public sealed class AttachmentDefinitionFragment : InventoryItemFragment
    {
        [SerializeField] private float damageMultiplier = 1f;
        [SerializeField] private float spreadMultiplier = 1f;
        [SerializeField] private float recoilMultiplier = 1f;
        [SerializeField] private float shotIntervalMultiplier = 1f;
        [SerializeField] private ItemModel attachmentModel;
        [SerializeField, Min(0f)] private float muzzleExtension;
        public float MuzzleExtension => muzzleExtension;
        public float DamageMultiplier => damageMultiplier;
        public float SpreadMultiplier => spreadMultiplier;
        public float RecoilMultiplier => recoilMultiplier;
        public float ShotIntervalMultiplier => shotIntervalMultiplier;
        public ItemModel Model => attachmentModel;
        public AttachmentDefinitionFragment() : base(FragmentTags.AttachmentDefinition) { }

        // 片段仅含值和不可变的资源路径，装配关系由父物品的槽位表管理。
        public override ItemFragment DeepCopy() => (AttachmentDefinitionFragment)MemberwiseClone();

        internal override void ValidateConfiguration(string path)
        {
            ValidateExpectedTag(FragmentTags.AttachmentDefinition, path);
            WeaponDefinitionValidation.Number(damageMultiplier, 0f, path);
            WeaponDefinitionValidation.Number(spreadMultiplier, 0f, path);
            WeaponDefinitionValidation.Number(recoilMultiplier, 0f, path);
            WeaponDefinitionValidation.Number(shotIntervalMultiplier, 0.01f, path);
            WeaponDefinitionValidation.Number(muzzleExtension, 0f, path);
        }
    }
}
