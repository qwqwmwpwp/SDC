using System;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;
using SDC.Events;

// 持有本次打开的仓库窗口和整备事务，视图只接收实际手持的显示值。
internal sealed class WorkshopEquipment : IDisposable
{
    internal sealed class Weapon
    {
        internal readonly LoadoutSlotId? Slot;
        internal readonly string Name;
        internal readonly float Durability, MaxDurability;
        internal readonly int Rounds, Capacity;
        internal readonly bool Chambered, CanChamber;
        internal readonly string GunId;
        internal bool IsGun => GunId != null;

        internal Weapon(RoleInventory role)
        {
            var entry = role.CurrentWeaponEntry(out var slot);
            if (entry == null) return;
            Slot = slot;
            Name = entry.Definition.DisplayName;
            var gun = entry.RuntimeItem;
            if (gun?.WeaponState == null) return;
            GunId = entry.Id;
            var state = gun.WeaponState;
            var mag = state.Magazine?.MagazineState;
            Durability = state.Durability;
            MaxDurability = state.Definition.MaxDurability;
            Chambered = !state.ChamberAmmo.IsEmpty;
            CanChamber = FirearmAmmoRules.CanChamber(state, role.ManifestCatalog);
            Rounds = mag?.RoundCount ?? 0;
            Capacity = mag?.Capacity ?? 0;
        }
    }

    private readonly LocalProfile profile;
    private readonly RoleInventory role;
    private readonly LootSource[] pages;
    private readonly LocalLoadoutWindow window;
    private EventSubscription commits;

    // 领取待领物品可能换绑档案。窗口、操作和提交监听都使用领取后的同一份库存。
    internal WorkshopEquipment(LocalProfile profile, object address)
    {
        this.profile = profile;
        role = profile.Role;
        pages = profile.Pages;
        window = new LocalLoadoutWindow(role, address);
    }

    // 页面先接管本次窗口，再连接并显示初始状态。初始化中途失败也能由页面统一释放。
    internal void Connect(Action<Weapon> showWeapon)
    {
        window.Connect();
        commits = EventBus.Global.Subscribe<LoadoutCommitRecord>(LoadoutChannels.Committed, role, this, commit =>
        {
            if (commit.AffectsEquippedWeapon) showWeapon(new Weapon(role));
        });
        showWeapon(new Weapon(role));
    }

    internal void OpenPage(int page)
    {
        if ((uint)page < pages.Length) window.OpenWarehouse(pages[page]);
    }

    internal string ChangeModel(int direction)
    {
        profile.StepModel(direction);
        return profile.Assets.ModelName(profile.Model);
    }

    // 只返回失败原因，成功时由提交记录刷新手持状态。
    internal string Select(LoadoutSlotId slot) =>
        role.TrySelectWeapon(slot, out string reason) ? null : reason;

    // 读取当前实际手持的实物，提交时由库存复核同一把枪。
    internal string Chamber()
    {
        var gun = role.CurrentWeaponEntry()?.RuntimeItem;
        return gun != null && !role.TryChamberRound(gun.ItemId, out string reason) ? reason : null;
    }

    internal string FillMagazines() => role.TryFillSpareMagazines(out string reason) ? null : reason;

    internal void Refresh() => window.Refresh();

    public void Dispose()
    {
        commits.Dispose();
        window.Dispose();
        profile.Flush();
    }
}
