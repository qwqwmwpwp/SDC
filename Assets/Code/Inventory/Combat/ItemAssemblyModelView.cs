using System;
using System.Collections.Generic;
using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.Combat
{
    /// <summary>将运行物品的装配树递归投影到各模型挂点。</summary>
    [DisallowMultipleComponent]
    public sealed class ItemAssemblyModelView : MonoBehaviour
    {
        [Serializable]
        private sealed class SlotMount
        {
            [SerializeField] internal string slotId;
            [SerializeField] internal Transform mount;
            [SerializeField] internal GameObject fallbackModel;
        }

        [SerializeField] private List<SlotMount> slotMounts = new List<SlotMount>();

        private readonly Dictionary<string, SlotMount> mounts = new Dictionary<string, SlotMount>(StringComparer.Ordinal);
        private readonly Dictionary<string, GameObject> instances = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<ItemId, GameObject> modelsByItem = new Dictionary<ItemId, GameObject>();
        private RuntimeItem boundItem;
        private int structureRevision = -1;

        // 版本只在同一实例上可比。独立草稿即使编号和版本相同，也可能换了不同的配件。
        public bool IsBoundTo(RuntimeItem item) =>
            item != null && ReferenceEquals(boundItem, item) && structureRevision == item.StructureRevision;

        public void Bind(RuntimeItem item)
        {
            if (item == null) { Clear(); return; }
            if (IsBoundTo(item)) return;
            if (structureRevision == boundItem?.StructureRevision && SameStructure(boundItem, item))
            {
                RebindSameStructure(item);
                return;
            }
            Rebuild(item);
        }

        // 整棵树已核对过，只换各挂件持有的物品引用，保留已生成的模型。
        private void RebindSameStructure(RuntimeItem item)
        {
            boundItem = item;
            structureRevision = item.StructureRevision;
            foreach (var pair in item.Assembly.InstalledChildren)
                if (instances.TryGetValue(pair.Key, out var instance) && instance)
                    instance.GetComponentInChildren<ItemAssemblyModelView>(true)?.RebindSameStructure(pair.Value);
        }

        public static bool SameStructure(RuntimeItem first, RuntimeItem second)
        {
            if (first == null || second == null || first.ItemId != second.ItemId || !first.ItemType.Equals(second.ItemType)
                || first.Assembly.InstalledChildren.Count != second.Assembly.InstalledChildren.Count) return false;
            foreach (var pair in first.Assembly.InstalledChildren)
                if (!SameStructure(pair.Value, second.Assembly.GetChild(pair.Key))) return false;
            return true;
        }

        /// <summary>解除物品绑定并释放当前生成的装配模型。</summary>
        public void Clear()
        {
            boundItem = null;
            structureRevision = -1;
            foreach (GameObject instance in instances.Values) DestroyModel(instance);
            instances.Clear();
            modelsByItem.Clear();
            mounts.Clear();
        }

        public GameObject GetModel(ItemId itemId) => FindModel(itemId);

        // 挂点属于父件。查当前实例索引而不直接遍历挂点子物体，后者可能还有本帧待销毁的旧模型。
        public Transform GetSlotMount(ItemId parent, string slotId, out GameObject installed)
        {
            installed = null;
            if (!parent.IsValid || string.IsNullOrEmpty(slotId)) return null;
            var model = FindModel(parent);
            var view = model ? model.GetComponentInChildren<ItemAssemblyModelView>(true) : null;
            if (!view || view.boundItem?.ItemId != parent || !view.mounts.TryGetValue(slotId, out var entry))
                return null;
            view.instances.TryGetValue(slotId, out installed);
            return entry.mount;
        }

        /// <summary>按当前物品结构重建挂点上的装配模型和查找索引。</summary>
        private void Rebuild(RuntimeItem item)
        {
            Clear();
            foreach (SlotMount entry in slotMounts)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.slotId) || entry.mount == null) continue;
                mounts[entry.slotId] = entry;
            }
            if (item.ItemId.IsValid) modelsByItem[item.ItemId] = gameObject;
            InstantiateChildren(item);
            boundItem = item;
            structureRevision = item.StructureRevision;
        }

        private void InstantiateChildren(RuntimeItem parent)
        {
            foreach (KeyValuePair<string, RuntimeItem> pair in parent.Assembly.InstalledChildren)
            {
                if (!mounts.TryGetValue(pair.Key, out SlotMount slot) || pair.Value == null) continue;
                RuntimeItem child = pair.Value;
                GameObject prefab = ResolveModel(child) ?? slot.fallbackModel;
                if (prefab == null) continue;
                GameObject instance = InstantiateAtSocket(prefab, slot.mount);
                SetLayerRecursively(instance.transform, slot.mount.gameObject.layer);
                instances[pair.Key] = instance;
                if (child.ItemId.IsValid) modelsByItem[child.ItemId] = instance;
                ItemAssemblyModelView nestedView = instance.GetComponentInChildren<ItemAssemblyModelView>(true);
                if (nestedView != null) nestedView.Bind(child);
            }
        }

        private GameObject FindModel(ItemId itemId)
        {
            if (modelsByItem.TryGetValue(itemId, out GameObject model)) return model;
            foreach (GameObject instance in instances.Values)
            {
                ItemAssemblyModelView nested = instance != null ? instance.GetComponentInChildren<ItemAssemblyModelView>(true) : null;
                if (nested == null) continue;
                model = nested.FindModel(itemId);
                if (model != null) return model;
            }
            return null;
        }

        private static GameObject ResolveModel(RuntimeItem item)
        {
            GameObject prefab = item.GetFragment<EquipmentFragment>()?.EquipModel.Load();
            return prefab != null ? prefab : item.GetFragment<AttachmentDefinitionFragment>()?.Model.Load();
        }

        private static GameObject InstantiateAtSocket(GameObject prefab, Transform socket)
        {
            GameObject instance = Instantiate(prefab, socket, false);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;
            return instance;
        }

        private static void SetLayerRecursively(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            for (int i = 0; i < root.childCount; i++) SetLayerRecursively(root.GetChild(i), layer);
        }

        private static void DestroyModel(GameObject model)
        {
            if (model == null) return;
            model.SetActive(false);
            if (Application.isPlaying) Destroy(model);
            else DestroyImmediate(model);
        }

        private void OnDestroy() => Clear();
    }
}
