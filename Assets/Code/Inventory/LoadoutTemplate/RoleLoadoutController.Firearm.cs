using System;
using RPG4.Backpack.Core;
using RPG4.Backpack.Items;

namespace RPG4.LoadoutTemplate
{
    // 解析实际手持武器，并在其装备槽内提交扣弹和上膛。
    public sealed partial class RoleLoadoutController
    {
        // 读取当前实际手持的条目，包括所选槽为空时的回退武器。
        public ItemDisplayData CurrentWeaponEntry() => CurrentWeaponEndpoint()?.Item;

        // 同时返回实际手持条目及其所在槽，供界面正确显示空槽回退结果。
        public ItemDisplayData CurrentWeaponEntry(out LoadoutSlotId actualSlot) => CurrentWeaponEndpoint(out actualSlot)?.Item;

        // 为只需要读写装备端点的调用方沿用同一次选择规则。
        private LoadoutSlotEndpoint CurrentWeaponEndpoint() => CurrentWeaponEndpoint(out _);

        // 沿选择与回退顺序解析唯一装备端点，读状态与写入事务共用同一规则。
        private LoadoutSlotEndpoint CurrentWeaponEndpoint(out LoadoutSlotId actualSlot)
        {
            actualSlot = SelectedWeaponSlot;
            LoadoutSlotEndpoint selected = ReadWeapon(actualSlot);
            if (selected != null) return selected;
            foreach (LoadoutSlotId slot in WeaponFallbackOrder)
            {
                if (slot == SelectedWeaponSlot) continue;
                LoadoutSlotEndpoint fallback = ReadWeapon(slot);
                if (fallback != null)
                {
                    actualSlot = slot;
                    return fallback;
                }
            }
            return null;
        }

        private static readonly LoadoutSlotId[] WeaponFallbackOrder = { LoadoutSlotId.PrimaryWeapon1,
            LoadoutSlotId.PrimaryWeapon2, LoadoutSlotId.SecondaryWeapon, LoadoutSlotId.MeleeWeapon };

        // 只接受有手持行为的装备端点，不制作容器快照。
        private LoadoutSlotEndpoint ReadWeapon(LoadoutSlotId slot)
        {
            var endpoint = GetSlot(slot) as LoadoutSlotEndpoint;
            EquipmentFragment equipment = endpoint?.Item?.RuntimeItem?.GetFragment<EquipmentFragment>();
            return equipment != null && equipment.HeldWeaponKind != HeldWeaponKind.None ? endpoint : null;
        }

        // 只读查询当前持有物品是否可用，沿用提交时的弹药与参数规则。
        public bool CanFire(ItemId id)
        {
            RuntimeItem item = CurrentWeaponEntry()?.RuntimeItem;
            return item != null && item.ItemId == id && !LoadoutRuntimeItems.IsReserved(item)
                && FirearmAmmoRules.TryGetShotParameters(item, manifestCatalog, out _);
        }

        // 用同一角色事务提交单发差量，成功后返回扣弹前固定的弹种与参数。
        public bool TryConsumeShot(ItemId weaponId, out ConsumedRound round, out string error)
        {
            round = default;
            if (!CanStartRuntime(out error)) return false;
            var coordinator = CommitCoordinator;
            if (!coordinator.TryEnter(out IDisposable transaction, out LoadoutFailure failure))
                return Fail(failure.Reason, out error);
            using (transaction)
            {
                var before = CaptureStateVersion();
                PreparedFirearmShot shot;
                using (LoadoutProfiler.Prepare.Auto())
                {
                    try
                    {
                        if (!PreparedFirearmShot.TryPrepare(CurrentWeaponEndpoint(), weaponId, manifestCatalog, out shot, out error))
                            return false;
                    }
                    catch (Exception invalid) { return Fail(invalid.Message, out error); }
                }
                var key = CreateOperationKey(LoadoutOperationChannel.FirearmShot);
                if (!coordinator.TryCommitShot(shot, CurrentWeaponEndpoint(), key, before, out failure))
                    return Fail(failure.Reason, out error);
                round = shot.Round;
                coordinator.Flush();
                return true;
            }
        }

        // 将当前武器弹匣中的首发送入空膛，事务失败时丢弃全部变更。
        public bool TryChamberRound(ItemId weaponId, out string error) => ExecuteRuntime(work =>
        {
            RuntimeItem weapon = work.Find(weaponId);
            WeaponItemState state = weapon?.WeaponState;
            if (state == null || LoadoutRuntimeItems.IsReserved(weapon) || !FirearmAmmoRules.CanChamber(state, manifestCatalog))
                return "武器不可用、已上膛或弹匣没有兼容弹药。";
            BackpackTag next = state.Magazine.MagazineState.RemoveFirst();
            state.ApplyRuntime(state.Durability, next, state.ShotSequence);
            return null;
        }, out _, out error, equippedWeapon: weaponId);
    }
}
