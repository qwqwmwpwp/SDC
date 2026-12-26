using Mirror;
using RPG4.LoadoutTemplate;
using UnityEngine;

// 请求中只携带角色和操作意图。物品内容、格子版本和武器状态始终由主机生成。
internal struct InventoryStateMessage : NetworkMessage
{
    public uint Actor;
    public LoadoutReplica State;
}

internal struct InventoryShotMessage : NetworkMessage
{
    public uint Actor;
    public LoadoutShotDelta Shot;
}

internal struct InventoryRefreshRequest : NetworkMessage
{
    public uint Actor;
}

internal struct InventorySelectRequest : NetworkMessage
{
    public uint Actor, Control;
    public ulong Request;
    public LoadoutSlotId Slot;
}

// 无论同槽、改选还是拒绝，都确认已处理的请求及最终库存版本。实际持枪只读库存。
internal struct InventorySelectionResult : NetworkMessage
{
    public uint Actor;
    public ulong Request;
    public long Revision;
}

internal struct InventoryWindowRequest : NetworkMessage
{
    public uint Actor;
    public string Session;
    public bool Open;
}

internal struct InventoryGroundMessage : NetworkMessage
{
    public uint Actor;
    public string Session;
    public bool Closed;
    public GroundLootValue Ground;
    public LootPage Page;
    public ulong[] Reserved;
}

internal struct InventoryCycleRequest : NetworkMessage
{
    public uint Actor;
    public string Session, Source;
    public bool Forward;
}

internal struct InventoryReceipt : NetworkMessage
{
    public uint Actor;
    public string Session;
    public int Request;
    public LoadoutResultCode Code;
    public string Reason;
}

internal struct InventoryTransferRequest : NetworkMessage
{
    public uint Actor;
    public string Session;
    public int Request, SourceVersion, TargetVersion;
    public string Source, Target, Item, TargetItem;
    public Vector2Int From, To, Previous;
    public bool Rotated;

    // 仅传递网格位置、实例编号和客户端实际看到的两端版本，禁止传递目标玩家或物品副本。
    public InventoryTransferRequest(uint actor, string session, LoadoutDropIntent intent)
    {
        Actor = actor;
        Session = session;
        Request = intent.RequestId;
        SourceVersion = intent.SourceVersion;
        TargetVersion = intent.TargetVersion;
        Source = intent.SourceContainerId;
        Target = intent.TargetContainerId;
        Item = intent.ItemId;
        TargetItem = intent.TargetItemId;
        From = intent.SourceOrigin;
        To = intent.Origin;
        Previous = intent.TargetItemOrigin;
        Rotated = intent.Rotated ?? false;
    }

    public LoadoutDropIntent Intent => new LoadoutDropIntent(Request, Source, Target, Item,
        TargetItem, From, To, Previous, SourceVersion, TargetVersion, Rotated);
}
