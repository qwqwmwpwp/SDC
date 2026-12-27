using System;
using System.Collections.Generic;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;
using SDC.Events;
using static WorkshopEvents;

// 所有整备事件都以本次打开的窗口为来源。同一业务请求只有该窗口的控制器处理。
internal static class WorkshopEvents
{
    internal const string SelectWeapon = "Workshop.SelectWeapon";
    internal const string ChamberRound = "Workshop.ChamberRound";
    internal const string FillMagazine = "Workshop.FillMagazine";
    internal const string SelectPage = "Workshop.SelectPage";
    internal const string SwitchModel = "Workshop.SwitchModel";
    internal const string ModelChanged = "Workshop.ModelChanged";
    internal const string WeaponChanged = "Workshop.WeaponChanged";
    internal const string Failed = "Workshop.Failed";

    internal sealed class Weapon
    {
        internal readonly LoadoutSlotId? Slot;
        internal readonly string Name;
        internal readonly float Durability, MaxDurability;
        internal readonly int Rounds, Capacity;
        internal readonly bool Chambered;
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
            Rounds = mag?.RoundCount ?? 0;
            Capacity = mag?.Capacity ?? 0;
        }
    }
}

// 持有本地窗口和整备事务。只在手持相关的库存提交后重建武器显示。
internal sealed class WorkshopEquipment : IDisposable
{
    private readonly LocalProfile profile;
    private RoleInventory Role => profile.Role;
    private readonly object address;
    private readonly LocalLoadoutWindow window;
    private readonly List<EventSubscription> subscriptions = new(6);

    // 视图先订阅显示事件，控制器接通命令后即可推送初始手持状态。
    internal WorkshopEquipment(LocalProfile profile, object address)
    {
        this.profile = profile;
        this.address = address;
        window = new LocalLoadoutWindow(Role, address);
        var bus = EventBus.Global;
        try
        {
            window.Connect();
            subscriptions.Add(bus.SubscribeExclusive<LoadoutSlotId>(SelectWeapon, address, this, Select));
            subscriptions.Add(bus.SubscribeExclusive(ChamberRound, address, this, Chamber));
            subscriptions.Add(bus.SubscribeExclusive(FillMagazine, address, this, LoadMagazine));
            subscriptions.Add(bus.SubscribeExclusive<int>(SelectPage, address, this, OpenPage));
            subscriptions.Add(bus.SubscribeExclusive<int>(SwitchModel, address, this, ChangeModel));
            subscriptions.Add(bus.Subscribe<LoadoutCommitRecord>(LoadoutChannels.Committed, Role, this, RefreshWeapon));
            RefreshWeapon(null);
        }
        catch
        {
            // 频道冲突时只释放本次已经取得的订阅。
            Dispose();
            throw;
        }
    }

    // 无关的仓库和容器提交无需刷新手持栏。
    private void RefreshWeapon(LoadoutCommitRecord commit)
    {
        if (commit == null || Role.AffectsEquippedWeapon(commit))
            EventBus.Global.Publish(WeaponChanged, address, new Weapon(Role));
    }

    // 失败只提示当前整备窗口，成功时由库存提交带回实际状态。
    private void Notify(string reason) => EventBus.Global.Publish(Failed, address, reason);

    private void OpenPage(int page)
    {
        if ((uint)page < profile.Pages.Length) window.OpenWarehouse(profile.Pages[page]);
    }

    private void ChangeModel(int direction)
    {
        profile.StepModel(direction);
        EventBus.Global.Publish(ModelChanged, address, profile.Model);
    }

    private void Select(LoadoutSlotId slot)
    {
        if (!Role.TrySelectWeapon(slot, out string reason)) Notify(reason);
    }

    private void Chamber()
    {
        if (Role.TryGetCurrentWeapon(out var gun, out _) && !Role.TryChamberRound(gun.ItemId, out string reason))
            Notify(reason);
    }

    // 仅从随身容器中寻找未满的独立弹匣和兼容的散装子弹。
    private void LoadMagazine()
    {
        string error = null;
        foreach (var mag in Role.EnumerateOwnedRootItems())
        {
            if (mag.MagazineState == null) continue;
            int free = mag.MagazineState.Capacity - mag.MagazineState.RoundCount;
            if (free <= 0) continue;
            foreach (var ammo in Role.EnumerateOwnedRootItems())
            {
                var type = ammo.GetFragment<AmmoDefinitionFragment>();
                if (type == null || !type.AmmoType.MatchesTagExact(mag.MagazineState.Definition.AmmoType)) continue;
                if (Role.TryLoadMagazine(mag.ItemId, ammo.ItemId, Math.Min(free, ammo.StackCount), out error)) return;
            }
        }
        Notify(error ?? "请携带未满的独立弹匣和兼容的散装子弹");
    }

    internal void Refresh() => window.Refresh();

    public void Dispose()
    {
        foreach (var subscription in subscriptions) subscription.Dispose();
        window.Dispose();
        profile.Flush();
    }
}
