using System;
using RPG4.Backpack.Core;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    public enum LoadoutTagSource { ItemType, EquipmentType }
    public enum LoadoutTagMatch { Exact, SelfOrDescendant }

    [CreateAssetMenu(menuName = "RPG4/Loadout Template/Slot Rule")]
    public sealed class LoadoutSlotRule : ScriptableObject
    {
        [SerializeField] private LoadoutTagSource tagSource = LoadoutTagSource.EquipmentType;
        [SerializeField] private LoadoutTagMatch matchMode = LoadoutTagMatch.SelfOrDescendant;
        [SerializeField] private BackpackTag[] allowedTags = Array.Empty<BackpackTag>();
        [SerializeField] private BackpackTag[] deniedTags = Array.Empty<BackpackTag>();

        internal LoadoutRuleConstraint CaptureRule() =>
            new LoadoutRuleConstraint(tagSource, matchMode, allowedTags, deniedTags);

        // 以当前槽位配置直接检查条目的标签。
        public bool Accepts(InventoryEntry item, out string reason)
        {
            reason = null;
            return item == null || LoadoutRuleConstraint.Accepts(tagSource, matchMode,
                allowedTags ?? Array.Empty<BackpackTag>(), deniedTags ?? Array.Empty<BackpackTag>(), item.Definition.ItemType, item.Definition.EquipmentType, out reason);
        }
    }
}
