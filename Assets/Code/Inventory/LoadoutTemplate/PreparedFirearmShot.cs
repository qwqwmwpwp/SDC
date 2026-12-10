using System.Collections.Generic;
using RPG4.Backpack.Core;
using RPG4.Backpack.Items;

namespace RPG4.LoadoutTemplate
{
    // 固定一发的消耗、预期版本和变更记录，准备阶段不修改实时库存。
    internal readonly struct PreparedFirearmShot
    {
        private readonly LoadoutSlotEndpoint slot;
        private readonly RuntimeItem weapon, magazine;
        private readonly int slotRevision, weaponRevision, magazineRevision;
        private readonly float durability, remainingDurability;
        private readonly BackpackTag nextChamber;
        private readonly bool feedsRound;
        internal readonly ConsumedRound Round;
        internal readonly LoadoutEndpointChange Change;

        // 捕获所有提交前需要复核的值，并在写入前生成端点变更详情。
        private PreparedFirearmShot(LoadoutSlotEndpoint slot, WeaponCombatParameters parameters)
        {
            this.slot = slot;
            weapon = slot.Item.RuntimeItem;
            var state = weapon.WeaponState;
            magazine = state.Magazine;
            slotRevision = slot.Revision;
            weaponRevision = weapon.Revision;
            magazineRevision = magazine?.Revision ?? 0;
            durability = state.Durability;
            remainingDurability = durability - state.Definition.DurabilityPerShot;
            Round = new ConsumedRound(state, parameters);
            var rounds = magazine?.MagazineState;
            feedsRound = rounds != null && rounds.RoundCount > 0;
            nextChamber = feedsRound ? rounds.Rounds[0] : default;
            Change = new LoadoutEndpointChange(slot.Id, slotRevision, slotRevision + 1,
                CaptureIds(slot.Item));
        }

        // 沿用装备提交记录的编号顺序，包括装配节点和随身储物内容。
        private static IEnumerable<string> CaptureIds(ItemDisplayData item)
        {
            if (item.Storage != null)
            {
                // 带储物的特殊武器沿用快照的环检测和去重；普通枪只读取装配编号。
                var snapshot = LoadoutRuleItem.Capture(item, new HashSet<BackpackContainerData>());
                if (!snapshot.StorageValid || !snapshot.RuntimeValid)
                    throw new System.InvalidOperationException("武器的储物或装配状态无效。");
                var ids = new List<string>();
                PreparedLoadoutOperation.AddItemIds(new[] { snapshot }, new HashSet<string>(), ids);
                foreach (var id in ids) yield return id;
                yield break;
            }
            yield return item.Id;
            foreach (RuntimeItem child in ItemAssemblyTraversal.Enumerate(item.RuntimeItem, false))
            {
                if (!child.ItemId.IsValid) throw new System.InvalidOperationException("配件缺少运行标识。");
                yield return "runtime/" + child.ItemId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        // 确认手持身份、预占、耐久、膛弹和实际供弹状态均有效。
        internal static bool TryPrepare(LoadoutSlotEndpoint slot, ItemId id, ItemManifestCatalog catalog,
            out PreparedFirearmShot shot, out string error)
        {
            shot = default;
            RuntimeItem weapon = slot?.Item?.RuntimeItem;
            if (!id.IsValid || weapon == null || weapon.ParentItem != null || weapon.ItemId != id ||
                !slot.IsAvailable || slot.Revision == int.MaxValue)
            { error = "手持武器或槽位版本不可用。"; return false; }
            if (catalog == null || !catalog.TryGet(weapon.ItemType, out _) || slot.Rule == null)
            { error = "手持武器缺少清单或装备槽规则。"; return false; }
            if (!slot.Rule.Accepts(slot.Item, out error)) return false;
            if (LoadoutRuntimeItems.IsReserved(weapon) ||
                !FirearmAmmoRules.TryGetShotParameters(weapon, catalog, out WeaponCombatParameters parameters))
            { error = "武器被占用、损坏或没有可用弹药。"; return false; }
            var state = weapon.WeaponState;
            var magazine = state.Magazine?.MagazineState;
            if (magazine?.RoundCount > 0 && !FirearmAmmoRules.AcceptsAmmo(state.Definition.AmmoType, magazine.Rounds[0], catalog))
            { error = "下一发弹药与武器不兼容。"; return false; }
            shot = new PreparedFirearmShot(slot, parameters);
            error = null;
            return true;
        }

        // 最后一次复核来源；成功后到完成写入之间没有用户回调。
        internal bool Matches(LoadoutSlotEndpoint current)
        {
            if (current != slot || !slot.IsAvailable || slot.Revision != slotRevision ||
                slot.Item?.RuntimeItem != weapon || weapon.Revision != weaponRevision ||
                LoadoutRuntimeItems.IsReserved(weapon)) return false;
            var state = weapon.WeaponState;
            return state.Magazine == magazine && (magazine?.Revision ?? 0) == magazineRevision &&
                state.Durability == durability && state.ChamberAmmo.Equals(Round.AmmoItemType) &&
                state.ShotSequence == Round.Sequence - 1;
        }

        // 静默写入弹匣、枪械和槽位版本，协调器在完整提交后发布通知。
        internal void Apply()
        {
            if (feedsRound) magazine.MagazineState.RemoveFirst();
            weapon.WeaponState.ApplyRuntime(remainingDurability, nextChamber, Round.Sequence);
            slot.AdvanceShotRevision();
        }
    }
}
