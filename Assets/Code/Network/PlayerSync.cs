using System;
using Mirror;
using RPG4.Backpack.Items;
using RPG4.Backpack.Equipment;
using UnityEngine;

// 每名联机角色只有一个同步端，连接可以更换，运动历史和本局实体由战场保留。
internal sealed class PlayerSync : ICharacterSync, IDisposable
{
    private MotionSync sync;
    private MotionState observed;
    private BodyHistory bodies;
    private ref ControlState control => ref Actor.Record.Life.Control;
    private CharacterHealth health;
    private int spawnFrame = -1;
    private double spawnStep;
    private uint spawnControl;

    internal OnlineSession Session { get; }
    internal uint Observation { get; set; }
    internal Player Actor { get; }
    internal NetworkConnectionToClient Owner { get; private set; }
    internal InventorySession Inventory { get; set; }
    internal CombatAuthority RemoteCombat { get; set; }
    internal uint ControlVersion => control.Version;
    // 角色第一次放行才建立运动端。临时停用脚本不会撤销已入场的生命和库存。
    internal bool HasEntered => sync != null;
    internal BodyHistory Bodies => bodies;
    public bool Replica => sync?.Replica == true;
    internal bool PendingHandoff => sync?.PendingHandoff == true;
    public IFirearmRequests Requests { get; private set; }
    public Vector3 InteractionPosition => sync != null && (Owner != null && Replica || control.Dead)
        ? sync.Current.Position : Actor.BodyPosition;
    public Vector3 VisualOffset => sync?.VisualOffset ?? Vector3.zero;
    public Vector3 ObservedAim => observed.Aim;
    public float ObservedPhase => observed.Phase;

    // 身份已经配置，但此时尚未激活模板，物理和装备在各自初始化时接入。
    internal PlayerSync(OnlineSession session, Player actor, NetworkConnectionToClient owner)
    {
        Session = session;
        Actor = actor;
        Owner = owner;
        if (actor.IsLocal && !session.IsServer)
        {
            var client = new CombatNetwork(this);
            Requests = client;
            actor.LocalShots = client;
        }
        actor.BindSync(this);
    }

    // 主机上的远端玩家与客机上的其他人从运动副本开始。
    public void Initialize(CharacterPhysics motor, CharacterHealth characterHealth)
    {
        health = characterHealth;
        sync = new MotionSync(motor, Session.IsServer);
        observed = sync.Current;
        if (!Actor.DrivesActions) sync.SetReplica(true, observed);
        if (Session.IsServer)
        {
            bodies = new BodyHistory();
            bodies.Record(observed, Actor);
            health.Changed += PublishHealth;
        }
    }

    // 断线只更换连接。实体真正退场时才释放生命监听与库存会话。
    public void Dispose()
    {
        if (health) health.Changed -= PublishHealth;
        Owner = null;
        CancelRemoteCombat();
        if (Actor) Actor.BindSync(null);
        Requests = null;
        Inventory?.Dispose();
        Inventory = null;
    }

    // 所有主机侧射击都从同一个行为回调广播，包括远端操作者。
    public void ShotCommitted(ItemId weapon) => CombatNetwork.BroadcastShot(this, weapon);

    // 撤销未决操作并释放原连接的去重记录。
    private void CancelRemoteCombat()
    {
        RemoteCombat?.Cancel();
        RemoteCombat = null;
    }

    // Mirror 发送时立即序列化部位数据，出生与受伤共用同一份格式。
    internal LifeState LifeSnapshot() => new LifeState
    {
        Id = Actor.ActorId, Health = Actor.Record.Life.Health, Damage = Actor.Record.Life.Damage,
        Direction = Actor.Record.Life.DeathDirection
    };

    // 直接应用主机生命结果，副本不重复计算受伤。
    internal void ReceiveHealth(in LifeState life) => health.ApplySnapshot(life.Health, life.Damage, life.Direction);

    // 死亡立即交接。非致死反应由角色处理，实际获准后才广播动作。
    private void PublishHealth()
    {
        if (health.IsDead) BroadcastControl(true, false);
        else Session.Server.Interest.Send(Actor.ActorId, LifeSnapshot());
    }

