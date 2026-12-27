using System;
using RPG4.Backpack.Core;
using UnityEngine;

namespace RPG4.Backpack.Items
{
    // 根物品的基础尺寸加上整棵装配树的四向扩展。
    public static class ItemAssemblySizeCalculator
    {
        public static GridCoord GetDimensions(RuntimeItem root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            GridFragment grid = root.GetFragment<GridFragment>();
            if (root.Assembly.InstalledChildren.Count == 0)
                return new GridCoord(grid?.Width ?? 1, grid?.Height ?? 1);
            int left = 0, right = 0, top = 0, bottom = 0;
            long addLeft = 0, addRight = 0, addTop = 0, addBottom = 0;
            foreach (RuntimeItem item in ItemAssemblyTraversal.Enumerate(root, false))
            {
                AssemblySizeDefinitionFragment size = item.GetFragment<AssemblySizeDefinitionFragment>();
                if (size == null) continue;
                if (size.ForceAdditive)
                { addLeft += size.Left; addRight += size.Right; addTop += size.Top; addBottom += size.Bottom; }
                else
                { left = Math.Max(left, size.Left); right = Math.Max(right, size.Right); top = Math.Max(top, size.Top); bottom = Math.Max(bottom, size.Bottom); }
            }
            long width = (long)(grid?.Width ?? 1) + left + right + addLeft + addRight;
            long height = (long)(grid?.Height ?? 1) + top + bottom + addTop + addBottom;
            if (width > int.MaxValue || height > int.MaxValue) throw new InvalidOperationException("组合占格尺寸超限。");
            return new GridCoord((int)width, (int)height);
        }
    }

    /// <summary>此物品安装后对根网格尺寸的四向扩展；普通扩展各向取最大，强制扩展另行累加。</summary>
    [Serializable]
    public sealed class AssemblySizeDefinitionFragment : InventoryItemFragment
    {
        [SerializeField, Min(0)] private int left;
        [SerializeField, Min(0)] private int right;
        [SerializeField, Min(0)] private int top;
        [SerializeField, Min(0)] private int bottom;
        [SerializeField] private bool forceAdditive;
        public int Left => left;
        public int Right => right;
        public int Top => top;
        public int Bottom => bottom;
        public bool ForceAdditive => forceAdditive;
        public AssemblySizeDefinitionFragment() : base(FragmentTags.AssemblySizeDefinition) { }
        public AssemblySizeDefinitionFragment(int left, int right, int top, int bottom, bool forceAdditive = false) : this()
        {
            this.left = left; this.right = right; this.top = top; this.bottom = bottom; this.forceAdditive = forceAdditive;
            ValidateConfiguration(nameof(AssemblySizeDefinitionFragment));
        }
        public override ItemFragment DeepCopy() => new AssemblySizeDefinitionFragment(left, right, top, bottom, forceAdditive);
        internal override void ValidateConfiguration(string path)
        {
            ValidateExpectedTag(FragmentTags.AssemblySizeDefinition, path);
            if (left < 0 || right < 0 || top < 0 || bottom < 0)
                throw new InvalidOperationException(path + " 四向占格扩展必须非负。");
        }
    }
}
