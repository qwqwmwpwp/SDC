using System;
using UnityEngine;

namespace SDC.Foundation.Tags
{
    // 以区分大小写的点分路径标识玩法分类，运行时匹配独立于目录资源。
    [Serializable]
    public struct GameplayTag : IEquatable<GameplayTag>
    {
        [SerializeField] private string path;
        public string Path => path ?? string.Empty;
        public bool IsEmpty => string.IsNullOrEmpty(path);

        // 保存已经通过格式检查的标签路径。
        private GameplayTag(string path) => this.path = path;

        // 解析由 ASCII 字母、数字、下划线组成的非空分段。
        public static bool TryParse(string path, out GameplayTag tag)
        {
            tag = default;
            if (string.IsNullOrEmpty(path)) return false;
            bool needsSegment = true;
            foreach (char c in path)
            {
                if (c == '.')
                {
                    if (needsSegment) return false;
                    needsSegment = true;
                    continue;
                }
                if (!(c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_'))
                    return false;
                needsSegment = false;
            }
            if (needsSegment) return false;
            tag = new GameplayTag(path);
            return true;
        }

        // 判断是否为同一个非空玩法标签。
        public bool MatchesExact(GameplayTag other) => !IsEmpty && Equals(other);

        // 判断自身是否等于给定分类或位于该分类的子层级。
        public bool Matches(GameplayTag parent)
        {
            if (IsEmpty || parent.IsEmpty || !path.StartsWith(parent.path, StringComparison.Ordinal)) return false;
            return path.Length == parent.path.Length || path[parent.path.Length] == '.';
        }

        // 按完整路径比较值，默认标签与空串表示相同的未配置状态。
        public bool Equals(GameplayTag other) => string.Equals(Path, other.Path, StringComparison.Ordinal);

        // 对装箱的标签执行相同的值比较。
        public override bool Equals(object obj) => obj is GameplayTag other && Equals(other);

        // 为字典和集合提供与路径相等一致的哈希值。
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Path);

        // 返回可用于配置和诊断的完整路径。
        public override string ToString() => Path;
    }
}
