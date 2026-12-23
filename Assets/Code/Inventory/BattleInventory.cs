using System;
using RPG4.LoadoutTemplate;
using UnityEngine;

// 单机和主机共用的角色库存，统一管理开窗、拾取范围和本次开窗内的事务。
internal sealed class BattleInventory : ILoadoutConnection, IDisposable
{
    private const float SearchStep = .25f;
    private readonly Player player;
    private readonly InventoryGround ground;
    private readonly float range;
    private InventoryGround.Pile pile;
    private Vector3 lastSearchPosition;
    private LoadoutTransferSession transfers;
    private LocalLoadoutWindow window;
    private string active;
    private bool disposed;

    internal readonly RoleLoadoutController Role;
    internal bool IsOpen => active != null;
    public bool CanOpen => !disposed && CanAccess(player, Role);

    // 本机窗口直接订阅来源。无本机窗口时通知观察者，空来源表示强制关窗。
    internal event Action<string, LootSource> GroundChanged;

    internal BattleInventory(Player player, LoadoutKit kit, InventoryGround ground)
    {
        this.player = player;
        this.ground = ground;
        Role = RequireRole(player);
        if (!Role.InitializeAuthority(player.ActorId, out string error, kit)) throw new InvalidOperationException(error);
        var backpack = player.GetComponent<LocalRoleBackpack>();
        range = backpack ? backpack.InteractionDistance : 3f;
        if (player.IsLocal && backpack) backpack.Bind(Role, this);
    }

    // 角色装备和背包始终引用同一份库存。
    internal static RoleLoadoutController RequireRole(Player actor)
    {
        var equipment = actor.GetComponent<CharacterEquipment>();
        if (!equipment || !equipment.Role) throw new InvalidOperationException("对局角色缺少装备或库存。");
        return equipment.Role;
    }

    internal static bool CanAccess(Player actor, RoleLoadoutController role) =>
        actor && actor.isActiveAndEnabled && !actor.IsDead && role && role.isActiveAndEnabled && role.EnsureInitialized(out _);

    // 主机收到选槽申请时复核占用。即使空槽回退到同一支枪，改选本身也会中断旧操作。
    internal bool TrySelectWeapon(LoadoutSlotId slot)
    {
        if (disposed || IsOpen || !player.CanUseWeapon) return false;
        var previous = Role.SelectedWeaponSlot;
        if (!Role.TrySelectWeapon(slot, out _)) return false;
        if (previous != Role.SelectedWeaponSlot) player.Combat?.RevokeAction();
        return true;
    }

    // 同一会话重复开窗时重发来源，保留已经完成的请求记录。
    public void Open(LocalLoadoutWindow localWindow, string session)
    {
        if (disposed) return;
        bool opening = active != session;
        if (opening)
        {
            CloseWindow();
            active = session;
            transfers = new LoadoutTransferSession(Role, session);
        }
        window = localWindow;
        var previous = pile;
        CheckAccess();
        // 本机由开窗事件撤销武器输入。远端不创建窗口，开关包同帧到达也要立即中断换弹。
        if (opening && active == session && !player.IsLocal) player.CancelWeaponInput();
        if (pile != null && pile == previous) PublishGround();
    }

    public void Close(string session)
    {
        if (active == session) CloseWindow();
    }

    // 断线只结束当前访问，角色的装备与已提交的交易仍然保留。
    internal void CloseWindow()
    {
        var closing = window;
        string session = active;
        window = null;
        active = null;
        transfers = null;
        ReleaseGround();
        closing?.Close(session);
    }

    // 本机提交可同步完成，回执仍按原会话和请求号投递。
    public void Submit(string session, LoadoutDropIntent intent)
    {
        var result = Transfer(session, intent);
        if (result != null) window?.Complete(session, intent.RequestId, result.Code, result.Message);
    }

    // 提交时按当前位置复核，只从当前可访问的来源解析端点。
    internal LoadoutOperationOutcome Transfer(string session, LoadoutDropIntent intent)
    {
        if (active != session || transfers == null) return null;
        CheckAccess();
        if (active != session) return null;
        return transfers.Submit(intent, pile.Source);
    }

    // 范围重叠时每移动四分之一米重选一次，越界立即切换。
    internal void CheckAccess()
    {
        if (!IsOpen) return;
        if (!CanOpen)
        {
            string session = active;
            CloseWindow();
            GroundChanged?.Invoke(session, null);
            return;
        }
        var position = player.InteractionPosition;
        if (pile != null && InReach(position) && (position - lastSearchPosition).sqrMagnitude < SearchStep * SearchStep)
            return;
        lastSearchPosition = position;
        var nearest = ground.Acquire(position, range, pile);
        if (nearest == pile) return;
        ReleaseGround();
        pile = nearest;
        if (window == null) pile.Source.Changed += PublishGround;
        PublishGround();
    }

    private bool InReach(Vector3 position) => (position - pile.Position).sqrMagnitude <= range * range;

    // 其他玩家整理共享格子时也会收到变更，发布前再核对本人的访问范围。
    internal void PublishGround()
    {
        if (pile == null || !CanOpen || !InReach(player.InteractionPosition)) return;
        if (window != null) window.SetGround(active, pile.Source);
        else GroundChanged?.Invoke(active, pile.Source);
    }

    private void ReleaseGround()
    {
        if (pile == null) return;
        pile.Source.Changed -= PublishGround;
        ground.Release(pile);
        pile = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        CloseWindow();
    }
}
