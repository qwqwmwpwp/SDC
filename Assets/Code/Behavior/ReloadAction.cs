using System;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;

// 角色的一次换弹。枪械只提供参数，已交换的弹匣与膛内弹只从库存读取。
internal sealed class ReloadAction
{
    private enum Stage { Started, MagazineCommitted, Chambered, Ended }
    private readonly CharacterFirearmInventory inventory;
    private readonly FirearmRuntime gun;
    private readonly ItemId original, selected;
    private readonly double start;
    private readonly ulong request;
    private readonly IFirearmRequests prediction;
    private readonly Action<ItemId, ulong, bool> reply;
    private Stage stage;
    internal bool Running => stage != Stage.Ended;
    internal float Phase { get; private set; }

    // 只读申请，不预占弹匣。空膛可以直接使用当前弹匣上膛。
    internal static bool Available(FirearmRuntime gun, IFirearmInventory inventory) =>
        FirearmAmmoRules.CanChamber(gun.Item.WeaponState, inventory.Catalog) || inventory.HasCompatibleMagazine(gun.Item);

    // 权威端选匣并锁定身份。预测端只发送意愿，完成与否由原申请的回执决定。
    internal static ReloadAction Begin(FirearmRuntime gun, CharacterFirearmInventory inventory, double now,
        IFirearmRequests prediction, ulong request = 0, Action<ItemId, ulong, bool> reply = null)
    {
        ItemId selected = ItemId.None;
        if (inventory.IsAuthority)
        {
            if (!inventory.TrySelectReloadMagazine(gun.Item, out selected) &&
                !FirearmAmmoRules.CanChamber(gun.Item.WeaponState, inventory.Catalog)) return null;
        }
        else
        {
            if (prediction?.CanRequest != true) return null;
            request = inventory.NextRequest();
            prediction.SendReload(gun.ItemId, request, false);
        }
        return new ReloadAction(gun, inventory, selected, now, request, prediction, reply);
    }

    // 固定换弹起点和原弹匣，防止中途替换后向错误弹匣提交。
    private ReloadAction(FirearmRuntime gun, CharacterFirearmInventory inventory, ItemId selected, double now,
        ulong request, IFirearmRequests prediction, Action<ItemId, ulong, bool> reply)
    {
        this.gun = gun;
        this.inventory = inventory;
        this.selected = selected;
        this.request = request;
        this.prediction = prediction;
        this.reply = reply;
        original = gun.Item.WeaponState.Magazine?.ItemId ?? ItemId.None;
        start = now;
    }

    // 库存回调可能在本次调用内打断动作。每次提交后重读身份，不能继续推进已退出的动作。
    internal void Advance(double now)
    {
        if (!Running) return;
        var definition = gun.Item.WeaponState.Definition;
        Phase = (float)Math.Min(1d, (now - start) / definition.ReloadDuration);
        if (!inventory.IsAuthority) return;
        if (stage == Stage.Started && Phase >= definition.ReloadCommitFraction)
        {
            if (!Installed(original) || selected.IsValid && !inventory.TryExchangeMagazine(gun.ItemId, selected, out _))
            {
                Cancel();
                return;
            }
            if (!Running) return;
            stage = Stage.MagazineCommitted;
        }
        if (stage == Stage.MagazineCommitted && Phase >= definition.ChamberFraction)
        {
            if (!Installed(selected.IsValid ? selected : original) ||
                gun.Item.WeaponState.ChamberAmmo.IsEmpty && !inventory.TryChamberRound(gun.ItemId, out _))
            {
                Cancel();
                return;
            }
            if (!Running) return;
            stage = Stage.Chambered;
        }
        if (Phase >= 1f) End(true);
    }

    // 每个提交点都检查枪内弹匣身份。
    private bool Installed(ItemId expected) => (gun.Item.WeaponState.Magazine?.ItemId ?? ItemId.None) == expected;

    // 仅原枪、原操作能结束本次换弹。回执本身不再产生取消申请。
    internal bool Resolve(ItemId weapon, ulong id, bool completed)
    {
        if (!Running || id == 0 || id != request || weapon != gun.ItemId) return false;
        End(completed);
        return true;
    }

    // 主动中断不回滚已提交的库存事务。
    internal void Cancel()
    {
        if (!Running) return;
        End(false);
        prediction?.SendReload(gun.ItemId, request, true);
    }

    // 先关闭动作，再向对应操作者回复一次结果。
    private void End(bool completed)
    {
        stage = Stage.Ended;
        reply?.Invoke(gun.ItemId, request, completed);
    }
}