    // 已批准的反应交给角色按帧消费。
    internal void ReceiveReaction(in HitReaction hit) =>
        Actor.ReceiveReaction(new ReactionDemand(hit.Region, hit.Direction, hit.Lateral, hit.Strength));

    // 动作先于本帧的控制状态发送，保持可靠消息顺序。
    public void AfterActions(ReactionDemand? reaction, in ControlState previous)
    {
        if (reaction.HasValue)
        {
            // 局部受击表现发送失败不能截断击倒、硬直的控制交接。
            try { ActorMessages.React(this, reaction.Value); }
            catch (Exception error) { Debug.LogException(error, Actor); }
        }
        // 生命变化已在当帧独立交付。普通硬直只广播动作，不打断已有运动轨迹。
        if (!control.Dead && previous.Version != control.Version)
            BroadcastControl(previous.Full != control.Full, Owner != null && !previous.Full && control.Full);
    }

    // 保存这帧实际显示的插值端点，命中上报使用同一组端点。
    public MotionSnapshot Sample(out MotionTarget goal)
    {
        observed = sync.Sample();
        goal = observed.Goal;
        return observed.Observed;
    }

    // 房主看到的远端运动比真实刚体滞后一小段。该姿态只供视图和本地命中复核使用。
    public Pose? DisplayPose => Session.IsServer && Replica
        ? new Pose(observed.Position, Quaternion.Euler(0f, observed.Yaw, 0f)) : null;

    // 断开后由主机按零输入自然制动，仍能受击和死亡。重连时沿用本局实体和所有已结算的状态。
    // 若全身已经由主机接管，只替换连接，不重置倒地或起身进度。
    internal void SetRemoteOwner(NetworkConnectionToClient owner)
    {
        Owner = owner;
        if (owner == null)
        {
            CancelRemoteCombat();
            Inventory?.OwnerLeft();
        }
        if (control.Full)
        {
            sync.CancelHandoff();
            return;
        }
        control.Version++;
        BroadcastControl(true, false);
    }

    // 仅在运动控制权变化时建立新基线，死亡与生命数据原子发送。
    private void BroadcastControl(bool resetMotion, bool awaitHandoff)
    {
        var motion = CaptureMotion();
        if (resetMotion)
        {
            motion.Epoch++;
            motion.Sequence = motion.Revision = 0;
            motion.Phase = 0f;
            motion.Target = motion.Facing = Vector3.zero;
            sync.SetReplica(Owner != null && !control.Full, motion, awaitHandoff);
            observed = motion;
            Actor.ResetMovement(false);
        }
        bodies.Record(motion, Actor);
        var change = new ControlChange { Id = Actor.ActorId, Control = control, Motion = motion };
        if (control.Dead)
        {
            Session.Server.Interest.Send(Actor.ActorId, new DeathState { Change = change, Life = LifeSnapshot() });
            return;
        }
        Session.Server.Interest.Send(Actor.ActorId, change);
    }

    // 晚加入直接采用当前阶段和时间，不补播此前的射击与反应。
    internal void ReceiveInitial(in MotionState motion, in LifeState life, in ControlState state, bool waiting = false)
    {
        Actor.ReceiveControl(state, initial: true);
        observed = motion;
        sync.SetReplica(!state.Dead && (waiting || !Actor.IsLocal || state.Full), motion);
        ReceiveHealth(life);
    }

    // 存活时本人先在当前位置起势并回传一次末帧。死亡一律采用主机的运动基线。
    internal void ReceiveControl(ControlChange message)
    {
        var next = message.Control;
        if (next.Version <= control.Version || control.Dead) return;
        if (message.Motion.Epoch != sync.Current.Epoch)
        {
            var baseline = message.Motion;
            // 重连等待期间即使经历了倒地和起身，本人也仍是运动副本。
            bool driving = Actor.IsLocal && Session.CanPlay;
            if (driving && !Replica && !control.Full && next.Full && !next.Dead)
            {
                var last = CaptureMotion();
                NetworkClient.Send(new LastMovement { State = last });
                baseline.Position = last.Position;
                baseline.Yaw = last.Yaw;
                baseline.Velocity = last.Velocity;
                baseline.Supported = last.Supported;
            }
            sync.SetReplica(!next.Dead && (!driving || next.Full), baseline);
            observed = baseline;
            Actor.ResetMovement(!next.Full);
        }
        Actor.ReceiveControl(next);
    }

