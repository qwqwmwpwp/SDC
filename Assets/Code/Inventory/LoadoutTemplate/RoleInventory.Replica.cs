using System;
using System.Collections.Generic;
using System.IO;
using RPG4.Backpack.Items;

namespace RPG4.LoadoutTemplate
{
    // 副本的可见范围由角色身份决定，与是否能选槽无关。
    public enum LoadoutAudience : byte { Observer, Owner }

    // 拥有者可以继续改选。等待确认期间不把旧枪交给新的攻击或换弹。
    public interface IWeaponSelection
    {
        LoadoutSlotId? PendingSelection { get; }
        bool RequestSelection(LoadoutSlotId slot);
    }

    public struct LoadoutSlotValue
    {
        public LoadoutSlotId Slot;
        public string Endpoint;
        public int Revision, GridRevision;
        public LoadoutEntryValue Entry;
    }

    public struct LoadoutReplica
    {
        public bool Full, Public;
        public long Revision;
        public LoadoutSlotId Selection;
        public LoadoutOperationChannel Channel;
        public LoadoutSlotValue[] Slots;
    }

    // 扣弹只传已经提交的供弹结果。其余弹种顺序沿用上一版弹匣，缺版时重新取得完整副本。
    public struct LoadoutShotDelta
    {
        public long Revision;
        public int SlotRevision, Rounds;
        public ulong Weapon, Magazine, Sequence;
        public float Durability;
        public string Chamber;
    }

    public sealed partial class RoleInventory
    {
        private LoadoutAudience? replicaAudience;
        private IWeaponSelection selectionRequests;
        private long replicaRevision = -1;
        public long Revision => IsAuthority ? CommitCoordinator.Revision : replicaRevision;
        public LoadoutSlotId? PendingSelection => selectionRequests?.PendingSelection;
        public bool SelectionPending => PendingSelection.HasValue;

        // 本机角色能发出选槽请求，远端角色只需要手持和穿戴外观。
        internal void BindReplica(uint actorId, LoadoutAudience audience, IWeaponSelection requests = null)
        {
            if (initialized || replicaAudience.HasValue) throw new InvalidOperationException("库存身份已绑定。");
            ActorId = actorId;
            replicaAudience = audience;
            selectionRequests = audience == LoadoutAudience.Owner ? requests : null;
        }

        public LoadoutReplica CaptureReplica(LoadoutAudience audience, LoadoutCommitRecord commit = null)
        {
            bool visibleOnly = audience != LoadoutAudience.Owner;
            var values = new List<LoadoutSlotValue>();
            var selection = selectedWeaponSlot;
            if (visibleOnly)
            {
                var weapon = CurrentWeaponEndpoint(out selection);
                if (weapon != null) values.Add(CaptureSlot(weapon, true));
                foreach (var id in Worn)
                {
                    var body = endpoints[id];
                    if (body.Item != null) values.Add(CaptureSlot(body, true));
                }
            }
            else
            {
                foreach (var body in OwnedSlots)
                {
                    if (commit != null && commit.DetailsComplete && !Contains(commit, body.Id, body.Storage?.Container?.Id))
                        continue;
                    values.Add(CaptureSlot(body, false));
                }
            }
            return new LoadoutReplica
            {
                Full = visibleOnly || commit == null || !commit.DetailsComplete,
                Public = visibleOnly, Selection = selection, Revision = CommitCoordinator.Revision,
                Channel = commit?.Channel ?? LoadoutOperationChannel.System, Slots = values.ToArray()
            };
        }

        // 穿戴只公开本体。口袋、保险箱、备用枪以及胸挂和背包内的格子不离开私人通道。
        private static readonly LoadoutSlotId[] Worn = { LoadoutSlotId.Helmet, LoadoutSlotId.BodyArmor,
            LoadoutSlotId.ChestRig, LoadoutSlotId.Backpack };

        public bool AffectsAppearance(LoadoutCommitRecord commit)
        {
            if (AffectsEquippedWeapon(commit)) return true;
            // 整理格子也会留下穿戴本体的依赖记录，只有本体槽版本变化才需要广播。
            foreach (var change in commit.Changes)
            {
                if (change.BeforeRevision == change.AfterRevision) continue;
                foreach (var id in Worn)
                    if (change.EndpointId == endpoints[id].Id) return true;
            }
            return false;
        }

        private static bool Contains(LoadoutCommitRecord commit, string body, string grid)
        {
            foreach (var change in commit.Changes)
                if (change.EndpointId == body || change.EndpointId == grid) return true;
            return false;
        }

        private static LoadoutSlotValue CaptureSlot(LoadoutSlotEndpoint body, bool visibleOnly) => new LoadoutSlotValue
        {
            Slot = body.SlotId, Endpoint = body.Id, Revision = body.Revision,
            GridRevision = visibleOnly ? 0 : body.Storage?.Revision ?? 0,
            Entry = LoadoutEntryValue.Capture(body.Item, visibleOnly)
        };

