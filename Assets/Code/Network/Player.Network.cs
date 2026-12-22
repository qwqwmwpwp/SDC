using Mirror;
using UnityEngine;

// 连接身份在激活前确定。行为槽位和动作计时仍由原有行为系统持有。
public partial class Player
{
    private MotionSync sync;
    private MotionState observed;
    private ControlState control;
    private ReactionDemand? receivedHit;
    private double stageReceived;
    private bool blockPending;

    internal uint NetId { get; private set; }
    internal byte Model { get; private set; }
    internal int BotIndex { get; private set; } = -1;
    internal bool IsBot => BotIndex >= 0;
    internal bool IsLocal { get; private set; }
    // 连接只在本局有效。编辑器重载地图时不能让 Unity 反序列化 Mirror 连接。
    [field: System.NonSerialized] internal NetworkConnectionToClient Owner { get; private set; }
    internal InventorySession Inventory { get; set; }
    internal CombatAuthority RemoteCombat { get; set; }
    internal int Faction => health.Faction;
    internal uint ControlVersion => control.Version;
    internal bool CanUseWeapon => isActiveAndEnabled && !IsDead && !blockPending &&
        !control.Blocked && !CurrentBehaviors.BlocksEquipment;
    internal bool Replica => sync?.Replica == true;
    internal bool PendingHandoff => sync?.PendingHandoff == true;
    internal Vector3 VisualOffset => sync?.VisualOffset ?? Vector3.zero;
    internal Vector3 AimDirection => Replica ? sync.Current.Aim :
        view == null || view.AimDirection == Vector3.zero ? transform.forward : view.AimDirection;
    internal Vector3 InteractionPosition => Owner != null && Replica ? sync.Current.Position : BodyPosition;
    private bool DrivesActions => NetId == 0 || IsLocal || (IsBot && MatchSession.IsServer);
    private MotionLimits Limits => new MotionLimits(walkSpeed, runSpeed, aimMovementSpeeds, acceleration,
        braking, directionalAcceleration, directionalBraking, turnRate, directionalTurnRate);

    internal void Configure(uint id, int bot, bool local, int faction, NetworkConnectionToClient owner, byte model)
    {
        NetId = id;
        Model = model;
        BotIndex = bot;
        IsLocal = local;
        Owner = owner;
        GetComponent<CharacterHealth>().SetFaction(faction);
    }

    private void PrepareNetwork()
    {
        if (NetId == 0 || !MatchSession.IsOnline) return;
        sync = new MotionSync(characterPhysics);
        observed = sync.Current;
        if (!DrivesActions) sync.SetReplica(true, observed);
        if (MatchSession.IsServer) health.Changed += PublishHealth;
    }

    private void OnDestroy()
    {
        if (health) health.Changed -= PublishHealth;
        ReleaseNetwork();
    }

    // 断线保留库存，角色真正退场时才解除库存订阅。
    internal void ReleaseNetwork()
    {
        CancelRemoteCombat();
        Inventory?.Dispose();
        Inventory = null;
    }

    private void CancelRemoteCombat()
    {
        RemoteCombat?.Cancel();
        RemoteCombat = null;
    }

    internal LifeState LifeSnapshot() => health.Snapshot(NetId);
    internal void ReceiveHealth(in LifeState life) => health.Receive(life);

    // 致死即时撤销权限。普通伤害只广播数值，反应取同一轮中真正获准的最强冲击。
    private void PublishHealth()
    {
        if (health.IsDead) PublishControl();
        else if (!blockPending && (stagger.TriggeredBy(health.PendingImpact) || knockdown.TriggeredBy(health.PendingImpact)))
        {
            blockPending = true;
            CancelWeaponInput();
        }
        NetworkServer.SendToAll(LifeSnapshot(), sendToReadyOnly: true);
    }

    internal void ReceiveReaction(in HitReaction hit)
    {
        if (!IsDead) receivedHit = new ReactionDemand(hit.Region, hit.Direction, hit.Lateral, hit.Heavy);
    }

    // 交接只替换实际占用的槽位。硬直保留下身，倒地期间客户端不自行判定起身空间。
    private BehaviorPlan ForcedPlan()
    {
        if (control.Full) return new BehaviorPlan(knockdown);
        return new BehaviorPlan(new BehaviorRequest(stagger, BehaviorParts.UpperBody), movement.Default, default);
    }

    private BehaviorOutput ReplicatedBody()
    {
        float elapsed = control.Elapsed + (float)(Time.timeAsDouble - stageReceived);
        var progress = new BodyProgress(control.Stage, control.FaceDown, control.Sequence, elapsed, control.Duration);
        return new BehaviorOutput(new AnimationDemand(progress: progress), capsule:
            control.Low ? CapsuleDemand.Lower : CapsuleDemand.Stand);
    }

    internal ControlState ControlSnapshot()
    {
        var state = control;
        state.Elapsed = output.Animation.Progress.Elapsed;
        return state;
    }

