using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    public enum CellFeedback { Normal = 0, Hovered = 1, Allowed = 2, Blocked = 3 }

    public readonly struct PlacementPreview
    {
        public PlacementPreview(bool allowed, Vector2Int origin, Vector2Int size)
        { Allowed = allowed; Origin = origin; Size = size; }
        public bool Allowed { get; }
        public Vector2Int Origin { get; }
        public Vector2Int Size { get; }
    }

    public readonly struct LoadoutDropIntent
    {
        public LoadoutDropIntent(int requestId, string sourceContainerId,
            string targetContainerId, string itemId, string targetItemId, Vector2Int sourceOrigin,
            Vector2Int origin, Vector2Int targetItemOrigin, int sourceVersion, int targetVersion, bool? rotated = null)
        {
            RequestId = requestId; SourceContainerId = sourceContainerId; TargetContainerId = targetContainerId;
            ItemId = itemId; TargetItemId = targetItemId; SourceOrigin = sourceOrigin; Origin = origin;
            Rotated = rotated; TargetItemOrigin = targetItemOrigin; SourceVersion = sourceVersion; TargetVersion = targetVersion;
        }
        public int RequestId { get; }
        public string SourceContainerId { get; }
        public string TargetContainerId { get; }
        public string ItemId { get; }
        public string TargetItemId { get; }
        public Vector2Int SourceOrigin { get; }
        public Vector2Int Origin { get; }
        public Vector2Int TargetItemOrigin { get; }
        public int SourceVersion { get; }
        public int TargetVersion { get; }
        public bool? Rotated { get; }
        public bool IsSwap => !string.IsNullOrEmpty(TargetItemId);
    }
}
