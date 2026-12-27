using System.Collections.Generic;
using System.Collections.ObjectModel;
using RPG4.Backpack.Core;

namespace RPG4.Backpack.Items
{
    /// <summary>保存弹匣的有序弹种和数据版本。</summary>
    public sealed class MagazineItemState
    {
        private readonly RuntimeItem owner;
        private readonly List<BackpackTag> rounds = new List<BackpackTag>();
        private readonly ReadOnlyCollection<BackpackTag> readOnlyRounds;
        public IReadOnlyList<BackpackTag> Rounds => readOnlyRounds;
        public int RoundCount => rounds.Count;
        public int Capacity => Definition.Capacity;
        public MagazineDefinitionFragment Definition => owner.GetFragment<MagazineDefinitionFragment>();

        internal MagazineItemState(RuntimeItem owner, bool initialize)
        {
            this.owner = owner;
            readOnlyRounds = rounds.AsReadOnly();
            if (initialize)
                for (int i = 0; i < Definition.InitialRoundCount; i++) rounds.Add(Definition.InitialAmmoType);
        }

        // 从工作副本取出首发并推进弹匣及父物品版本。
        internal BackpackTag RemoveFirst()
        {
            BackpackTag ammo = rounds[0];
            rounds.RemoveAt(0);
            owner.AdvanceStateRevision(true);
            return ammo;
        }

        internal void AddRounds(BackpackTag ammo, int count)
        {
            for (int i = 0; i < count; i++) rounds.Add(ammo);
            owner.AdvanceStateRevision(false);
        }

        internal void ApplyRuntime(IReadOnlyList<BackpackTag> values)
        {
            rounds.Clear();
            for (int i = 0; i < values.Count; i++) rounds.Add(values[i]);
            owner.AdvanceStateRevision(false);
        }
    }

    // 持有枪械随物品保存的耐久、膛内弹、装配和射击序号。
    public sealed class WeaponItemState
    {
        private readonly RuntimeItem owner;
        public WeaponDefinitionFragment Definition => owner.GetFragment<WeaponDefinitionFragment>();
        public float Durability { get; private set; }
        public BackpackTag ChamberAmmo { get; private set; }
        public ulong ShotSequence { get; private set; }
        public RuntimeItem Magazine => owner.Assembly.GetChild(ItemAssemblySlots.Magazine);
        public IReadOnlyDictionary<WeaponAttachmentSlot, RuntimeItem> Attachments
        {
            get
            {
                var view = new Dictionary<WeaponAttachmentSlot, RuntimeItem>();
                RuntimeItem muzzle = owner.Assembly.GetChild(ItemAssemblySlots.Muzzle);
                if (muzzle != null) view.Add(WeaponAttachmentSlot.Muzzle, muzzle);
                return new ReadOnlyDictionary<WeaponAttachmentSlot, RuntimeItem>(view);
            }
        }

        internal WeaponItemState(RuntimeItem owner)
        {
            this.owner = owner;
            Durability = Definition.MaxDurability;
        }

        // 仅用于初始化或事务工作副本。装填成功后保留原耐久和射击序号。
        internal bool TryChamber(ItemManifestCatalog catalog)
        {
            if (!FirearmAmmoRules.CanChamber(this, catalog)) return false;
            ApplyRuntime(Durability, Magazine.MagazineState.RemoveFirst(), ShotSequence);
            return true;
        }

        // 写入已校验的枪械数据并推进版本。
        internal void ApplyRuntime(float durability, BackpackTag chamberAmmo, ulong sequence)
        {
            Durability = durability;
            ChamberAmmo = chamberAmmo;
            ShotSequence = sequence;
            owner.AdvanceStateRevision(true);
        }
    }
}
