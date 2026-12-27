using System;
using System.Collections.Generic;
using RPG4.Backpack.Core;
using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 维护本角色可选武器槽位与运行物品的库存事务。
    public sealed partial class RoleInventory
    {
        private readonly Dictionary<ItemId, ulong> consumableReservations = new();

        public bool TryGetCurrentWeapon(out RuntimeItem item, out ItemManifestCatalog catalog)
        {
            catalog = ManifestCatalog;
            item = CurrentWeaponEntry()?.RuntimeItem;
            return item != null;
        }
        // 按既有槽位顺序逐个读取根物品，允许查询者找到候选后立即停止。
        public IEnumerable<RuntimeItem> EnumerateOwnedRootItems()
        {
            foreach (var (display, _, _) in ReadEntries())
                if (display.RuntimeItem != null && display.RuntimeItem.ParentItem == null)
                    yield return display.RuntimeItem;
        }
        // 直接读取本体和内部物品，保持槽位编号及储物区的原有枚举顺序。
        internal IEnumerable<(InventoryEntry item, LoadoutSlotId slot, IRoleDisplayEndpoint endpoint)> ReadEntries()
        {
            foreach (LoadoutSlotId slot in LoadoutSlots.All)
            {
                var body = GetRoleSlot(slot);
                var item = body?.Item;
                if (item == null) continue;
                yield return (item, slot, body);
                if (item.Storage == null) continue;
                foreach (var stored in item.Storage.Items) yield return (stored, slot, body.Storage);
            }
        }
        public bool TrySelectWeapon(LoadoutSlotId slot, out string error)
        {
            if (!slot.Layout().IsWeapon) return Fail("不是持握武器槽。", out error);
            if (!IsAuthority)
            {
                error = null;
                if (!initialized || !IsActive || selectionRequests == null)
                    return Fail("当前不能切换武器。", out error);
                // 待决时再选原槽是一次有效的改选。空槽按选择本身判断，不用回退后的实际持枪槽。
                if (!SelectionPending && slot == selectedWeaponSlot) return true;
                return selectionRequests.RequestSelection(slot) || Fail("当前不能切换武器。", out error);
            }
            if (!CanStartRuntime(out error)) return false;
            if (slot == selectedWeaponSlot) return true;
            if (!CommitCoordinator.TryEnter(out IDisposable transaction, out LoadoutFailure failure))
                return Fail(failure.Reason, out error);
            using (transaction)
            {
                LoadoutStateVersion before = CaptureStateVersion();
                var prepared = new PreparedLoadoutOperation(selectedWeaponChanged: true);
                if (!CommitCoordinator.TryCommit(prepared, LoadoutOperationChannel.Runtime, before,
                    null, out LoadoutCommitRecord commit, out failure, completeModel: () => selectedWeaponSlot = slot))
                    return Fail(failure.Reason, out error);
                PublishRuntimeTransaction(commit, null);
                error = null;
                return true;
            }
        }
        private bool CanStartRuntime(out string error)
        {
            if (!IsAuthority || CommitCoordinator.IsExecuting || !IsActive) return Fail("角色权威当前不可修改库存。", out error);
            return EnsureInitialized(out error);
        }
        // 编号仅在本份库存中有意义。大厅原件和联机副本即使同号也不能互相预占。
        internal bool IsReserved(RuntimeItem item)
        {
            if (item == null || consumableReservations.Count == 0) return false;
            foreach (var node in ItemAssemblyTraversal.Enumerate(item))
                if (consumableReservations.ContainsKey(node.ItemId)) return true;
            return false;
        }

        public bool TryReserveConsumable(ItemId id, ulong actionId, out RuntimeItem item, out string error)
        {
            item = null;
            if (!CanStartRuntime(out error)) return false;
            if (id.IsValid && actionId != 0 && !consumableReservations.ContainsKey(id))
                foreach (var root in EnumerateOwnedRootItems())
                    if (root.ItemId == id) { item = root; break; }
            if (item == null || !item.IsConsumable || item.GetFragment<ConsumableUseDefinitionFragment>() == null)
            { item = null; return Fail("消耗品不存在、不可使用或已被动作占用。", out error); }
            consumableReservations.Add(id, actionId);
            RulesChanged?.Invoke();
            return true;
        }
        public bool ReleaseConsumableReservation(ItemId id, ulong actionId)
        {
            if (!IsAuthority || CommitCoordinator.IsExecuting || !consumableReservations.TryGetValue(id, out ulong active) || active != actionId) return false;
            consumableReservations.Remove(id);
            RulesChanged?.Invoke();
            return true;
        }
        public bool TryConsumeReserved(ItemId id, ulong actionId, out string error)
        {
            if (!consumableReservations.TryGetValue(id, out ulong active) || active != actionId)
                return Fail("动作没有持有消耗品预占。", out error);
            return ExecuteRuntime(work =>
            {
                var item = work.FindRoot(id, out var position);
                if (item == null || !item.IsConsumable) return "消耗品已不在角色库存。";
                work.Deduct(position, 1);
                return null;
            }, out error, consumed: id);
        }
        public bool TryLoadMagazine(ItemId magazineId, ItemId ammoId, int count, out string error) => LoadMagazine(magazineId, ammoId, count, false, out error);
        public bool CanLoadMagazine(ItemId magazineId, ItemId ammoId, int count, out string error) => LoadMagazine(magazineId, ammoId, count, true, out error);
        // 在同一事务中向弹匣追加兼容弹药并扣除松散弹药堆叠。
        private bool LoadMagazine(ItemId magazineId, ItemId ammoId, int count, bool preview,
            out string error) => ExecuteRuntime(work =>
        {
            var magazine = work.Find(magazineId);
            var ammo = work.FindRoot(ammoId, out var position);
            if (magazine?.MagazineState == null || ammo == null || magazineId == ammoId
                || ammo.WeaponState != null || ammo.MagazineState != null || ammo.GetFragment<AttachmentDefinitionFragment>() != null
                || count < 1 || count > ammo.StackCount || count > magazine.MagazineState.Capacity - magazine.MagazineState.RoundCount
                || !FirearmAmmoRules.AcceptsAmmo(magazine.MagazineState.Definition.AmmoType, ammo.ItemType, ManifestCatalog)
                || IsReserved(magazine) || IsReserved(ammo)) return "弹匣或弹药不兼容、数量不足或物品被占用。";
            magazine.MagazineState.AddRounds(ammo.ItemType, count);
            work.Deduct(position, count);
            return null;
        }, out error, preview);

        public bool TryExchangeWeaponMagazine(ItemId weaponId, ItemId magazineId, out string error) => ExchangeChild(weaponId, ItemAssemblySlots.Magazine, magazineId, false, out error);
        public bool CanExchangeWeaponMagazine(ItemId weaponId, ItemId magazineId, out string error) => ExchangeChild(weaponId, ItemAssemblySlots.Magazine, magazineId, true, out error);
        private bool ExchangeChild(ItemId parentId, string slotId, ItemId incomingId, bool preview,
            out string error) => ExecuteRuntime(work =>
        {
            var parent = work.Find(parentId);
            var incoming = work.FindRoot(incomingId, out var position);
            if (parent == null || incomingId.IsValid && incoming == null
                || incoming != null && ReferenceEquals(parent, incoming) || IsReserved(parent)
                || IsReserved(incoming)) return "装配物品无效或正被使用。";
            RuntimeItem previous = parent.Assembly.GetChild(slotId);
            if (parent.Assembly.GetSlot(slotId) == null || incoming == null && previous == null
                || incoming != null && !parent.Assembly.CanAccept(slotId, incoming, ManifestCatalog)) return "该装配槽不接受候选物品。";
            var origin = incoming == null ? Vector2Int.zero : work.TakeAt(position);
            parent.Assembly.SetChild(slotId, null);
            if (incoming != null) parent.Assembly.SetChild(slotId, incoming);
            if (!ItemAssemblyRules.TryValidateConflicts(new List<RuntimeItem>(ItemAssemblyTraversal.Enumerate(FindRoot(parent))), out _, out _, out string failure)) return failure;
            if (previous != null && !work.TryPlace(previous, position.endpoint, origin, out _, out failure)) return failure;
            return null;
        }, out error, preview);
        private static RuntimeItem FindRoot(RuntimeItem item) { while (item.ParentItem != null) item = item.ParentItem; return item; }

        // 将请求范围内的物品副本统一校验、提交并发布变更。
        private bool ExecuteRuntime(Func<InventoryWorkspace, string> mutate,
            out string error, bool preview = false, ItemId consumed = default,
            ItemId? equippedWeapon = null, LootSource[] warehouse = null)
        {
            LoadoutCommitRecord commit = null;
            if (!CanStartRuntime(out error)) return false;
            if (!CommitCoordinator.TryEnter(out IDisposable transaction, out LoadoutFailure failure))
                return Fail(failure.Reason, out error);
            using var transactionScope = transaction;
            try
            {
                LoadoutStateVersion before = CaptureStateVersion();
                PreparedLoadoutOperation prepared;
                using (LoadoutProfiler.Prepare.Auto())
                {
                    var work = new InventoryWorkspace(Catalog);
                    if (equippedWeapon.HasValue)
                    {
                        var slot = CurrentWeaponEndpoint();
                        if (slot == null || slot.Item.RuntimeItem.ItemId != equippedWeapon.Value)
                            return Fail("武器已卸下。", out error);
                        work.AddEquipped(slot, equippedWeapon.Value);
                    }
                    else
                    {
                        foreach (var body in OwnedSlots)
                        {
                            work.Add(body);
                            if (body.Storage?.Container != null) work.Add(body.Storage);
                        }
                    }
                    if (warehouse != null) work.AddWarehouse(warehouse);
                    error = mutate(work);
                    if (error != null || !work.TryPrepare(out error)) return false;
                    prepared = work.Prepared;
                }
                if (preview)
                {
                    if (!CommitCoordinator.ValidateVersion(before, out failure) || !prepared.ValidateDependencies(out failure))
                        return Fail(failure.Reason, out error);
                    return true;
                }
                if (!CommitCoordinator.TryCommit(prepared, LoadoutOperationChannel.Runtime, before, null, out commit, out failure))
                    return Fail(failure.Reason, out error);
                if (consumed.IsValid) consumableReservations.Remove(consumed);
                // 只在整笔事务完成后通知被改写的仓库页。
                PublishRuntimeTransaction(commit, warehouse == null ? null : () =>
                {
                    foreach (var page in warehouse)
                        if (prepared.Writes(page.WarehouseGrid)) page.Publish();
                });
                error = null;
                return true;
            }
            catch (Exception exception)
            {
                error = commit == null ? exception.Message : null;
                return commit != null;
            }
        }
        internal void PublishRuntimeChanged()
        {
            if (Changed != null) foreach (Action listener in Changed.GetInvocationList()) SafeNotify(listener);
        }
        private void SafeNotify(Action notify) { try { notify(); } catch (Exception exception) { Debug.LogException(exception); } }
    }
}
