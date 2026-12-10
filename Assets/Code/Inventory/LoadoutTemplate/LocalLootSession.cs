using System;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    /// <summary>校验本地拾取会话的距离、角色及来源有效性。</summary>
    public sealed class LocalLootSession : IDisposable
    {
        private readonly LootSource source;
        private readonly RoleLoadoutController role;
        private readonly Transform actor;
        private readonly Transform anchor;
        private readonly float distance;
        private readonly LoadoutWindowSession windowSession;
        private bool disposed;

        private LocalLootSession(LootSource source, RoleLoadoutController role, Transform actor,
            Transform anchor, float distance, LoadoutWindowSession windowSession)
        {
            this.source = source;
            this.role = role;
            this.actor = actor;
            this.anchor = anchor;
            this.distance = distance;
            this.windowSession = windowSession;
        }

        public bool IsAccessible => !disposed && windowSession.IsActive && source.IsActive
            && role != null && role.isActiveAndEnabled && !role.NetworkManaged
            && WithinDistance(actor, anchor, distance);

        // 检查角色、物资来源与当前交互距离。
        public static bool CanOpen(LootSource source, RoleLoadoutController role, Transform actor,
            Transform anchor, float distance, out string error)
        {
            error = null;
            if (source == null || !source.IsActive || role == null || role.NetworkManaged || !role.isActiveAndEnabled)
            {
                error = "本地战利品来源或角色无效。";
                return false;
            }
            if (!WithinDistance(actor, anchor, distance))
            {
                error = "距离战利品过远。";
                return false;
            }
            return role.EnsureInitialized(out error);
        }

        // 记录本次合法会话的来源、观察者与交互点。
        public static bool TryOpen(LootSource source, RoleLoadoutController role, Transform actor,
            Transform anchor, float distance, LoadoutWindowSession windowSession,
            out LocalLootSession result, out string error)
        {
            result = null;
            if (!CanOpen(source, role, actor, anchor, distance, out error)) return false;
            if (windowSession == null || !windowSession.IsActive)
            {
                error = "玩家背包尚未连接。";
                return false;
            }
            result = new LocalLootSession(source, role, actor, anchor, distance, windowSession);
            return true;
        }

        public void Dispose()
        {
            disposed = true;
        }

        private static bool WithinDistance(Transform actor, Transform anchor, float distance) =>
            actor != null && anchor != null && actor.gameObject.scene == anchor.gameObject.scene
            && (actor.position - anchor.position).sqrMagnitude <= Mathf.Clamp(distance, .1f, 20f) * Mathf.Clamp(distance, .1f, 20f);
    }
}
