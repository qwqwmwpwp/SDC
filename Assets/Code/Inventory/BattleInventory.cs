using System;
using System.Collections.Generic;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;
using UnityEngine;

// 随战场角色记录存活。首次建库消费出战清单，之后只接回本局已提交的库存。
internal sealed class BattleLoadout
{
    private LoadoutKit kit;
    private RoleLoadoutController.SuspendedLoadout stored;
    private List<FirearmRuntime> cooldowns;
    private bool attached;

    internal BattleLoadout(LoadoutKit kit) => this.kit = kit;

    internal void Attach(uint actorId, CharacterEquipment equipment)
    {
        if (attached) throw new InvalidOperationException("战场库存已经绑定。");
        if (stored != null)
        {
            stored.Resume(equipment.Role, actorId);
            equipment.ResumeCooldowns(cooldowns);
            stored = null;
            cooldowns = null;
        }
        else if (!equipment.Role.InitializeAuthority(actorId, out string error, kit))
            throw new InvalidOperationException(error);
        kit = null;
        attached = true;
    }

    internal void Suspend(CharacterEquipment equipment)
    {
        cooldowns = equipment.CaptureCooldowns();
        stored = equipment.Role.Suspend();
        attached = false;
    }
}

// 单机和主机共用的角色库存，统一管理开窗、拾取范围和本次开窗内的事务。
internal sealed class BattleInventory : ILoadoutConnection, IDisposable
{
    private const float SearchStep = .25f;
    private readonly Player player;
    private readonly BattleLoadout loadout;
    private readonly InventoryGround ground;
    private readonly float range;
    private InventoryGround.Pile pile;
    private readonly List<InventoryGround.Pile> nearby = new();
    private readonly List<InventoryGround.Pile> previous = new();
    private int lastRevision;
    private bool selected;
    private Vector3 lastSearchPosition;
    private LoadoutTransferSession transfers;
    private LocalLoadoutWindow window;
    private string active;
    private bool disposed;

    internal readonly RoleLoadoutController Role;
    internal bool IsOpen => active != null;
    internal bool HasNearbyLoot => !disposed && ground.HasLoot(player.InteractionPosition, range);
    public bool CanOpen => !disposed && CanAccess(player, Role);

    // 本机和远端都经此库存复核。远端由联机会话发送当前页，空来源表示强制关窗。
    internal event Action<string, LootSource, LootPage> GroundChanged;

    // 按角色已有的槽位和内格顺序查找，保险箱最后使用，预占与最终扣除由撤离流程控制。
    internal static bool TryFindPass(RoleLoadoutController role, out ItemId id)
    {
        id = ItemId.None;
        if (!role || !role.EnsureInitialized(out _)) return false;
        foreach (var item in role.EnumerateOwnedRootItems())
            if (item.ItemType.Name == RoleLoadoutController.ExtractionPassType)
            {
                id = item.ItemId;
                return true;
            }
        return false;
    }

    internal BattleInventory(Player player, InventoryGround ground, BattleLoadout loadout)
    {
        this.player = player;
        this.ground = ground;
        this.loadout = loadout;
        var equipment = RequireEquipment(player);
        Role = equipment.Role;
        loadout.Attach(player.ActorId, equipment);
        var backpack = player.GetComponent<LocalRoleBackpack>();
        range = backpack ? backpack.InteractionDistance : 3f;
    }

    internal bool CanSuspend => !disposed && !IsOpen && Role.CanSuspend;

    internal void Suspend()
    {
        if (!CanSuspend) throw new InvalidOperationException("正在交互的库存不能休眠。");
        loadout.Suspend(player.GetComponent<CharacterEquipment>());
    }

    // 角色装备和背包始终引用同一份库存。
    internal static RoleLoadoutController RequireRole(Player actor) => RequireEquipment(actor).Role;

    private static CharacterEquipment RequireEquipment(Player actor)
    {
        var equipment = actor.GetComponent<CharacterEquipment>();
        if (!equipment || !equipment.Role) throw new InvalidOperationException("对局角色缺少装备或库存。");
        return equipment;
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
        CheckAccess(force: true);
        // 本机由开窗事件撤销武器输入。远端不创建窗口，开关包同帧到达也要立即中断换弹。
        if (opening && active == session && !player.IsLocal) player.CancelWeaponInput();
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
        if (pile != null) pile.Source.Changed -= OnLootChanged;
        pile = null;
        selected = false;
        foreach (var item in nearby) ground.Release(item);
        nearby.Clear();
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

    // 每移动四分之一米或附近来源增减时重查。提交前仍逐次检查所选点是否已越界。
    internal void CheckAccess(bool force = false)
    {
        if (!IsOpen) return;
        if (!CanOpen)
        {
            string session = active;
            CloseWindow();
            GroundChanged?.Invoke(session, null, default);
            return;
        }
        var position = player.InteractionPosition;
        if (!force && pile != null && lastRevision == ground.Revision && InReach(position) &&
            (position - lastSearchPosition).sqrMagnitude < SearchStep * SearchStep)
            return;
        lastSearchPosition = position;
        int oldIndex = nearby.IndexOf(pile);
        previous.AddRange(nearby);
        ground.FindNearby(position, range, nearby);
        foreach (var item in previous) ground.Release(item);
        int oldCount = previous.Count;
        previous.Clear();
        lastRevision = ground.Revision;

        int index = nearby.IndexOf(pile);
        if (index < 0) selected = false;
        if (!selected) index = 0;
        // 取空只读来源后，仍可继续整理随身物品并拖到可写地面。
        if (pile != null && pile.Source.AccessPolicy == LootAccessPolicy.WithdrawalOnly && pile.Source.IsEmpty)
        {
            index = nearby.FindIndex(item => item.Source.AccessPolicy == LootAccessPolicy.ReadWrite);
            selected = true;
        }
        if (force || oldCount != nearby.Count || oldIndex != index || nearby[index] != pile)
            Select(nearby[index]);
    }

    private bool InReach(Vector3 position) => (position - pile.Position).sqrMagnitude <= range * range;

    // 以原页为基准翻页。移动、被抢先取空或重开窗口时旧请求不会落到新来源上。
    public void CycleLoot(string session, string source, bool forward)
    {
        if (active == null || session != active) return;
        CheckAccess();
        if (pile == null || source != pile.Source.Id || nearby.Count < 2) return;
        int index = (nearby.IndexOf(pile) + (forward ? 1 : nearby.Count - 1)) % nearby.Count;
        if ((nearby[index].Position - player.InteractionPosition).sqrMagnitude > range * range)
        {
            CheckAccess(force: true);
            return;
        }
        selected = true;
        Select(nearby[index]);
    }

    private void Select(InventoryGround.Pile next)
    {
        if (next != pile)
        {
            if (pile != null) pile.Source.Changed -= OnLootChanged;
            pile = next;
            pile.Source.Changed += OnLootChanged;
        }
        PublishGround();
    }

    private void OnLootChanged()
    {
        if (pile == null) return;
        if (pile.Source.IsEmpty || !InReach(player.InteractionPosition)) CheckAccess(force: true);
        else PublishGround();
    }

    // 其他玩家整理共享格子时也会收到变更，发布前再核对本人的访问范围。
    internal void PublishGround()
    {
        if (pile == null || !CanOpen || !InReach(player.InteractionPosition)) return;
        var page = new LootPage
        {
            Id = pile.Source.Id, Label = pile.Label, Index = nearby.IndexOf(pile), Count = nearby.Count
        };
        if (window != null) window.SetGround(active, pile.Source, page);
        else GroundChanged?.Invoke(active, pile.Source, page);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        CloseWindow();
    }
}