        // 单批所有物品都能按本地定义还原后才替换端点。整批通知一次，避免换装途中短暂空手。
        public bool ApplyReplica(LoadoutReplica update)
        {
            if (IsAuthority || replicaAudience != (update.Public ? LoadoutAudience.Observer : LoadoutAudience.Owner))
                return false;
            if (update.Revision < replicaRevision || !update.Full && update.Revision == replicaRevision) return true;
            if (!update.Full && (!initialized || update.Revision != replicaRevision + 1)) return false;
            if (update.Full && !update.Public && update.Slots.Length != Setup.Slots.Length)
                throw new InvalidDataException("个人库存快照缺少槽位。");

            var prepared = new List<(LoadoutSetup.Slot config, LoadoutSlotValue value, InventoryEntry item)>(update.Slots.Length);
            int seen = 0;
            foreach (var value in update.Slots)
            {
                var config = Setup.RequireSlot(value.Slot);
                int bit = 1 << (int)value.Slot;
                if ((seen & bit) != 0) throw new InvalidDataException("库存副本含有重复槽位。");
                seen |= bit;
                if (update.Public && value.Slot != update.Selection && Array.IndexOf(Worn, value.Slot) < 0)
                    throw new InvalidDataException("库存槽位配置不一致。");
                // 旁观只接收穿戴外观，容器本体没有内格。私人副本在替换端点前整批检查。
                var item = value.Entry.Restore(Catalog);
                if (!update.Public && item != null && !config.Accepts(item, out var reason))
                    throw new InvalidDataException(reason);
                prepared.Add((config, value, item));
            }
            if (update.Public) endpoints.Clear();
            foreach (var (config, value, item) in prepared)
            {
                if (!endpoints.TryGetValue(config.Id, out var endpoint) || endpoint.Id != value.Endpoint)
                {
                    endpoint = new LoadoutSlotEndpoint(config, value.Endpoint, null, this, update.Public);
                    endpoints[config.Id] = endpoint;
                }
                endpoint.Restore(item, value.Revision, value.GridRevision);
            }
            selectedWeaponSlot = update.Selection;
            initialized = true;
            PublishReplica(update.Revision, update.Channel);
            return true;
        }

        public LoadoutShotDelta CaptureShot()
        {
            var slot = CurrentWeaponEndpoint();
            var weapon = slot.Item.RuntimeItem;
            var state = weapon.WeaponState;
            return new LoadoutShotDelta
            {
                Revision = CommitCoordinator.Revision, SlotRevision = slot.Revision,
                Weapon = weapon.ItemId.Value, Sequence = state.ShotSequence, Durability = state.Durability,
                Chamber = state.ChamberAmmo.Name, Magazine = state.Magazine?.ItemId.Value ?? 0,
                Rounds = state.Magazine?.MagazineState.RoundCount ?? 0
            };
        }

        public bool ApplyShot(LoadoutShotDelta delta)
        {
            if (IsAuthority || replicaAudience != LoadoutAudience.Owner) return false;
            if (delta.Revision <= replicaRevision) return true;
            var slot = CurrentWeaponEndpoint();
            var weapon = slot?.Item?.RuntimeItem;
            var state = weapon?.WeaponState;
            if (state == null || delta.Revision != replicaRevision + 1 || slot.Revision + 1 != delta.SlotRevision
                || weapon.ItemId.Value != delta.Weapon || state.ShotSequence + 1 != delta.Sequence
                || (state.Magazine?.ItemId.Value ?? 0) != delta.Magazine) return false;

            var magazine = state.Magazine?.MagazineState;
            var chamber = new RPG4.Backpack.Core.BackpackTag(delta.Chamber);
            int count = magazine?.RoundCount ?? 0;
            if (delta.Rounds != Math.Max(0, count - 1) ||
                (count > 0 ? !magazine.Rounds[0].Equals(chamber) : !chamber.IsEmpty)) return false;
            if (count > 0) magazine.RemoveFirst();
            state.ApplyRuntime(delta.Durability, chamber, delta.Sequence);
            var change = new LoadoutEndpointChange(slot.Id, slot.Revision, delta.SlotRevision);
            slot.AdvanceShotRevision();
            PublishReplica(delta.Revision, LoadoutOperationChannel.FirearmShot, change);
            return true;
        }

        // 副本不执行库存事务，沿用原有提交事件让装备、HUD 和窗口一起观察新版本。
        private void PublishReplica(long revision, LoadoutOperationChannel channel, LoadoutEndpointChange? shot = null)
        {
            replicaRevision = revision;
            var commit = shot.HasValue
                ? LoadoutCommitRecord.Shot(shot.Value)
                : new LoadoutCommitRecord(channel, null, runtimeItemsChanged: true, detailsComplete: false);
            PublishRuntimeTransaction(commit, null);
        }
    }
}
