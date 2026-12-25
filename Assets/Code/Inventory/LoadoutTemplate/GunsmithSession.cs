using System;
using System.Collections.Generic;
using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 路径从枪根开始，每一段都是父件的局部槽名。预设不保存实例号或弹匣内容。
    [Serializable]
    public sealed class GunsmithPart
    {
        public string[] path;
        public string definitionId;
    }

    public sealed class GunsmithChoice
    {
        public ItemDisplayData Item { get; }
        public string Source { get; }
        public bool Owned { get; }
        internal ItemDisplayData ForDraft { get; }

        internal GunsmithChoice(ItemDisplayData item, string source, bool owned, ItemDisplayData draft = null)
        {
            Item = item;
            Source = source;
            Owned = owned;
            ForDraft = draft;
        }
    }

    /// <summary>一次本地整备只编辑一把枪。悬停和试装在快照上重建，应用时只向库存提交目标树。</summary>
    public sealed class GunsmithSession
    {
        private readonly RoleLoadoutController role;
        private readonly LootSource[] pages;
        private readonly int[] pageRevisions;
        private readonly long roleRevision;
        private readonly Dictionary<ItemId, GunsmithChoice> stock = new();
        private readonly HashSet<ItemId> selected = new();
        private ulong virtualId = ulong.MaxValue;

        public ItemDisplayData Original { get; }
        public string Source { get; }
        public ContainerSnapshot Location { get; }
        public ItemDisplayData Draft { get; private set; }
        public ItemDisplayData Hover { get; private set; }
        public bool IsDirty { get; private set; }
        public int MissingCount { get; private set; }
        public string ReturnSummary { get; private set; }
        public Vector2Int? SuggestedOrigin { get; private set; }
        public bool NeedsRelocation => SuggestedOrigin.HasValue;

        public GunsmithSession(RoleLoadoutController role, LootSource[] pages, ItemId gunId)
        {
            if (!role || !role.IsAuthority || !role.isActiveAndEnabled || !role.EnsureInitialized(out _)
                || !gunId.IsValid || pages == null || pages.Length != LoadoutKit.PageCount)
                throw new InvalidOperationException("整备会话不可用。");
            this.role = role;
            roleRevision = role.Revision;
            this.pages = (LootSource[])pages.Clone();
            pageRevisions = new int[pages.Length];
            var unique = new HashSet<LootSource>();
            for (int i = 0; i < pages.Length; i++)
            {
                var page = pages[i];
                if (page == null || !page.IsWarehouse || !page.IsActive || !unique.Add(page))
                    throw new InvalidOperationException("仓库页不可用。");
                pageRevisions[i] = page.Revision;
            }

            foreach (var entry in Inventory(role, pages))
            {
                var item = entry.Item.RuntimeItem;
                if (item.ItemId == gunId && item.WeaponState != null)
                {
                    Original = entry.Item.WithRuntime(Clone(item));
                    Source = entry.Source;
                    Location = entry.Endpoint.Snapshot;
                    Index(Original, "原枪");
                }
                else if (item.WeaponState == null &&
                         (item.MagazineState != null || item.GetFragment<AttachmentDefinitionFragment>() != null))
                    Index(entry.Item, Label(entry.Item, entry.Source, entry.Endpoint));
            }
            if (Original == null) throw new InvalidOperationException("枪械已不在随身装备或仓库中。");
            Reset();
        }

        private static IEnumerable<(ItemDisplayData Item, string Source, ILoadoutEndpoint Endpoint)> Inventory(
            RoleLoadoutController role, LootSource[] pages)
        {
            foreach (var slot in LoadoutSlots.All)
            {
                var entry = role.GetRoleSlot(slot)?.Item;
                if (entry == null) continue;
                string name = slot switch
                {
                    LoadoutSlotId.PrimaryWeapon1 => "主武器 1",
                    LoadoutSlotId.PrimaryWeapon2 => "主武器 2",
                    LoadoutSlotId.SecondaryWeapon => "副武器",
                    _ => entry.Name
                };
                if (entry.RuntimeItem != null) yield return (entry, name, role.GetRoleSlot(slot));
                if (entry.Storage == null) continue;
                foreach (var child in entry.Storage.Items)
                    if (child.RuntimeItem != null) yield return (child, name, role.RequireSlot(slot).containerController);
            }
            for (int i = 0; i < pages.Length; i++)
                foreach (var entry in pages[i].GroundItems)
                    if (entry.RuntimeItem != null) yield return (entry, $"仓库第 {i + 1} 页", pages[i].Sections[0].Grid);
        }

        public static IEnumerable<GunsmithChoice> Weapons(RoleLoadoutController role, LootSource[] pages)
        {
            foreach (var entry in Inventory(role, pages))
                if (entry.Item.RuntimeItem.WeaponState != null)
                    yield return new GunsmithChoice(entry.Item, Label(entry.Item, entry.Source, entry.Endpoint), true);
        }

        private static string Label(ItemDisplayData item, string source, ILoadoutEndpoint endpoint) =>
            endpoint is LoadoutSlotEndpoint ? source : $"{source} · {item.Origin.y + 1}行{item.Origin.x + 1}列";

        private void Index(ItemDisplayData root, string source)
        {
            foreach (var node in ItemAssemblyTraversal.Enumerate(root.RuntimeItem))
            {
                var entry = node == root.RuntimeItem ? root : Display(node);
                if (!node.ItemId.IsValid || !stock.TryAdd(node.ItemId, new GunsmithChoice(entry, source, true)))
                    throw new InvalidOperationException("整备物品编号无效或重复。");
            }
        }

        public ItemDisplayData Display(RuntimeItem node)
        {
            if (stock.TryGetValue(node.ItemId, out var existing)) return existing.Item.WithRuntime(node);
            if (role.TryDefinition(node, out var definition)) return definition.Create(null, default, runtimeItem: node);
            throw new InvalidOperationException("配件缺少显示定义。");
        }

        public bool IsMissing(ItemId id) => id.IsValid && !stock.ContainsKey(id);
        public bool WillConsume(ItemDisplayData entry) => entry?.RuntimeItem != null
            && entry.RuntimeItem.ItemId != Original.RuntimeItem.ItemId && selected.Contains(entry.RuntimeItem.ItemId);

        private RuntimeItem Clone(RuntimeItem item)
        {
            if (!LoadoutRuntimeItems.TryClone(item, role.ManifestCatalog, out var copy, out string error))
                throw new InvalidOperationException(error);
            return copy;
        }

        // 未拥有的配件只用会话内的临时编号，预览不会消耗真实库存的发号范围。
        private RuntimeItem Virtual(LoadoutItemDefinition definition)
        {
            while (stock.ContainsKey(new ItemId(virtualId))) virtualId--;
            return definition.Manifest.CreateRuntimeItem(new ItemId(virtualId--));
        }

        public IEnumerable<GunsmithChoice> Choices(ItemId parent, string slot)
        {
            var draft = Draft;
            if (!ItemAssemblyTraversal.TryFind(draft.RuntimeItem, parent, out var target)
                || target.Assembly.GetSlot(slot) == null) yield break;
            var types = new HashSet<string>();
            var installed = target.Assembly.GetChild(slot);
            if (installed != null)
            {
                var display = Display(installed);
                types.Add(display.DefinitionId);
                bool owned = stock.TryGetValue(installed.ItemId, out var original);
                yield return new GunsmithChoice(display, owned ? original.Source : "未拥有", owned, draft);
            }

            // 已退回的镜座与其原装瞄具按组显示。只有镜座装上后才允许单独拆换子件。
            foreach (var entry in stock.Values)
            {
                var source = entry.Item.RuntimeItem;
                if (selected.Contains(source.ItemId) || source.ParentItem != null && !selected.Contains(source.ParentItem.ItemId)
                    || !target.Assembly.CanAccept(slot, source, role.ManifestCatalog)) continue;
                var copy = Clone(source);
                RemoveSelected(copy, selected);
                types.Add(entry.Item.DefinitionId);
                yield return new GunsmithChoice(entry.Item.WithRuntime(copy), entry.Source, true, draft);
            }
            foreach (var def in role.AssemblyDefinitions)
            {
                if (!def || !def.Manifest || types.Contains(def.DefinitionId)
                    || !target.Assembly.GetSlot(slot).Allows(def.Manifest.ItemType)) continue;
                var virtualPart = Virtual(def);
                if (!target.Assembly.CanAccept(slot, virtualPart, role.ManifestCatalog)) continue;
                types.Add(def.DefinitionId);
                yield return new GunsmithChoice(def.Create(null, default, runtimeItem: virtualPart), "未拥有", false, draft);
            }
        }

        private static void RemoveSelected(RuntimeItem item, HashSet<ItemId> ids)
        {
            foreach (var slot in item.Assembly.Slots)
            {
                var child = item.Assembly.GetChild(slot.SlotId);
                if (child == null) continue;
                if (ids.Contains(child.ItemId)) item.Assembly.SetChild(slot.SlotId, null);
                else RemoveSelected(child, ids);
            }
        }

        public bool TrySet(ItemId parent, string slot, GunsmithChoice choice, out string error, bool preview = false)
        {
            Hover = null;
            error = null;
            if (choice != null && choice.ForDraft != Draft)
                return Fail("配件列表已更新，请重新选择。", out error);
            try
            {
                var root = Clone(Draft.RuntimeItem);
                if (!ItemAssemblyTraversal.TryFind(root, parent, out var target) || target.Assembly.GetSlot(slot) == null)
                    return Fail("装配槽已改变。", out error);
                var incoming = choice?.Item.RuntimeItem;
                if (incoming != null && !target.Assembly.CanAccept(slot, incoming, role.ManifestCatalog))
                    return Fail("配件与当前槽位不兼容。", out error);
                target.Assembly.SetChild(slot, incoming == null ? null : Clone(incoming));
                return TryShow(root, preview, out error);
            }
            catch (InvalidOperationException exception) { return Fail(exception.Message, out error); }
        }

        private bool TryShow(RuntimeItem root, bool preview, out string error)
        {
            var nodes = new List<RuntimeItem>(ItemAssemblyTraversal.Enumerate(root));
            if (!ItemAssemblyRules.TryValidateConflicts(nodes, out _, out _, out error)) return false;
            var next = Original.WithRuntime(root);
            if (preview) Hover = next;
            else SetDraft(next);
            return true;
        }

        public void Reset() => SetDraft(Original);

        private void SetDraft(ItemDisplayData next)
        {
            Draft = next;
            Hover = null;
            SuggestedOrigin = null;
            ReturnSummary = string.Empty;
            selected.Clear();
            MissingCount = 0;
            foreach (var node in ItemAssemblyTraversal.Enumerate(next.RuntimeItem))
            {
                selected.Add(node.ItemId);
                if (IsMissing(node.ItemId)) MissingCount++;
            }
            IsDirty = !SameTree(next.RuntimeItem, Original.RuntimeItem);
        }

        private static bool SameTree(RuntimeItem a, RuntimeItem b)
        {
            if (a == b) return true;
            if (b == null || a.ItemId != b.ItemId ||
                a.Assembly.InstalledChildren.Count != b.Assembly.InstalledChildren.Count) return false;
            foreach (var child in a.Assembly.InstalledChildren)
                if (!SameTree(child.Value, b.Assembly.GetChild(child.Key))) return false;
            return true;
        }

        public GunsmithPart[] Export()
        {
            var result = new List<GunsmithPart>();
            var path = new List<string>();
            Visit(Draft.RuntimeItem);
            return result.ToArray();

            void Visit(RuntimeItem item)
            {
                foreach (var pair in item.Assembly.InstalledChildren)
                {
                    path.Add(pair.Key);
                    result.Add(new GunsmithPart { path = path.ToArray(), definitionId = Display(pair.Value).DefinitionId });
                    Visit(pair.Value);
                    path.RemoveAt(path.Count - 1);
                }
            }
        }

        public bool TryLoad(GunsmithPart[] parts, out string error)
        {
            if (parts == null || parts.Length >= RuntimeItemSnapshot.MaxTreeItems) return Fail("预设配件数量无效。", out error);
            foreach (var part in parts)
                if (part?.path == null || part.path.Length == 0 || part.path.Length > RuntimeItemSnapshot.MaxDepth
                    || string.IsNullOrWhiteSpace(part.definitionId)) return Fail("预设装配路径无效。", out error);
            var ordered = new List<GunsmithPart>(parts);
            ordered.Sort((first, second) => first.path.Length.CompareTo(second.path.Length));
            try
            {
                var root = Bare(Original.RuntimeItem);
                var used = new HashSet<ItemId> { root.ItemId };
                foreach (var part in ordered)
                {
                    var target = root;
                    for (int i = 0; i < part.path.Length - 1; i++)
                        target = target?.Assembly.GetChild(part.path[i]);
                    string slot = part.path[part.path.Length - 1];
                    if (target?.Assembly.GetSlot(slot) == null || target.Assembly.GetChild(slot) != null)
                        return Fail("预设含缺失的父件或重复槽。", out error);
                    var match = Match(part.definitionId, target, slot, used);
                    if (match == null || !target.Assembly.CanAccept(slot, match, role.ManifestCatalog))
                        return Fail("预设包含已失效或不兼容的配件。", out error);
                    target.Assembly.SetChild(slot, match);
                    used.Add(match.ItemId);
                }
                return TryShow(root, false, out error);
            }
            catch (InvalidOperationException exception) { return Fail(exception.Message, out error); }
        }

        private RuntimeItem Bare(RuntimeItem source)
        {
            var copy = Clone(source);
            foreach (var pair in source.Assembly.InstalledChildren) copy.Assembly.SetChild(pair.Key, null);
            return copy;
        }

        // 先匹配对应位置上的原装件，特别是同型号但弹数不同的弹匣。
        private RuntimeItem Match(string definition, RuntimeItem parent, string slot, HashSet<ItemId> used)
        {
            stock.TryGetValue(parent.ItemId, out var original);
            var previous = original?.Item.RuntimeItem.Assembly.GetChild(slot);
            if (previous != null && !used.Contains(previous.ItemId) && Display(previous).DefinitionId == definition)
                return Bare(previous);
            foreach (var entry in stock.Values)
            {
                var node = entry.Item.RuntimeItem;
                if (entry.Item.DefinitionId == definition && !used.Contains(node.ItemId)
                    && (node.ParentItem == null || used.Contains(node.ParentItem.ItemId))) return Bare(node);
            }
            foreach (var def in role.AssemblyDefinitions)
                if (def && def.Manifest && def.DefinitionId == definition) return Virtual(def);
            return null;
        }

        public bool TryApply(out string error, bool preview = false, bool relocate = false, Vector2Int? preferredOrigin = null)
        {
            SuggestedOrigin = null;
            ReturnSummary = string.Empty;
            if (role.Revision != roleRevision) return Fail("装备已变化，请重新打开改装。", out error);
            for (int i = 0; i < pages.Length; i++)
                if (pages[i].Revision != pageRevisions[i]) return Fail("仓库已变化，请重新打开改装。", out error);
            if (MissingCount != 0) return Fail($"还缺少 {MissingCount} 件配件。", out error);
            if (preferredOrigin.HasValue && (!relocate || Location.IsSlot))
                return Fail("当前不允许移动枪械。", out error);
            if (!IsDirty)
            {
                error = null;
                return !preferredOrigin.HasValue || preferredOrigin.Value == Original.Origin
                    || Fail("没有改装变化，请在背包中移动枪械。", out error);
            }
            bool result = role.TryGunsmith(Draft.RuntimeItem, pages, preview, relocate, preferredOrigin,
                out var suggestion, out var summary, out error);
            SuggestedOrigin = suggestion;
            if (result || NeedsRelocation) ReturnSummary = summary;
            return result;
        }

        private static bool Fail(string message, out string error)
        {
            error = message;
            return false;
        }
    }
}
