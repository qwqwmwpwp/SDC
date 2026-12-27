using System;
using System.Collections.Generic;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    public enum DropAction { Move, Swap, Store, Withdraw, PickUp, Discard, DropContainer }

    // 意图包含预览时实际使用的端点、版本和交换对象。提交时不自动改投新目标。
    public readonly struct LoadoutDropPlan
    {
        public readonly LoadoutDropIntent Intent;
        public readonly DropAction Action;
        public readonly LoadoutFailure Failure;
        public bool Allowed => Failure.Code == LoadoutResultCode.Success;

        internal LoadoutDropPlan(LoadoutFailure failure, DropAction action = default, LoadoutDropIntent intent = default)
        {
            Failure = failure;
            Action = action;
            Intent = intent;
        }
    }

    // 同一会话只保留当前端点的只读快照，视图的层级、隐藏和重排不参与选位。
    public sealed class LoadoutWindowSession
    {
        private static readonly LoadoutSlotId[] QuickStorage =
            { LoadoutSlotId.Backpack, LoadoutSlotId.ChestRig, LoadoutSlotId.Pocket };
        private readonly Dictionary<LoadoutSlotId, ContainerDisplaySnapshot> bodies = new();
        private readonly Dictionary<LoadoutSlotId, ContainerDisplaySnapshot> grids = new();
        private IReadOnlyList<LootSectionSnapshot> external = Array.Empty<LootSectionSnapshot>();

        public string Id { get; } = Guid.NewGuid().ToString("N");
        public bool IsActive { get; private set; } = true;
        internal LoadoutWindowSession() { }

        // 本体和内格会分别更新；右栏一旦翻页就整体替换。关闭会话会释放所有快照引用。
        internal void Apply(LoadoutWindowState update)
        {
            if (update.Slots != null)
                foreach (var slot in update.Slots)
                {
                    if (slot.Item != null) bodies[slot.SlotId] = slot.Item;
                    if (slot.Storage != null) grids[slot.SlotId] = slot.Storage;
                }
            if (!update.HasLoot) external = Array.Empty<LootSectionSnapshot>();
            else if (update.Loot != null) external = update.Loot;
        }

        internal void Close()
        {
            IsActive = false;
            bodies.Clear();
            grids.Clear();
            external = Array.Empty<LootSectionSnapshot>();
        }

        private bool Locate(ContainerDisplaySnapshot snapshot, out bool outside)
        {
            outside = false;
            if (!IsActive || snapshot?.IsReady != true) return false;
            foreach (var current in (snapshot.IsSlot ? bodies : grids).Values)
                if (snapshot.HasSameState(current)) return true;
            outside = true;
            foreach (var section in external)
                if (snapshot.HasSameState(snapshot.IsSlot ? section.Body : section.Grid)) return true;
            return false;
        }

        private static LoadoutDropPlan Reject(LoadoutResultCode code, string reason) =>
            new LoadoutDropPlan(new LoadoutFailure(code, reason));

        public LoadoutDropPlan Preview(int requestId, ContainerDisplaySnapshot source, ItemDisplaySnapshot item,
            ContainerDisplaySnapshot target, Vector2Int origin)
        {
            if (!Locate(source, out bool fromOutside) || !Locate(target, out bool toOutside))
                return Reject(LoadoutResultCode.RevisionConflict, "库存已更新，请重新选择。");

            // 地面主格只标记整包落点，本体与内格由事务一并交接，不与已有散物交换。
            bool dropContainer = item.IsContainer && target.IsGroundGrid;
            ItemDisplaySnapshot previous = null;
            if (!dropContainer)
                foreach (var candidate in target.Items)
                {
                    if (ReferenceEquals(source.EventSource, target.EventSource) && candidate.Id == item.Id) continue;
                    if (!target.IsSlot && !LoadoutOperations.Overlap(origin, item.Size, candidate.Origin, candidate.Size)) continue;
                    previous = candidate;
                    break;
                }
            DropAction action;
            if (dropContainer) action = DropAction.DropContainer;
            else if (previous != null) action = DropAction.Swap;
            else if (fromOutside == toOutside) action = DropAction.Move;
            else if (toOutside) action = target.Rules.IsWarehouse ? DropAction.Store : DropAction.Discard;
            else action = source.Rules.IsWarehouse ? DropAction.Withdraw : DropAction.PickUp;
            var intent = new LoadoutDropIntent(requestId, source.Id, target.Id, item.Id, previous?.Id,
                item.Origin, origin, previous?.Origin ?? Vector2Int.zero, source.Revision, target.Revision, item.Rotated);
            if (!LoadoutOperations.TryEvaluateDetailed(source.Rules, target.Rules, intent, out var failure))
                return new LoadoutDropPlan(failure, action);
            return new LoadoutDropPlan(new LoadoutFailure(LoadoutResultCode.Success, null), action, intent);
        }

        public LoadoutDropPlan QuickTransfer(int requestId, ContainerDisplaySnapshot source, ItemDisplaySnapshot item,
            bool allowEquipment)
        {
            if (!Locate(source, out bool fromOutside))
                return Reject(LoadoutResultCode.RevisionConflict, "库存已更新，请重新选择。");

            if (!fromOutside)
            {
                // 只允许快捷入库，战场丢弃必须由玩家明确指定地面。
                foreach (var section in external)
                {
                    if (!section.Grid.Rules.IsWarehouse) continue;
                    if (!LoadoutOperations.CanEnterWarehouse(source.Rules, item.Id, out var failure))
                        return new LoadoutDropPlan(failure);
                    return FindSpace(section.Grid) ?? Reject(LoadoutResultCode.CapacityExceeded, "本页仓库没有足够的连续空格");
                }
                return Reject(LoadoutResultCode.AccessDenied, "快捷拾取仅用于地面和战利品");
            }

            LoadoutDropPlan? rejection = null;
            foreach (var id in QuickStorage)
            {
                if (!grids.TryGetValue(id, out var grid) || FindSpace(grid) is not { } plan) continue;
                if (plan.Allowed) return plan;
                if (plan.Failure.Code != LoadoutResultCode.RuleRejected) rejection = plan;
            }

            // 保险箱内格只接受手动放置。背包等容器本体只能进入兼容的空装备槽。
            foreach (var id in LoadoutSlots.All)
            {
                if (!allowEquipment && !id.HasStorage()) continue;
                if (!bodies.TryGetValue(id, out var slot) || !slot.IsReady || slot.Items.Count != 0) continue;
                var plan = Preview(requestId, source, item, slot, Vector2Int.zero);
                if (plan.Allowed) return plan;
                if (plan.Failure.Code != LoadoutResultCode.RuleRejected) rejection = plan;
            }
            return rejection ?? Reject(LoadoutResultCode.CapacityExceeded,
                item.IsContainer ? "没有对应的空容器槽" : "随身空间不足，请整理或手动放置");

            LoadoutDropPlan? FindSpace(ContainerDisplaySnapshot target)
            {
                if (!target.IsReady || target.WithdrawalOnly || target.RejectContainers && item.IsContainer ||
                    !target.TryGetGrid(out var grid, out _)) return null;
                // 先选真正的空位，再复用拖放完整校验；身份、标签和权限错误与位置无关。
                foreach (var (origin, turned) in grid.FindSpace(item.Size, allowRotation: true, preferOrientation: true))
                    return Preview(requestId, source, item.WithRotation(item.Rotated ^ turned), target, origin);
                return null;
            }
        }
    }
}
