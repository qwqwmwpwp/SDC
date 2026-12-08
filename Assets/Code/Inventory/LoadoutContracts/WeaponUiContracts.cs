using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutContracts
{
    public enum WeaponOperationKind { ExchangeMagazine, ExchangeAttachment, LoadMagazine, ExchangeAssembly }

    /// <summary>只携带身份和意图；交换时 CandidateItemId=None 表示卸下。来源始终为角色装备控制器公开的事件键。</summary>
    public readonly struct WeaponOperation
    {
        public WeaponOperation(int requestId, WeaponOperationKind kind, ItemId targetItemId,
            ItemId candidateItemId = default, int count = 0, WeaponAttachmentSlot slot = WeaponAttachmentSlot.Muzzle,
            string assemblySlotId = null)
        { RequestId = requestId; Kind = kind; TargetItemId = targetItemId; CandidateItemId = candidateItemId; Count = count; Slot = slot; AssemblySlotId = assemblySlotId; }
        public int RequestId { get; }
        public WeaponOperationKind Kind { get; }
        public ItemId TargetItemId { get; }
        public ItemId CandidateItemId { get; }
        public int Count { get; }
        public WeaponAttachmentSlot Slot { get; }
        public string AssemblySlotId { get; }
    }

    public readonly struct WeaponOperationResult
    {
        public WeaponOperationResult(int requestId, ItemId targetItemId, bool success, string error)
        { RequestId = requestId; TargetItemId = targetItemId; Success = success; Error = error; }
        public int RequestId { get; }
        public ItemId TargetItemId { get; }
        public bool Success { get; }
        public string Error { get; }
    }

    public sealed class WeaponUiItem
    {
        public WeaponUiItem(ItemId itemId, string name, Sprite icon, int count = 1)
        { ItemId = itemId; Name = name; Icon = icon; Count = count; }
        public ItemId ItemId { get; }
        public string Name { get; }
        public Sprite Icon { get; }
        public int Count { get; }
    }

    public enum WeaponUiActionStage { None, Started, MagazineCommitted, Chambered, Completed, Cancelled }

    public sealed class WeaponHudSnapshot
    {
        public WeaponHudSnapshot(WeaponUiItem item, int chamberCount, int magazineRounds, int magazineCapacity,
            float durability, float maxDurability, WeaponUiActionStage actionStage, double actionStartTime, float actionDuration,
            int nonEmptyCompatibleMagazineCount = 0, int looseAmmoCount = 0, string fireMode = null, string statusSummary = null)
        {
            Item = item; ChamberCount = chamberCount; MagazineRounds = magazineRounds; MagazineCapacity = magazineCapacity;
            Durability = durability; MaxDurability = maxDurability; ActionStage = actionStage;
            ActionStartTime = actionStartTime; ActionDuration = actionDuration;
            NonEmptyCompatibleMagazineCount = nonEmptyCompatibleMagazineCount; LooseAmmoCount = looseAmmoCount;
            FireMode = fireMode;
            StatusSummary = statusSummary;
        }
        public WeaponUiItem Item { get; }
        public int ChamberCount { get; }
        public int MagazineRounds { get; }
        public int MagazineCapacity { get; }
        public float Durability { get; }
        public float MaxDurability { get; }
        public WeaponUiActionStage ActionStage { get; }
        public double ActionStartTime { get; }
        public float ActionDuration { get; }
        public int NonEmptyCompatibleMagazineCount { get; }
        public int LooseAmmoCount { get; }
        public string FireMode { get; }
        public string StatusSummary { get; }
    }
}
