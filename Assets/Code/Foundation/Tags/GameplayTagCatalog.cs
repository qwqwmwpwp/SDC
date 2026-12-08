using System;
using System.Collections.Generic;
using UnityEngine;

namespace SDC.Foundation.Tags
{
    // 维护 Inspector 可选的玩法路径，资源中的标签字段只序列化所选路径。
    public sealed class GameplayTagCatalog : ScriptableObject
    {
        [SerializeField] private string[] paths = Array.Empty<string>();
        public IReadOnlyList<string> Paths => paths;
    }
}