    // 副本保持最后核准值，操作者采集当前运动和姿态。
    internal MotionState CaptureMotion() => Replica
        ? sync.Current : sync.Capture(Actor.Motion, Actor.AimDirection, Actor.RaisePhase);

    // 出生包也是旁观者可见的合法采样点，首次普通广播前就能核对静止目标。
    internal MotionState SpawnMotion()
    {
        // 尸体从主机致死基线开始。重发旧副本不能刷新既有观察者的历史时效。
        if (Actor.IsDead) return sync.Current;
        // 多个观察者同帧进入或升频时共用当前样本，避免每人挤掉一格命中历史。
        // 远端副本随时可能收到新上报，始终取最新核准值。物理步或控制权改变后重新采集。
        var state = sync.Current;
        if (!Replica && (spawnFrame != Time.frameCount || spawnStep != Time.fixedTimeAsDouble ||
            spawnControl != control.Version))
        {
            state = CaptureMotion();
            spawnFrame = Time.frameCount;
            spawnStep = Time.fixedTimeAsDouble;
            spawnControl = control.Version;
        }
        bodies.Record(state, Actor);
        return state;
    }

    // 仅记录实际通过发送筛选的快照。
    internal bool TrySampleMotion(out MotionState state)
    {
        state = CaptureMotion();
        bool changingPosture = Actor.BodyProgress.Stage is BodyStage.Falling or BodyStage.GettingUp;
        if (!sync.ShouldSend(state, changingPosture)) return false;
        if (Session.IsServer) bodies.Record(state, Actor);
        return true;
    }

    // 精确记录实际显示的两个端点。丢包或按接收者降频时，中间广播样本未必曾被该客机使用。
    internal CombatContact DescribeContact(in BulletImpact hit) => new CombatContact
    {
        Target = Actor.ActorId, Region = (byte)hit.Region, Point = hit.Point, MotionEpoch = observed.Epoch,
        First = observed.Sequence, Last = observed.Fraction > 0f ? observed.NextSequence : observed.Sequence,
        Fraction = observed.Fraction
    };

    // 只用已经核准的运动和枪械定义校准。枪口表现可以完全不存在。
    internal bool TryLocateShot(in CombatShotRequest request, FirearmRuntime gun, double age,
        out WeaponShotOrigin pose)
    {
        pose = default;
        if (!Replica || Owner == null || control.Blocked || Actor.IsDead ||
            !sync.TryShooter(request.Motion, out var position, out float yaw, out var priorAim, out float elapsed) ||
            !(Mathf.Abs(request.Sight.sqrMagnitude - 1f) < .001f)) return false;
        pose = CombatBody.ShoulderPose(gun, position, yaw, request.Sight);
        return CombatHitValidator.PlausibleAim(priorAim, elapsed, pose, request, age);
    }

    // 只在拥有者能驱动运动时受理新样本。
    internal void AcceptMotion(MotionState state)
    {
        if (Actor.IsDead || control.Full || Owner == null) return;
        var result = sync.ReceiveOwner(ref state, new MotionLimits(Actor), control.Blocked);
        if (result == MotionResult.Correct) Owner.Send(new MovementCorrection { State = state });
        if (result != MotionResult.Accept) return;
        Actor.Record.Position = state.Position;
        Actor.Record.Velocity = state.Velocity;
        Actor.Record.Yaw = state.Yaw;
    }

    // 本人沿历史轨迹应用主机纠偏。
    internal void CorrectMotion(in MotionState state) => sync.Correct(state, new MotionLimits(Actor));
    internal void PushMotion(in MotionState state) => sync.Push(state);
    // 仅存活击倒允许应用旧控制期最后的位置。
    internal bool FinishHandoff(in MotionState state) =>
        !Actor.IsDead && !control.Dead && sync.FinishHandoff(state, new MotionLimits(Actor));
}
