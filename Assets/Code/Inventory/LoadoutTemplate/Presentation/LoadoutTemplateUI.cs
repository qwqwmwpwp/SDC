using System;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    public enum LoadoutEquipmentSlotId
    {
        Helmet = (int)LoadoutSlotId.Helmet,
        BodyArmor = (int)LoadoutSlotId.BodyArmor,
        SecondaryWeapon = (int)LoadoutSlotId.SecondaryWeapon,
        MeleeWeapon = (int)LoadoutSlotId.MeleeWeapon,
        PrimaryWeapon1 = (int)LoadoutSlotId.PrimaryWeapon1,
        PrimaryWeapon2 = (int)LoadoutSlotId.PrimaryWeapon2
    }

    [Serializable]
    public sealed class LoadoutSlotBinding
    {
        public LoadoutEquipmentSlotId slotId = LoadoutEquipmentSlotId.Helmet;
        public LoadoutSlotUI view;
    }

    /// <summary>按角色槽位将只读更新分派到已接线的面板。</summary>
    [DisallowMultipleComponent]
    public sealed class LoadoutTemplateUI : MonoBehaviour
    {
        [SerializeField] private string ownerKey = "local-player";
        [Tooltip("四个容器面板，每个面板包含容器本体槽和内部格子。")]
        [SerializeField] private ContainerUI[] containers = new ContainerUI[4];
        [Tooltip("六个装备槽，依次配置头盔、胸甲、副武器、近战武器和两个主武器槽。")]
        [SerializeField] private LoadoutSlotBinding[] slots =
        {
            new LoadoutSlotBinding { slotId = LoadoutEquipmentSlotId.Helmet },
            new LoadoutSlotBinding { slotId = LoadoutEquipmentSlotId.BodyArmor },
            new LoadoutSlotBinding { slotId = LoadoutEquipmentSlotId.SecondaryWeapon },
            new LoadoutSlotBinding { slotId = LoadoutEquipmentSlotId.MeleeWeapon },
            new LoadoutSlotBinding { slotId = LoadoutEquipmentSlotId.PrimaryWeapon1 },
            new LoadoutSlotBinding { slotId = LoadoutEquipmentSlotId.PrimaryWeapon2 }
        };
        [SerializeField] private GameObject roleAddress;
        [SerializeField] private Sprite[] emptySlots;

        private void Awake()
        {
            foreach (var entry in slots)
            {
                if (entry == null || !entry.view) continue;
                int index = (int)entry.slotId - (int)LoadoutEquipmentSlotId.Helmet;
                entry.view.SetEquipment(entry.slotId, emptySlots != null && (uint)index < emptySlots.Length
                    ? emptySlots[index] : null);
            }
        }
        internal object Route => roleAddress != null ? (object)roleAddress : string.Intern(ownerKey);
        internal void UseLocalRoute(GameObject address) => roleAddress = address;
        public LoadoutWindowSession Session { get; private set; }

        // 大厅和战斗各自确定实际手持槽，界面统一处理六个槽的描边。
        public void SetHeld(LoadoutSlotId? slot)
        {
            foreach (var binding in slots)
                if (binding?.view != null) binding.view.SetHeld((LoadoutSlotId)binding.slotId == slot);
        }

        // 切换会话时释放旧视图，同一会话只更新消息中提供的端点。
        internal void Apply(LoadoutWindowState update)
        {
            if (!ReferenceEquals(Session, update.Session))
            {
                Disconnect();
                Session = update.Session;
            }
            if (Session == null || update.Slots == null) return;
            foreach (LoadoutRoleBinding binding in update.Slots)
            {
                if (binding.SlotId.HasStorage())
                {
                    foreach (ContainerUI view in containers ?? Array.Empty<ContainerUI>())
                        if (view != null && view.ContainerType == binding.SlotId.Layout().Container)
                            view.BindDisplay(Session, binding.Storage, binding.Item);
                }
                else foreach (LoadoutSlotBinding slot in slots ?? Array.Empty<LoadoutSlotBinding>())
                    if (slot?.view != null && (int)slot.slotId == (int)binding.SlotId)
                        slot.view.BindDisplay(Session, binding.Item);
            }
        }

        // 释放窗口持有的显示数据与局部拖动。
        internal void Disconnect()
        {
            GetComponent<LoadoutDragController>()?.CancelDrag();
            foreach (ContainerUI view in containers ?? Array.Empty<ContainerUI>()) view?.Disconnect();
            foreach (LoadoutSlotBinding slot in slots ?? Array.Empty<LoadoutSlotBinding>()) slot?.view?.Disconnect();
            Session = null;
        }

        // 确认路由、容器和装备槽的配置没有歧义。
        public bool ValidateConfiguration(out string error)
        {
            error = null;
            if (!roleAddress && string.IsNullOrWhiteSpace(ownerKey))
            { error = "请配置窗口的角色地址或本地路由标识。"; return false; }
            if ((containers?.Length ?? 0) > 4 || (slots?.Length ?? 0) > 6)
            { error = "UI 管理器配置四个容器面板和六个装备槽。"; return false; }
            int kinds = 0;
            foreach (ContainerUI container in containers ?? Array.Empty<ContainerUI>())
            {
                if (container == null) continue;
                int kind = (int)container.ContainerType;
                if (kind < 1 || kind > 4 || (kinds & (1 << kind)) != 0)
                { error = "四个容器面板必须使用互不重复的有效类别。"; return false; }
                kinds |= 1 << kind;
            }
            int ids = 0;
            var views = new System.Collections.Generic.HashSet<LoadoutSlotUI>();
            foreach (LoadoutSlotBinding binding in slots ?? Array.Empty<LoadoutSlotBinding>())
            {
                if (binding == null) continue;
                int id = (int)binding.slotId;
                if (!LoadoutSlots.IsKnown((LoadoutSlotId)id) || ((LoadoutSlotId)id).HasStorage() || (ids & (1 << id)) != 0
                    || (binding.view != null && !views.Add(binding.view)))
                { error = "六个装备槽的类别和视图引用必须各自唯一。"; return false; }
                ids |= 1 << id;
            }
            return true;
        }
    }
}