    // 仅在权限或实际阶段变化时可靠广播。上身硬直不能切断移动快照的连续性。
    private void PublishControl()
    {
        var progress = output.Animation.Progress;
        bool low = output.Capsule == CapsuleDemand.Lower ||
            (output.Capsule == CapsuleDemand.Keep && control.Low);
        bool stunned = stateMachine.Current.Upper == stagger;
        if (stunned || progress.Stage != BodyStage.Standing) blockPending = false;
        if (control.Stage == progress.Stage && control.Sequence == progress.Sequence &&
            control.Stagger == stunned && control.Dead == IsDead && control.Low == low) return;
        bool previous = control.Full;
        control = new ControlState
        {
            Version = control.Version + 1, Stage = progress.Stage, Sequence = progress.Sequence,
            Stagger = stunned, Dead = IsDead, FaceDown = progress.FaceDown, Low = low,
            Elapsed = progress.Elapsed, Duration = progress.Duration
        };

        BroadcastControl(previous != control.Full || control.Dead, Owner != null && !previous);
    }

    // 断开后由主机按零输入自然制动，仍能受击和死亡。重连时沿用本局实体和所有已结算的状态。
    // 若全身已经由主机接管，只替换连接，不重置倒地或起身进度。
    internal void SetRemoteOwner(NetworkConnectionToClient owner)
    {
        if (owner == null)
        {
            CancelRemoteCombat();
            Inventory.CloseWindow();
        }
        Owner = owner;
        if (control.Full)
        {
            sync.CancelHandoff();
            return;
        }
        control.Version++;
        BroadcastControl(true, false);
    }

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
            moveRules.Reset();
        }
        NetworkServer.SendToAll(new ControlChange { Id = NetId, Control = control, Motion = motion },
            sendToReadyOnly: true);
    }

    // 晚加入直接采用当前阶段和时间，不补播此前的射击与反应。
    internal void ReceiveInitial(in MotionState motion, in LifeState life, in ControlState state)
    {
        control = state;
        stageReceived = Time.timeAsDouble;
        observed = motion;
        sync.SetReplica(!state.Dead && (!IsLocal || state.Full), motion);
        health.Receive(life);
    }

    // 本人先在当前位置起势，只回传一次交接前的末帧。之后只接收主机已核准的强制运动。
    internal void ReceiveControl(ControlChange message)
    {
        var next = message.Control;
        if (next.Version <= control.Version || control.Dead) return;
        if (message.Motion.Epoch != sync.Current.Epoch)
        {
            var baseline = message.Motion;
            if (IsLocal && !control.Full && next.Full)
            {
                var last = CaptureMotion();
                NetworkClient.Send(new LastMovement { State = last });
                baseline.Position = last.Position;
                baseline.Yaw = last.Yaw;
                baseline.Velocity = last.Velocity;
                baseline.Supported = last.Supported;
            }
            sync.SetReplica(!next.Dead && (!IsLocal || next.Full), baseline);
            observed = baseline;
            moveRules.Reset();
            if (!next.Full) posture.Apply(CapsuleDemand.Stand);
        }
        control = next;
        stageReceived = Time.timeAsDouble;
        handoff.Invalidate();
        if (next.Blocked) CancelWeaponInput();
    }

    internal MotionState CaptureMotion() => sync.Capture(output.Motion, AimDirection, poseState.Phase);

    internal bool TrySampleMotion(out MotionState state)
    {
        state = CaptureMotion();
        if (!sync.ShouldSend(state)) return false;
        if (MatchSession.IsServer) sync.RecordSent(state);
        return true;
    }

    // 本地检测发生在模型求值后，必须引用屏幕上这次插值所用的时间，不能填最新收包时间。
    internal CombatContact DescribeContact(in BulletImpact hit) => new CombatContact
    {
        Target = NetId, Region = (byte)hit.Region, Point = hit.Point,
        MotionEpoch = observed.Epoch, SeenAt = observed.Time
    };

    internal Vector3 HitDisplacement(in CombatContact hit, double maxAge) =>
        sync.TryGetSentPosition(hit.MotionEpoch, hit.SeenAt, maxAge, out var position)
            ? transform.position - position : Vector3.zero;

    // 可靠射击附带开火物理步，先走普通移动校验。迟到的射击只能引用已经核准的轨迹，
    // 不能用随包位置直接平移枪口。画面上的枪焰仍在当前模型处播放。
    internal bool TryLocateShot(in MotionState shot, in WeaponShotOrigin model, out WeaponShotOrigin pose)
    {
        pose = default;
        AcceptMotion(shot);
        var latest = sync.Current;
        if (shot.Epoch != latest.Epoch || shot.Revision != latest.Revision ||
            !(shot.Time >= 0d && shot.Time <= latest.Time)) return false;
        Vector3 position = latest.Position;
        if (shot.Time < latest.Time && sync.TryGetSentPosition(shot.Epoch, shot.Time, 0.35, out var earlier))
            position = earlier;
        var offset = position - transform.position;
        var muzzle = model.Muzzle;
        muzzle.position += offset;
        pose = new WeaponShotOrigin(model.WeaponId, muzzle, model.Shoulder + offset, model.Effects);
        return true;
    }

    internal void AcceptMotion(MotionState state)
    {
        if (IsDead || control.Full || Owner == null) return;
        if (sync.ReceiveOwner(ref state, Limits, control.Blocked) == MotionResult.Correct)
            Owner.Send(new MovementCorrection { State = state });
    }

    internal void CorrectMotion(in MotionState state) => sync.Correct(state, Limits);
    internal void PushMotion(in MotionState state) => sync.Push(state);
    internal bool FinishHandoff(in MotionState state) => sync.FinishHandoff(state, Limits);
}
