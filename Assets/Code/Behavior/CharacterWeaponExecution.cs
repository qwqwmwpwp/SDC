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

// 本地弹道和远端命中复核只提供接触结果。伤害必须等待整发提交成功。
internal interface IShotPath
{
    BulletImpacts Resolve(CharacterHealth health, in WeaponShotOrigin origin, in WeaponShot shot);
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
    internal IFirearmRequests Requests => sync?.Requests;
    private WeaponEmitter emitter;
    private List<BulletImpact> predictedHits;
    private FirearmRuntime pending;
    private bool sustained;
    private int frame = -1;
    private Ray sight;
    private CharacterInputPipeline source;
    internal bool HasActionPose { get; private set; }
    internal bool AwaitingShoulder => pending != null && frame < 0;

    // 绑定角色已有的视角、装备、姿态与可选同步端。
    internal CharacterWeaponExecution(Player actor, CharacterInputControl controls,
        CharacterEquipment equipment, CharacterHealth health, CharacterPoseState pose, ICharacterSync sync)
    {
        this.actor = actor;
        this.controls = controls;
        this.equipment = equipment;
        this.health = health;
        mount = actor.WeaponMount;
        this.pose = pose;
        this.sync = sync;
    }

    // 当次启用期间只有具备模型表现能力的角色才能采集本机射线。
    internal void Enable(bool hasActionPose) => HasActionPose = hasActionPose;

    // 停用先撤回本帧未提交的枪口采样。
    internal void Disable()
    {
        HasActionPose = false;
        ClearPending();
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
    internal void Queue(FirearmRuntime weapon, bool continued)
    {
        ClearPending();
        pending = weapon;
        sustained = continued;
    }

    // 抵肩并成功应用姿势后才申请本帧观察射线。
    internal bool PrepareSight(bool presented)
    {
        if (!AwaitingShoulder || !AllowsAction(pending) || !presented || !pose.IsShouldered || !CanAim) return false;
        frame = Time.frameCount;
        return true;
    }

    // 记录最后一个有效视角，镜头反馈也使用该来源。
    internal void SetSight(CharacterInputPipeline pipeline, Ray line)
    {
        if (frame != Time.frameCount || !AllowsAction(pending)) return;
        source = pipeline;
        sight = line;
    }

    // 本地帧末先取走资格，库存或伤害回调即使触发换装也不能重复执行。
    internal bool CommitLocal(FrameToken token, out double recoveryEnd)
    {
        recoveryEnd = 0;
        if (frame != Time.frameCount || !source || !source.AllowsShotCommit || !token.IsRunning) return false;
        var action = pending;
        var observer = source;
        ClearPending();
        if (!AllowsAction(action) || !equipment.TryCaptureShot(action.ItemId, out var origin) ||
            !Submit(action, origin, this, null, sustained, out var shot, out recoveryEnd)) return false;
        if (!token.IsRunning) return true;
        if (AllowsAction(action) && mount) mount.Kick();
        var shoulder = observer && observer.isActiveAndEnabled ? observer.View.Shoulder : null;
        if (shoulder && shoulder.isActiveAndEnabled) shoulder.AddShotRecoil(shot.RecoilPitch, shot.RecoilYaw);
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
        if (actor.IsAuthority)
        {
            sync?.ShotCommitted(shot.WeaponId);
            impacts.ApplyDamage();
        }
        if (mount && mount.isActiveAndEnabled)
        {
            if (report.HasValue) mount.PlayRemoteShot(origin);
            else mount.PlayShot(origin, false);
        }
        return true;
    }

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

    // 清除跨帧扳机和本帧视线，保留已经提交的结果。
    internal void ClearPending()
    {
        pending = null;
        frame = -1;
        source = null;
    }
}
