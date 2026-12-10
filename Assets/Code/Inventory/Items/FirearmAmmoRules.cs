using System;
using System.Collections.Generic;
using RPG4.Backpack.Core;

namespace RPG4.Backpack.Items
{
    // 统一枪械、弹匣、装配和读档使用的只读弹药判定。
    public static class FirearmAmmoRules
    {
        // 解析具体弹种并核对弹药定义和兼容类型。
        internal static bool AcceptsAmmo(BackpackTag expected, BackpackTag itemType, ItemManifestCatalog catalog)
        {
            if (itemType.IsEmpty || catalog == null || !catalog.TryGet(itemType, out ItemManifest manifest)) return false;
            AmmoDefinitionFragment ammo = manifest.GetFragment<AmmoDefinitionFragment>();
            if (ammo == null || !ammo.AmmoType.MatchesTagExact(expected)) return false;
            try { ammo.ValidateConfiguration(nameof(AmmoDefinitionFragment)); }
            catch (InvalidOperationException) { return false; }
            return true;
        }

        // 核对容量和弹序中的每一发，供弹匣恢复与装配共用。
        internal static bool AcceptsRounds(MagazineItemState magazine, IReadOnlyList<BackpackTag> rounds, ItemManifestCatalog catalog)
        {
            if (rounds == null || rounds.Count > magazine.Capacity) return false;
            foreach (BackpackTag round in rounds)
                if (!AcceptsAmmo(magazine.Definition.AmmoType, round, catalog)) return false;
            return true;
        }

        // 安装弹匣时同时检查弹匣型号、弹药类型和实际内容。
        internal static bool AcceptsMagazine(WeaponDefinitionFragment weapon, MagazineItemState magazine, ItemManifestCatalog catalog)
        {
            return magazine != null && magazine.Definition.MagazineType.MatchesTagExact(weapon.MagazineType)
                && magazine.Definition.AmmoType.MatchesTagExact(weapon.AmmoType)
                && AcceptsRounds(magazine, magazine.Rounds, catalog);
        }

        // 检查下一发与空膛是否满足上膛条件。
        public static bool CanChamber(WeaponItemState weapon, ItemManifestCatalog catalog)
        {
            MagazineItemState magazine = weapon.Magazine?.MagazineState;
            return weapon.ChamberAmmo.IsEmpty && magazine != null && magazine.RoundCount > 0
                && AcceptsAmmo(weapon.Definition.AmmoType, magazine.Rounds[0], catalog);
        }

        // 预检和事务提交都从膛内弹与当前配件计算本发参数。
        internal static bool TryGetShotParameters(RuntimeItem item, ItemManifestCatalog catalog, out WeaponCombatParameters parameters)
        {
            parameters = default;
            WeaponItemState weapon = item?.WeaponState;
            return weapon != null && weapon.Durability > 0f && weapon.Durability >= weapon.Definition.DurabilityPerShot
                && weapon.ShotSequence < ulong.MaxValue && AcceptsAmmo(weapon.Definition.AmmoType, weapon.ChamberAmmo, catalog)
                && WeaponParameterCalculator.TryCalculate(item, catalog, weapon.ChamberAmmo, out parameters);
        }
    }

    // 保存一次库存扣弹所对应的弹种、参数与序号，供动作和表现使用。
    public readonly struct ConsumedRound
    {
        public readonly BackpackTag AmmoItemType;
        public readonly ulong Sequence;
        public readonly WeaponCombatParameters Parameters;
        public readonly float Range, RecoilPitch, RecoilYaw, ShotDuration;

        // 在供下一发之前固定当前工作副本的射击参数。
        internal ConsumedRound(WeaponItemState weapon, WeaponCombatParameters parameters)
        {
            AmmoItemType = weapon.ChamberAmmo;
            Sequence = weapon.ShotSequence + 1;
            Parameters = parameters;
            Range = weapon.Definition.Range;
            RecoilPitch = weapon.Definition.RecoilPitch * parameters.Recoil;
            RecoilYaw = weapon.Definition.RecoilYaw * parameters.Recoil;
            ShotDuration = weapon.Definition.ShotDuration;
        }
    }
}
