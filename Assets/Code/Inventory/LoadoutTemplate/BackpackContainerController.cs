using System;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    [Serializable]
    public sealed class ContainerInitialContent
    {
        public LoadoutItemDefinition definition;
        public Vector2Int origin;
        [Min(1)] public int count = 1;
    }

    // 仅保存预制体上的初始穿戴与内装。容器形状归物品定义，每一件实物有自己的储物区。
    [DisallowMultipleComponent]
    public sealed class BackpackContainerController : MonoBehaviour
    {
        [SerializeField] private LoadoutItemDefinition containerItemDefinition;
        [SerializeField] private ContainerInitialContent[] contents = Array.Empty<ContainerInitialContent>();

        internal LoadoutItemDefinition BodyDefinition => containerItemDefinition;
        internal ContainerInitialContent[] InitialContents => contents ?? Array.Empty<ContainerInitialContent>();
    }
}
