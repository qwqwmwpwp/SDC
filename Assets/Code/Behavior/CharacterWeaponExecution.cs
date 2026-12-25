using System.Collections.Generic;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using UnityEngine;
using UnityEngine.SceneManagement;

// 只有操作者预测端发送操作。命中列表只在本次 SendShot 调用期间有效。
internal interface IFirearmRequests
{
    bool CanRequest { get; }
    void SendReload(ItemId weapon, ulong request, bool cancel);
    void SendShot(ulong request, in WeaponShot shot, in WeaponShotOrigin origin,
        Ray sight, Vector3 forward, IReadOnlyList<BulletImpact> hits);
}

// 本地或远端路径提供接触结果，并在主机实际结算后通知本发操作者。
internal interface IShotPath
{
    BulletImpacts Resolve(CharacterHealth health, in WeaponShotOrigin origin, in WeaponShot shot);
    void ConfirmHit(ShotOutcome outcome);
}

// 行为授权后排队等待抵肩，最终模型姿态和射线都必须来自当前帧。
internal sealed class CharacterWeaponExecution : IShotPath
{
    private readonly Player actor;
    private readonly CharacterInputControl controls;
    private readonly CharacterEquipment equipment;
    private readonly CharacterHealth health;
    private readonly CharacterWeaponMount mount;
    private readonly CharacterPoseState pose;
    private readonly ICharacterSync sync;
    private readonly CharacterView view;
    internal IFirearmRequests Requests => sync?.Requests;
    private WeaponEmitter emitter;
    private List<BulletImpact> predictedHits;
    private (FirearmRuntime gun, ShotTrigger trigger, bool sustained) pending;
    private int frame = -1;
    private Ray sight;
    internal bool AwaitingShoulder => pending.gun != null && frame < 0;

    // 相机在帧末读取最终姿态，不提前消耗扳机或枪械操作资格。
    internal bool IsMuzzleBlocked()
    {
        if (!pose.IsShouldered || !AllowsWeapon || !mount || !mount.TryCaptureShot(out var origin)) return false;
        emitter ??= new WeaponEmitter();
        return emitter.IsMuzzleBlocked(actor.gameObject.scene.GetPhysicsScene(), origin, actor.transform, actor.Faction);
    }

    // 绑定角色已有的视角、装备、姿态与可选同步端。
    internal CharacterWeaponExecution(Player actor, CharacterInputControl controls,
        CharacterEquipment equipment, CharacterHealth health, CharacterPoseState pose, ICharacterSync sync, CharacterView view)
    {
        this.actor = actor;
        this.controls = controls;
        this.equipment = equipment;
        this.health = health;
        mount = actor.WeaponMount;
        this.pose = pose;
        this.sync = sync;
        this.view = view;
    }

    // 选槽待确认只限制开火、换弹，不阻止继续移动、瞄准和改选。
    internal bool CanAim => controls.AllowsWeapon && !health.IsDead && mount && mount.SupportsAim;
    internal bool AllowsWeapon => actor.CanUseWeapon && health && health.isActiveAndEnabled &&
        (!actor.DrivesActions || controls.AllowsWeapon) && actor.Inventory?.IsOpen != true;

    // 申请、交接与最终提交共用同一武器身份和权限规则。
    internal bool AllowsAction(FirearmRuntime gun) => gun != null && AllowsWeapon && !controls.ActionRevoked &&
        equipment && equipment.isActiveAndEnabled && equipment.CurrentWeapon == gun &&
        equipment.Role && equipment.Role.isActiveAndEnabled && !equipment.Role.SelectionPending &&
        (equipment.Role.IsAuthority || Requests?.CanRequest == true);

    // 单击可跨帧等到抵肩。已经准备的射击最多只有本帧一次提交机会。
    internal void Queue(FirearmRuntime gun, ShotTrigger trigger, bool continued)
    {
        pending = (gun, trigger, continued);
        frame = -1;
    }

