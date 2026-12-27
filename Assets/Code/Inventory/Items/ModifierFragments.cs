using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;
using RPG4.Backpack.Core;

namespace RPG4.Backpack.Items
{
    /// <summary>消耗数值项：带标签的数值片段，作为消耗效果处理器的解析键。</summary>
    [Serializable]
    public class ConsumeModifier : LabeledNumberFragment
    {
        /// <summary>供 Unity 反序列化使用的默认构造。</summary>
        public ConsumeModifier() { }

        /// <summary>以片段标签、显示标签与数值范围构造。</summary>
        public ConsumeModifier(BackpackTag fragmentTag, string label, float min, float max, bool randomizeOnManifest = true)
            : base(fragmentTag, label, min, max, randomizeOnManifest) { }

        /// <summary>拷贝构造。</summary>
        protected ConsumeModifier(ConsumeModifier source) : base(source) { }

        /// <inheritdoc/>
        public override ItemFragment DeepCopy() => new ConsumeModifier(this);
    }

    /// <summary>装备数值项：带标签的数值片段，供装备属性计算使用。</summary>
    [Serializable]
    public class EquipModifier : LabeledNumberFragment
    {
        /// <summary>供 Unity 反序列化使用的默认构造。</summary>
        public EquipModifier() { }

        /// <summary>以片段标签、显示标签与数值范围构造。</summary>
        public EquipModifier(BackpackTag fragmentTag, string label, float min, float max, bool randomizeOnManifest = true)
            : base(fragmentTag, label, min, max, randomizeOnManifest) { }

        /// <summary>拷贝构造。</summary>
        protected EquipModifier(EquipModifier source) : base(source) { }

        /// <inheritdoc/>
        public override ItemFragment DeepCopy() => new EquipModifier(this);
    }

    // 子项下标参与存档，复制和首次随机化都按配置顺序执行。
    internal static class ModifierOperations
    {
        internal static List<T> Copy<T>(IEnumerable<T> modifiers) where T : LabeledNumberFragment
        {
            if (modifiers == null) throw new ArgumentNullException(nameof(modifiers));
            var result = new List<T>();
            foreach (var modifier in modifiers)
            {
                string path = $"Modifiers[{result.Count}]";
                if (modifier == null) throw new ArgumentException($"{path} 为空。", nameof(modifiers));
                result.Add((T)modifier.CopyChecked(path));
            }
            return result;
        }

        internal static void Validate(IReadOnlyList<LabeledNumberFragment> modifiers, string path)
        {
            if (modifiers == null) throw new InvalidOperationException($"{path}.Modifiers 不能为空。");
            for (int i = 0; i < modifiers.Count; i++)
            {
                string childPath = $"{path}.Modifiers[{i}]";
                if (modifiers[i] == null) throw new InvalidOperationException($"{childPath} 为空。");
                modifiers[i].ValidateConfiguration(childPath);
            }
        }

        internal static void Initialize(IReadOnlyList<LabeledNumberFragment> modifiers, IItemRandomSource randomSource)
        {
            for (int i = 0; i < modifiers.Count; i++)
                modifiers[i].InitializeRuntime(randomSource);
        }
    }

    /// <summary>消耗片段：持有消耗数值项列表，定义物品被消耗时的效果来源。</summary>
    [Serializable]
    public sealed class ConsumableFragment : InventoryItemFragment
    {
        [SerializeReference] private List<ConsumeModifier> modifiers = new List<ConsumeModifier>(); // 消耗数值项列表。
        [NonSerialized] private ReadOnlyCollection<ConsumeModifier> readOnlyModifiers; // Modifiers 的只读包装缓存，首次访问时惰性创建。

        /// <summary>以空列表构造，标签固定为消耗片段。</summary>
        public ConsumableFragment() : base(FragmentTags.ConsumableFragment) { }

        /// <summary>以消耗数值项集合构造，集合会被逐个深拷贝入列表。</summary>
        public ConsumableFragment(IEnumerable<ConsumeModifier> modifiers) : base(FragmentTags.ConsumableFragment)
        {
            this.modifiers = ModifierOperations.Copy(modifiers);
        }

        /// <summary>消耗数值项的只读视图；无数据时返回空列表。</summary>
        public IReadOnlyList<ConsumeModifier> Modifiers => modifiers == null
            ? Array.Empty<ConsumeModifier>() : (readOnlyModifiers ??= modifiers.AsReadOnly());

        /// <inheritdoc/>
        public override ItemFragment DeepCopy() => new ConsumableFragment(modifiers);

        /// <inheritdoc/>
        internal override void ValidateConfiguration(string path)
        {
            ValidateExpectedTag(FragmentTags.ConsumableFragment, path);
            ModifierOperations.Validate(modifiers, path);
        }

        internal override void InitializeRuntime(IItemRandomSource randomSource) =>
            ModifierOperations.Initialize(modifiers, randomSource);
    }

    // 选择物品被角色持有时使用的动作类。
    public enum HeldWeaponKind { None, Firearm }

    /// <summary>装备片段保存装备类型、模型路径和属性修正。</summary>
    [Serializable]
    public sealed class EquipmentFragment : InventoryItemFragment
    {
        [SerializeField] private BackpackTag equipmentType; // 装备类型标签。
        [SerializeField] private HeldWeaponKind heldWeaponKind;
        [SerializeField] private ItemModel equipModel;
        [SerializeReference] private List<EquipModifier> modifiers = new List<EquipModifier>(); // 装备数值项列表。
        [NonSerialized] private ReadOnlyCollection<EquipModifier> readOnlyModifiers; // Modifiers 的只读包装缓存，首次访问时惰性创建。

        /// <summary>以默认空列表构造，标签固定为装备片段。</summary>
        public EquipmentFragment() : base(FragmentTags.EquipmentFragment) { }

        /// <summary>以装备类型、模型路径和数值项集合构造，数值项会被逐个深拷贝。</summary>
        public EquipmentFragment(BackpackTag equipmentType, ItemModel equipModel,
            IEnumerable<EquipModifier> modifiers, HeldWeaponKind heldWeaponKind = HeldWeaponKind.None) : base(FragmentTags.EquipmentFragment)
        {
            this.equipmentType = equipmentType;
            this.equipModel = equipModel;
            this.heldWeaponKind = heldWeaponKind;
            this.modifiers = ModifierOperations.Copy(modifiers);
        }

        public BackpackTag EquipmentType => equipmentType; // 装备类型标签。

        public HeldWeaponKind HeldWeaponKind => heldWeaponKind;

        public ItemModel EquipModel => equipModel;

        /// <summary>装备数值项的只读视图；无数据时返回空列表。</summary>
        public IReadOnlyList<EquipModifier> Modifiers => modifiers == null
            ? Array.Empty<EquipModifier>() : (readOnlyModifiers ??= modifiers.AsReadOnly());

        // 复制手持行为、表现资源和装备数值配置。
        public override ItemFragment DeepCopy()
        {
            return new EquipmentFragment(equipmentType, equipModel, modifiers, heldWeaponKind);
        }

        /// <inheritdoc/>
        internal override void ValidateConfiguration(string path)
        {
            ValidateExpectedTag(FragmentTags.EquipmentFragment, path);
            if (equipmentType.IsEmpty || !equipmentType.IsValid)
            {
                throw new InvalidOperationException($"{path}.EquipmentType 必须是格式合法的非空标签。");
            }
            ModifierOperations.Validate(modifiers, path);
        }

        internal override void InitializeRuntime(IItemRandomSource randomSource) =>
            ModifierOperations.Initialize(modifiers, randomSource);
    }
}
