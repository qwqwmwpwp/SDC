using System;
using System.Collections.Generic;

namespace RPG4.Backpack.Items
{
    // 数值节点在捕获和恢复时共用同一份清单遍历顺序。
    public static partial class RuntimeItemSnapshotCodec
    {
        // 数值和装配在同一节点上合成快照，避免先构造一份不含装配的临时快照。
        private static bool TryCaptureNumbers(IReadOnlyList<ItemFragment> fragments,
            out FragmentNumberState[] numbers, out string error)
        {
            numbers = null;
            if (!TryCollectNodes(fragments, out var nodes, out error)) return false;
            var captured = nodes.Count == 0 ? Array.Empty<FragmentNumberState>() : new FragmentNumberState[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                NumberNode node = nodes[i];
                LabeledNumberFragment fragment = node.Fragment;
                if (fragment.RandomizeOnManifest)
                {
                    error = $"{node} 仍处于「待随机化」状态（RandomizeOnManifest=true），物品未经运行时初始化，拒绝抓取快照。";
                    return false;
                }

                captured[i] = new FragmentNumberState(node.FragmentIndex, node.ModifierIndex, fragment.Value);
            }

            numbers = captured;
            error = null;
            return true;
        }

        // 出战也要匹配清单坐标，但仅使用主机刚生成的数值，不采信上传的属性。
        internal static bool TryApplyNumbers(RuntimeItem item, IReadOnlyList<FragmentNumberState> numbers,
            bool generated, out string error)
        {
            if (!TryCollectNodes(item.Fragments, out var nodes, out error)) return false;
            if (nodes.Count != numbers.Count)
            {
                error = $"数值节点数量不匹配：模板期望 {nodes.Count} 个，快照提供 {numbers.Count} 个。";
                return false;
            }

            for (int i = 0; i < nodes.Count; i++)
            {
                NumberNode node = nodes[i];
                FragmentNumberState state = numbers[i];
                if (node.FragmentIndex != state.FragmentIndex || node.ModifierIndex != state.ModifierIndex)
                {
                    error = $"数值节点顺序不匹配：模板第 {i} 个节点为 {node}，快照为 {state}。";
                    return false;
                }

                float value = generated ? node.Fragment.Value : state.Value;
                if (!node.Fragment.TryApplyRuntimeNumber(value, node.ToString(), out error)) return false;
            }

            error = null;
            return true;
        }

        /// <summary>按模板顺序收集顶层数值片段和消耗、装备片段下的数值项。</summary>
        private static bool TryCollectNodes(
            IReadOnlyList<ItemFragment> fragments,
            out List<NumberNode> nodes,
            out string error)
        {
            nodes = new List<NumberNode>();
            for (int i = 0; i < fragments.Count; i++)
            {
                ItemFragment fragment = fragments[i];
                if (fragment == null)
                {
                    error = $"Fragments[{i}] 为空，无法遍历运行时数值节点。";
                    return false;
                }

                switch (fragment)
                {
                    case LabeledNumberFragment number:
                        if (nodes.Count >= RuntimeItemSnapshot.MaxNumberStateCount)
                        {
                            error = $"数值节点数量超过上限 {RuntimeItemSnapshot.MaxNumberStateCount}。";
                            return false;
                        }

                        nodes.Add(new NumberNode(i, FragmentNumberState.SelfModifierIndex, number));
                        break;
                    case ConsumableFragment consumable:
                        if (!TryCollectModifiers(
                            consumable.Modifiers, i, nodes, out error))
                        {
                            return false;
                        }

                        break;
                    case EquipmentFragment equipment:
                        if (!TryCollectModifiers(
                            equipment.Modifiers, i, nodes, out error))
                        {
                            return false;
                        }

                        break;
                }
            }

            error = null;
            return true;
        }

        /// <summary>收集单个片段下的 Modifier 数值节点，并校验节点数量上限。</summary>
        private static bool TryCollectModifiers(
            IReadOnlyList<LabeledNumberFragment> modifiers,
            int fragmentIndex,
            List<NumberNode> nodes,
            out string error)
        {
            for (int i = 0; i < modifiers.Count; i++)
            {
                if (modifiers[i] == null)
                {
                    error = $"Fragments[{fragmentIndex}].Modifiers[{i}] 为空，无法遍历运行时数值节点。";
                    return false;
                }

                if (nodes.Count >= RuntimeItemSnapshot.MaxNumberStateCount)
                {
                    error = $"数值节点数量超过上限 {RuntimeItemSnapshot.MaxNumberStateCount}。";
                    return false;
                }

                nodes.Add(new NumberNode(fragmentIndex, i, modifiers[i]));
            }

            error = null;
            return true;
        }

        /// <summary>数值节点：坐标 + 可读写的运行时数值节点引用。</summary>
        private readonly struct NumberNode
        {
            /// <summary>以坐标与片段引用构造。</summary>
            public NumberNode(int fragmentIndex, int modifierIndex, LabeledNumberFragment fragment)
            {
                FragmentIndex = fragmentIndex;
                ModifierIndex = modifierIndex;
                Fragment = fragment;
            }

            public int FragmentIndex { get; } // 顶层片段下标。

            public int ModifierIndex { get; } // 嵌套 Modifier 下标。

            public LabeledNumberFragment Fragment { get; } // 对应的可读写数值片段。

            /// <summary>可诊断文本，例如 Fragments[0] 或 Fragments[0].Modifiers[1]。</summary>
            public override string ToString()
            {
                return ModifierIndex == FragmentNumberState.SelfModifierIndex
                    ? "Fragments[" + FragmentIndex + "]"
                    : "Fragments[" + FragmentIndex + "].Modifiers[" + ModifierIndex + "]";
            }
        }
    }
}