    // 抵肩并成功应用姿势后才申请本帧观察射线。
    internal bool PrepareSight(bool presented)
    {
        if (!AwaitingShoulder || !presented || !pose.IsShouldered || !CanAim || !AllowsAction(pending.gun)) return false;
        frame = Time.frameCount;
        return true;
    }

    // 本地帧末先取走资格，库存或伤害回调即使触发换装也不能重复执行。
    internal bool CommitLocal(FrameToken token, out double recoveryEnd)
    {
        recoveryEnd = 0;
        if (frame != Time.frameCount || !token.IsRunning) return false;
        var (action, originalTrigger, sustained) = pending;
        ClearPending();
        if (!view.TryGetShotSight(originalTrigger, out sight) || !token.IsRunning ||
            !AllowsAction(action) || !equipment.TryCaptureShot(action.ItemId, out var origin) ||
            !ShotAim.MuzzleInFront(origin.Muzzle.position - origin.Shoulder, sight.direction) ||
            !Submit(action, origin, this, null, sustained, out var shot, out recoveryEnd)) return false;
        if (!token.IsRunning) return true;
        // 已经完成扣弹与结算，反馈异常不应影响本次成功回执和后续规划。
        try
        {
            if (AllowsAction(action) && mount) mount.Kick();
            view.ApplyShotRecoil(shot.RecoilPitch, shot.RecoilYaw);
        }
        catch (System.Exception error) { Debug.LogException(error, actor); }
        return true;
    }

    // 本机、AI 和远端共用提交点。整发先消费库存，随后按目标结算；全空也不撤销已提交的一发。
    internal bool Submit<T>(FirearmRuntime gun, in WeaponShotOrigin origin, T path, ReportedRound? report,
        bool continued, out WeaponShot shot, out double recoveryEnd) where T : IShotPath
    {
        shot = default;
        recoveryEnd = 0;
        if (!AllowsAction(gun) || origin.WeaponId != gun.ItemId ||
            !gun.TryCommit(equipment.FirearmInventory, Time.timeAsDouble, continued, report, out shot, out recoveryEnd))
            return false;
        var impacts = path.Resolve(health, origin, shot);
        var outcome = ShotOutcome.None;
        if (actor.IsAuthority)
        {
            // 先通知旁观端播放这发，避免致死消息先卸下武器。表现发送失败也要结算已扣弹的命中。
            try { sync?.ShotCommitted(shot.WeaponId); }
            catch (System.Exception error) { Debug.LogException(error, actor); }
            outcome = impacts.ApplyDamage();
        }
        if (mount && mount.isActiveAndEnabled)
        {
            try
            {
                if (report.HasValue) mount.PlayRemoteShot(origin);
                else mount.PlayShot(origin, false);
            }
            catch (System.Exception error) { Debug.LogException(error, mount); }
        }
        if (outcome != ShotOutcome.None)
        {
            try { path.ConfirmHit(outcome); }
            catch (System.Exception error) { Debug.LogException(error, actor); }
        }
        return true;
    }

    void IShotPath.ConfirmHit(ShotOutcome outcome) => ShotFeedback.Publish(actor, outcome);

    // 只有预测射击需要收集逐颗命中，单机和主机直接汇总。
    BulletImpacts IShotPath.Resolve(CharacterHealth shooter, in WeaponShotOrigin origin, in WeaponShot shot)
    {
        var hits = actor.IsAuthority ? null : predictedHits ??= new List<BulletImpact>(shot.PelletCount);
        var scene = shooter.gameObject.scene.GetPhysicsScene();
        emitter ??= new WeaponEmitter();
        try
        {
            var impacts = emitter.Trace(scene, origin, sight, shooter.transform, shooter.Faction, shot, hits, out var forward);
            if (hits != null)
                Requests.SendShot(equipment.FirearmInventory.RequestId, shot, origin, sight, forward, hits);
            return impacts;
        }
        finally { hits?.Clear(); }
    }

    // 一并清除跨帧扳机及本帧提交资格，保留已经结算的结果。
    internal void ClearPending()
    {
        pending = default;
        frame = -1;
    }
}
