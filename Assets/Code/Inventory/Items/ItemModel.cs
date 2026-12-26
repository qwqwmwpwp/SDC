using System;
using UnityEngine;

namespace RPG4.Backpack.Items
{
    // 清单和事务副本只复制资源路径。真正生成手持物、配件或预览时才向 Unity 取预制体。
    [Serializable]
    public struct ItemModel
    {
        [SerializeField, Tooltip("Resources 下的预制体路径，省略扩展名，例如 Weapons/AK47。")]
        private string path;
        public ItemModel(string path) => this.path = path;
        public bool IsAssigned => !string.IsNullOrWhiteSpace(path);

        public GameObject Load()
        {
            if (!IsAssigned) return null;
            var prefab = Resources.Load<GameObject>(path);
            if (!prefab) Debug.LogError("找不到物品模型资源：" + path);
            return prefab;
        }
    }
}
