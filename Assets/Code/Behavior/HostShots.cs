using System;
using System.Collections.Generic;
using RPG4.Backpack.Equipment;

// 房主直接提交本地这一发，使用插值后的显示姿态，不创建网络请求或重复消费库存。
internal sealed class HostShots : ILocalShotSink
{
    private readonly Player source;

    internal HostShots(Player source) => this.source = source;

    public BulletImpacts Resolve(ulong request, in WeaponShot shot, in WeaponShotOrigin reference,
        in ShotLine line, IReadOnlyList<BulletImpact> hits)
    {
        if (hits.Count == 0 || !line.AllowsMuzzle(reference)) return default;
        // 弹药限定每发最多 32 颗。保持落空的下标，让复核和本机散布一致。
        Span<CombatContact> pellets = stackalloc CombatContact[shot.PelletCount];
        pellets.Clear();
        for (int i = 0; i < hits.Count; ++i)
        {
            var hit = hits[i];
            if (hit.Target.TryGetComponent(out Player target))
                pellets[hit.Pellet] = new CombatContact
                {
                    Target = target.ActorId, Region = (byte)hit.Region, Point = hit.Point
                };
        }

        using var round = new BattleShot(source, line, shot, pellets);
        var actors = source.BattleActors;
        for (int i = 0; actors != null && i < actors.Count; ++i)
        {
            var actor = actors[i];
            if (!round.Accepts(actor) || actor.IsDead) continue;
            var displayed = actor.DisplayPose;
            var feet = displayed?.position ?? actor.InteractionPosition;
            if (!round.Scene.InRange(feet)) continue;
            float yaw = (displayed?.rotation ?? actor.transform.rotation).eulerAngles.y;
            var body = new CombatBody(feet, yaw, actor.BodyProgress, actor.GaitSettings);
            round.Scene.Add(actor, body);
            round.AcceptTarget(actor, body);
        }
        return round.Resolve(reference);
    }
}
