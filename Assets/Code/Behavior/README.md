# 角色行为系统

[Player.CurrentBehaviors](../Player.cs) 返回当前[槽位](BehaviorSlots.cs)的副本。上下身指向同一非空实例时，该行为占用全身，每轮只推进一次。下一轮的 [BehaviorPlan](BehaviorPlan.cs) 只表示已获准的申请。

## 谁驱动角色

| 运行位置 | 行为来源 |
| --- | --- |
| 本机玩家、单机或主机控制的 AI | [玩家输入](../Input/PlayerInputPipeline.cs)或[敌人输入](../Input/EnemyInputPipeline.cs)驱动完整规划 |
| 主机上的远端玩家 | 规划器只处理击倒、硬直和移动补位。普通运动由客机上报，开火与换弹由 [CombatAuthority](../Network/CombatAuthority.cs) 复核 |
| 客机上的其他角色 | 没有普通规划器，按运动快照和主机控制状态表现 |

[控制交接](../Network/Player.Network.cs)优先于普通计划。击倒至起身由主机接管全身。死亡跳过普通竞争，直接进入 [DeathBehavior](DeathBehavior.cs)。

## 从申请到执行

本机玩家的普通计划在帧末形成，下次更新时交接。

| 时机 | 调用与结果 |
| --- | --- |
| 本帧末 | 各角色完成 `LateUpdate` 后，[CharacterPlanPhase](CharacterPlanPhase.cs) 调用 `Player.FinishFrame`。存活且已提交的角色按输入与待处理冲击规划下一轮。客机角色受主机强制控制时跳过普通规划。 |
| 下次 `Update` | [交接器](CharacterPlanHandoff.cs)交出计划。先查死亡，再由[状态机](BehaviorStateMachine.cs)依次退出、续接、进入。首次启用或恢复时，缺少下身计划才用默认输入补判。 |
| `UpdateActive` | 采集最新输入，处理上轮获准且仍有效的选槽，再推进上身和独立下身。`Present` 更新姿态，[CharacterView](../Camera/CharacterView.cs) 刷新视线。 |
| `LateUpdate` | 模型求值后采样姿势并复核待发射击，仍有效的帧才标记为已提交。 |

`FixedUpdate` 独立取最近的运动目标，死亡或运动副本跳过主动驱动。瞄准横移时，上身可指定朝向和速度，下身保留实时移动方向。[速度请求](MovementRequest.cs)留空沿用下身选择，显式给零表示停步。

## 谁能打断谁

[规划器](BehaviorPlanner.cs)先对运行中的行为调用 `Evaluate`，在槽位副本上释放自然结束的行为。完整候选顺序为 **击倒 → 硬直 → 武器动作 → 瞄准**。已预留的部位不能重复申请。抢占仍在运行的行为须通过各冲突者的 `CanBeInterruptedBy`。空闲下身由 [MoveBehavior](MoveBehavior.cs) 补齐。

[硬直](InjuryBehavior.cs)只占上身，可被[击倒](KnockdownBehavior.cs)打断，普通武器动作不能抢占。倒地期间再受击仍扣血，倒地进度继续。卧地期满还要检查起身空间。

## 开火与换弹

- [AttackBehavior](AttackBehavior.cs) 以 `WeaponOrder` 绑定武器实例。进入或续接时查 `IsValid`，执行时查 `CanContinue`。撤销后本轮不重新竞争。
- [CharacterWeaponExecution](CharacterWeaponExecution.cs) 在抵肩且本帧姿态有效时允许采集视线。提交前复核输入源、武器和帧令牌。[CharacterEquipment](../Inventory/CharacterEquipment.cs) 取得实际枪口后开火。换枪、停用或致死都可能让旧请求失效。
- [FirearmActionState](../Inventory/WeaponRuntime/FirearmActionState.cs) 按动作进度换匣、上膛。主机通过 `CombatAuthority.TickReload` 推进远端换弹。中断时保留已提交的弹药变化。

## 接入普通行为

继承 [BehaviorBase](BehaviorBase.cs)，在 `Player.Awake` 为每个角色创建实例，按执行端和申请顺序注册。

1. `Evaluate` 只读条件，用 `BehaviorRequest` 声明所需部位。`Restart` 可让同一实例退出再进入。
2. `Enter` 初始化，`Continue` 更新获准参数，`Update` 输出本帧需求，`Exit` 释放状态。一次性操作获准后再消费。
3. 检查正常续接、被打断和获准后失效。停用会撤销旧帧与待交付计划，未进入的申请不会收到 `Exit`。
