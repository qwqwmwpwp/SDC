using System;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 字段路径沿用角色预制体与变体上的槽位覆盖。
    [Serializable]
    internal sealed class RoleSlotTemplate
    {
        public LoadoutSlotId slotId;
        public BackpackContainerController containerController;
        public LoadoutSlotRule rule;
        public LoadoutItemDefinition initialItem;
        public string initialItemId;
    }

    // 角色只接入一份库存。大厅直接读取模板，战场在激活角色之前绑定本局记录。
    [DefaultExecutionOrder(-65), DisallowMultipleComponent]
    public sealed class RoleLoadoutController : MonoBehaviour
    {
        [SerializeField] private LoadoutCatalog catalog;
        [SerializeField] private LoadoutSlotId selectedWeaponSlot = LoadoutSlotId.PrimaryWeapon1;
        [SerializeField] private RoleSlotTemplate[] slots = Array.Empty<RoleSlotTemplate>();

        public LoadoutCatalog Catalog => catalog;
        public LoadoutSetup Setup => new LoadoutSetup(catalog, selectedWeaponSlot, slots);
        public RoleInventory Inventory { get; private set; }

        public RoleInventory Attach(uint actorId, LoadoutKit kit, RoleInventory retained)
        {
            if (Inventory != null || (retained != null && kit != null))
                throw new InvalidOperationException("不能重复发放或绑定角色库存。");
            var value = retained ?? RoleInventory.Create(Setup, actorId, kit);
            if (value.ActorId != actorId || !value.IsAuthority || value.Catalog != catalog)
                throw new InvalidOperationException("本局库存与角色身份或物品目录不符。");
            Bind(value);
            return value;
        }

        public RoleInventory AttachReplica(uint actorId, LoadoutAudience audience, IWeaponSelection requests)
        {
            var value = new RoleInventory(Setup);
            value.BindReplica(actorId, audience, requests);
            Bind(value);
            return value;
        }

        private void Bind(RoleInventory value)
        {
            if (Inventory != null) throw new InvalidOperationException("角色已有库存。");
            value.Bind(isActiveAndEnabled);
            Inventory = value;
        }

        // 先解除旧实例的控制权。延迟销毁的旧组件不能再停用已被新角色接管的库存。
        public void Suspend(RoleInventory value)
        {
            if (Inventory != value || value == null || !value.CanSuspend)
                throw new InvalidOperationException("角色库存尚不能交还战场。");
            Inventory = null;
            value.Unbind();
        }

        private void OnEnable() => Inventory?.SetActive(true);
        private void OnDisable() => Inventory?.SetActive(false);
        private void OnDestroy()
        {
            Inventory?.Unbind();
            Inventory = null;
        }
    }
}
