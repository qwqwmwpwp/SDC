using System;
using System.Collections.Generic;
using RPG4.Backpack.Core;

namespace RPG4.Backpack.Items
{
    public sealed class MagazineStateSnapshot : IEquatable<MagazineStateSnapshot>
    {
        public IReadOnlyList<BackpackTag> Rounds { get; }
        public MagazineStateSnapshot(IEnumerable<BackpackTag> rounds)
        {
            if (rounds == null) throw new ArgumentNullException(nameof(rounds));
            var copy = new List<BackpackTag>();
            foreach (BackpackTag round in rounds)
            {
                if (copy.Count >= 256) throw new ArgumentException("弹匣状态超过256发。");
                WeaponDefinitionValidation.Tag(round, false, nameof(rounds));
                copy.Add(round);
            }
            Rounds = copy.AsReadOnly();
        }
        public bool Equals(MagazineStateSnapshot other)
        {
            if (other == null || Rounds.Count != other.Rounds.Count) return false;
            for (int i = 0; i < Rounds.Count; i++) if (!Rounds[i].Equals(other.Rounds[i])) return false;
            return true;
        }
        public override bool Equals(object obj) => Equals(obj as MagazineStateSnapshot);
        public override int GetHashCode()
        {
            int hash = 17;
            unchecked { foreach (BackpackTag round in Rounds) hash = hash * 31 + round.GetHashCode(); }
            return hash;
        }
    }

    public sealed class WeaponStateSnapshot : IEquatable<WeaponStateSnapshot>
    {
        public float Durability { get; }
        public BackpackTag ChamberAmmo { get; }
        public ulong ShotSequence { get; }
        public WeaponStateSnapshot(float durability, BackpackTag chamberAmmo, ulong shotSequence)
        {
            WeaponDefinitionValidation.Number(durability, 0f, nameof(durability));
            WeaponDefinitionValidation.Tag(chamberAmmo, true, nameof(chamberAmmo));
            Durability = durability; ChamberAmmo = chamberAmmo; ShotSequence = shotSequence;
        }

        // 弹匣与配件由物品树统一比较。
        public bool Equals(WeaponStateSnapshot other) => other != null && Durability.Equals(other.Durability)
            && ChamberAmmo == other.ChamberAmmo && ShotSequence == other.ShotSequence;
        public override bool Equals(object obj) => Equals(obj as WeaponStateSnapshot);
        public override int GetHashCode() => (Durability, ChamberAmmo, ShotSequence).GetHashCode();
    }
}
