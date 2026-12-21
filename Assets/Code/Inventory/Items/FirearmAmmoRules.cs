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
            bool ready = TryPreviewShot(item, catalog, 0, out ConsumedRound round);
            parameters = round.Parameters;
            return ready;
        }

        // 跳过尚未收到主机回执的射击，按供弹顺序预读下一发。不会改动枪膛、弹匣或物品版本。
        public static bool TryPreviewShot(RuntimeItem item, ItemManifestCatalog catalog, int pending, out ConsumedRound round)
        {
            round = default;
            WeaponItemState weapon = item?.WeaponState;
            if (weapon == null || pending < 0 || weapon.ChamberAmmo.IsEmpty ||
                weapon.ShotSequence >= ulong.MaxValue - (ulong)pending) return false;
            var magazine = weapon.Magazine?.MagazineState;
            if (pending > (magazine?.RoundCount ?? 0)) return false;
            BackpackTag ammo = pending == 0 ? weapon.ChamberAmmo : magazine.Rounds[pending - 1];
            var definition = weapon.Definition;
            float durability = weapon.Durability;
            // 与逐发扣减采用相同的浮点舍入，避免耐久临界值多预测一发。
            for (int i = 0; i < pending; i++) durability -= definition.DurabilityPerShot;
            if (!(durability > 0f && durability >= definition.DurabilityPerShot) ||
                !AcceptsAmmo(definition.AmmoType, ammo, catalog) ||
                !WeaponParameterCalculator.TryCalculate(item, catalog, ammo, out var parameters)) return false;
            round = new ConsumedRound(weapon, parameters, ammo, weapon.ShotSequence + (ulong)pending + 1);
            return true;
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
            : this(weapon, parameters, weapon.ChamberAmmo, weapon.ShotSequence + 1) { }

        internal ConsumedRound(WeaponItemState weapon, WeaponCombatParameters parameters, BackpackTag ammo, ulong sequence)
        {
            AmmoItemType = ammo;
            Sequence = sequence;
            Parameters = parameters;
            Range = weapon.Definition.Range;
            RecoilPitch = weapon.Definition.RecoilPitch * parameters.Recoil;
            RecoilYaw = weapon.Definition.RecoilYaw * parameters.Recoil;
            ShotDuration = weapon.Definition.ShotDuration;
        }
    }
}
