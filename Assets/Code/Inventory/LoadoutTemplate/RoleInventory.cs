using System;
using System.Collections.Generic;
using System.IO;
using RPG4.Backpack.Items;

namespace RPG4.LoadoutTemplate
{
    // 只持有库存数据。大厅和每个战场角色各自拥有一份，角色休眠时不重建槽、物品或版本。
    public sealed partial class RoleInventory
    {
        private readonly Dictionary<LoadoutSlotId, LoadoutSlotEndpoint> endpoints = new();
        private LoadoutSlotId selectedWeaponSlot;
        private bool initialized;
        private bool bound;

        public LoadoutSetup Setup { get; }
        public LoadoutCatalog Catalog => Setup.Catalog;
        public ItemManifestCatalog ManifestCatalog => Catalog.ManifestCatalog;
        public bool IsActive { get; private set; }
        public bool IsAuthority { get; private set; }
        public uint ActorId { get; private set; }
        public LoadoutSlotId SelectedWeaponSlot => selectedWeaponSlot;
        internal event Action Unavailable;
        internal event Action Changed;
        public event Action RulesChanged;

        // 端点按模板顺序枚举，旁观副本没有收到的槽位不补空槽。
        internal IEnumerable<LoadoutSlotEndpoint> OwnedSlots
        {
            get
            {
                foreach (var slot in Setup.Slots)
                    if (endpoints.TryGetValue(slot.Id, out var body)) yield return body;
            }
        }

        internal RoleInventory(LoadoutSetup setup)
        {
            Setup = setup ?? throw new ArgumentNullException(nameof(setup));
            selectedWeaponSlot = setup.Selection;
        }

        public static RoleInventory CreateLocal(LoadoutSetup setup, LoadoutKit kit)
        {
            var inventory = Create(setup, 0, kit);
            inventory.Bind(true);
            return inventory;
        }

        // 失败时只丢弃尚未发布的候选库存。传入清单的空槽不会用初始装备重新填充。
        internal static RoleInventory Create(LoadoutSetup setup, uint actorId, LoadoutKit kit)
        {
            var result = new RoleInventory(setup) { ActorId = actorId, IsAuthority = true };
            if (kit != null) result.selectedWeaponSlot = kit.Selection;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var addresses = new HashSet<string>(StringComparer.Ordinal);
            string prefix = "loadout@" + Guid.NewGuid().ToString("N");
            foreach (var slot in setup.Slots)
            {
                var id = slot.Id;
                var item = kit == null
                    ? slot.CreateInitial(setup.Catalog, prefix + "/" + id)
                    : kit.Items[id];
                var endpoint = new LoadoutSlotEndpoint(slot, prefix + "/slot/" + id, item, result);
                if (!addresses.Add(endpoint.Id)) throw new InvalidDataException("槽位编号重复。");
                if (item != null)
                {
                    if (item.ContainerType != id.Layout().Container || !ids.Add(item.Id))
                        throw new InvalidDataException("装备槽与物品不匹配或物品身份重复。");
                    var snapshot = endpoint.Snapshot;
                    if (!LoadoutOperations.Validate(snapshot, snapshot.Items, out string reason))
                        throw new InvalidDataException(reason);
                    if (item.Storage != null)
                    {
                        if (!addresses.Add(item.Storage.Id)) throw new InvalidDataException("储物区编号重复。");
                        foreach (var entry in item.Storage.Items)
                            if (!ids.Add(entry.Id)) throw new InvalidDataException("储物内容存在重复物品。");
                    }
                }
                result.endpoints.Add(id, endpoint);
            }
            result.initialized = true;
            return result;
        }

        public bool EnsureInitialized(out string error)
        {
            error = initialized ? null : "角色库存尚未就绪。";
            return initialized;
        }

        internal void Bind(bool active)
        {
            if (bound) throw new InvalidOperationException("库存已绑定其他角色。");
            bound = true;
            SetActive(active);
        }

        internal void SetActive(bool active)
        {
            if (IsActive == active) return;
            IsActive = active;
            if (!active) Unavailable?.Invoke();
        }

        internal void Unbind()
        {
            SetActive(false);
            consumableReservations.Clear();
            bound = false;
        }

        public void CloseLocal()
        {
            if (!IsAuthority || ActorId != 0) throw new InvalidOperationException("仅本地整备可关闭。");
            Unbind();
        }

        public bool CanSuspend => bound && initialized && IsAuthority && consumableReservations.Count == 0 &&
            !CommitCoordinator.IsExecuting && !CommitCoordinator.IsPublishing;

        // 只将编号交给私有窗口。预占会改变放置可用性，即使物品位置没有变化。
        public ulong[] CaptureReservations()
        {
            if (consumableReservations.Count == 0) return null;
            var values = new ulong[consumableReservations.Count];
            int i = 0;
            foreach (var id in consumableReservations.Keys) values[i++] = id.Value;
            return values;
        }

        internal LoadoutSlotEndpoint GetRoleSlot(LoadoutSlotId id) =>
            initialized && endpoints.TryGetValue(id, out var endpoint) ? endpoint : null;

        private static bool Fail(string message, out string error) { error = message; return false; }
    }
}
