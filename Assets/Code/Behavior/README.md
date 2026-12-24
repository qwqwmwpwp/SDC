# 角色行为与帧时序

[Player.CurrentBehaviors](../Player.cs) 返回当前[槽位](BehaviorSlots.cs)的副本。上下身指向同一非空实例时，该行为占用全身，每轮只推进一次。下一轮的 [BehaviorPlan](BehaviorPlan.cs) 只表示已获准的申请。

## 谁驱动角色

| 运行位置 | 行为来源 |
| --- | --- |
| 本机玩家、单机或主机控制的 AI | [玩家输入](../Input/PlayerInputPipeline.cs)或[敌人输入](../Input/EnemyInputPipeline.cs)驱动完整规划 |
| 主机上的远端玩家 | 普通运动由客机上报。主机处理击倒、硬直、移动补位和换弹续接，远端开火按请求逐发复核 |
| 客机上的其他角色 | 按运动快照和主机控制状态表现，没有普通规划器，`Player.Combat` 为空 |

[控制交接](../Network/PlayerSync.cs)优先于普通计划。击倒至起身由主机接管全身。死亡跳过普通竞争，直接进入 [DeathBehavior](DeathBehavior.cs)。

## 从申请到执行

下表按本机角色正常运行的一帧排列，括号内为脚本执行顺序。开火、选槽等一次性请求随计划交接，移动方向和视向使用本轮采样。

| 时机 | 调用与结果 |
| --- | --- |
| `Player.Update`（−5） | [交接器](CharacterPlanHandoff.cs)交出上轮计划。先查死亡和强制控制，再由[状态机](BehaviorStateMachine.cs)退出、续接、进入。首次启用或恢复时，缺少下身计划才用默认输入补判。 |
| `UpdateActive` | 先排除已撤销的选槽，再采集输入、执行有效选槽、推进上下身。移动用预读的水平视向。行为决定 `UsesAimCamera`，`Present` 提交姿态需求后，[CharacterView](../Camera/CharacterView.cs) 刷新本机镜头，按需取画面中心射线。AI 提供世界目标和观察线。 |
| Animator 求值 | [武器约束](../Animation/Rig/WeaponAimConstraint.cs) 用本帧胸口与枪托位置求瞄准方向，再由手臂 IK 跟随握点。 |
| `Player.LateUpdate`（−5） | 采样最终姿势，复核待发射击并取真实枪口。帧令牌仍有效就标记本轮已提交，即使没有开枪。 |
| [ShoulderCameraRig.LateUpdate](../Camera/ShoulderCameraRig.cs)（−4） | 正常帧只刷新准星和受阻提示。晚入场、菜单接管或死亡等未求值的帧在此补刷镜头。同一帧不能重复推进换肩、开镜或后坐恢复。 |
| [CharacterPlanPhase](CharacterPlanPhase.cs)（+1） | 所有角色完成上述提交后，`FinishFrame` 用合并输入和待处理冲击规划下一轮。死亡、强制控制或未完成提交时跳过普通规划。 |
| 背包（+5）与武器 HUD（+10） | 读取提交后的库存与[战斗状态](CharacterCombatStatus.cs)。 |

`FixedUpdate` 独立取最近的运动目标，死亡或运动副本跳过主动驱动。瞄准横移时，上身可指定朝向和速度，下身保留实时移动方向。[速度请求](MovementRequest.cs)留空沿用下身选择，显式给零表示停步。

## 输入源接入与替换

1. 继承 [CharacterInputPipeline](../Input/CharacterInputPipeline.cs)，按[预制体配置](../../PrefabsAndData/README.md#角色配置)登记。战场在激活角色前调用 `Bind`，此时不能依赖 `Awake` 已执行。检查身份及所需场景引用，不适用时返回 `false`。本机玩家从 `CharacterInputSetup.Camera` 取得镜头，敌人从 `PatrolPoints` 取得本局路线。
2. [CharacterInputControl](../Input/CharacterInputControl.cs) 按槽位顺序合并输入。`Collect` 只改自己负责的字段，保留前序管线的阻断。每轮重新提供观察意图。扳机和视线可来自不同管线，`AllowsShotCommit` 应只读。已挂载的来源停用时要主动撤销武器输入。
3. 用 `Player.Input.SourceAt` 查询槽位。角色存活且由本机驱动时，可用 `TryReplace` 接入同一角色根节点上的来源，传 `null` 卸下。返回成功且来源改变后，旧输入和视线立即失效，下次采集使用新来源。当前任一槽位变化都会撤销**整组武器操作**，包括其他来源发起的换弹。联机控制权保持不变。

**验收**　抵肩前点按开火再松开，条件持续满足时应只发一枪。等待期间换源，旧请求应取消。若冲击已进入计划，下一轮硬直仍应接管上身。另见[已知边界](../../../Docs/Project.md#角色改动的验证边界)。

## 谁能打断谁

[规划器](BehaviorPlanner.cs)先对运行中的行为调用 `Evaluate`，在槽位副本上释放自然结束的行为。完整候选顺序为 **击倒 → 硬直 → 武器动作 → 瞄准**。已预留的部位不能重复申请。抢占仍在运行的行为须通过各冲突者的 `CanBeInterruptedBy`。空闲下身由 [MoveBehavior](MoveBehavior.cs) 补齐。

[硬直](InjuryBehavior.cs)只占上身，可被[击倒](KnockdownBehavior.cs)打断，普通武器动作不能抢占。倒地期间再受击仍扣血，倒地进度继续。卧地期满还要检查起身空间。

## 开火与换弹

- **申请与撤销。** [AttackBehavior](AttackBehavior.cs) 用 `WeaponOrder` 绑定原枪，获准开火时同时保留原扳机来源。进入或续接查 `IsValid`，执行查 `CanContinue`。改选当帧由 [CharacterCombat](CharacterCombat.cs) 撤旧枪动作，保留改选意图。开包即撤武器输入，同帧关包也不能恢复旧请求。
- **本机提交。** 点射可跨帧等到抵肩。[武器执行](CharacterWeaponExecution.cs) 在姿态有效后请求本帧视线，帧末复核扳机源、视线源、帧令牌、枪械身份及枪口相对胸口的朝向。提交成功才反馈本发后坐。
- **近距射击。** 举枪和本发射击共用同一条视线。[准星查询](../Camera/ReticleTarget.cs)提供动画目标。[弹道](../Physics/HitscanBullet.cs)在帧末同步碰撞体，先查胸口到枪口的首个阻挡，畅通时再沿视线重查目标。通常从枪口向目标汇聚，目标过近、落到枪口后方或偏角过大时沿视线平行发射。阈值集中在 [ShotAim](../Physics/ShotAim.cs)。
- **受阻提示。** [WeaponEmitter](../Inventory/WeaponEmitter.cs) 在同帧同枪开火后复用本发阻挡结果，其余符合条件的帧只预查枪管段。换枪、撤销输入或换弹时隐藏[红叉](../../../Docs/Camera.md#沿画面定位)。
- **远端提交。** [CombatAuthority](../Network/CombatAuthority.cs) 校准请求和历史枪口后走 `CharacterCombat.SubmitRemote`。主机核准整发并扣弹，再[逐颗复核](../Network/CombatHitValidator.cs)。本机与主机共用枪管阻挡查询、方向、横向偏差及散布判据，主机还要复核历史位置、部位与遮挡。合法落空仍消耗弹药。
- **换弹。** 主机收到远端请求后用 `BeginRemoteReload` 启动。与本机一样，由 `AttackBehavior.Update` 推进 [ReloadAction](ReloadAction.cs)。换匣、上膛和动作结束是不同时间点，中断保留已提交的弹药变化。客机按原枪和请求号匹配回执。

## 接入普通行为

继承 [BehaviorBase](BehaviorBase.cs)，在 `Player.Awake` 为每个角色创建实例，按执行端和申请顺序注册。

1. `Evaluate` 只读条件，用 `BehaviorRequest` 声明所需部位。`Restart` 可让同一实例退出再进入。
2. `Enter` 初始化，`Continue` 更新获准参数，`Update` 输出本帧需求，`Exit` 释放状态。一次性操作获准后再消费。
3. 检查正常续接、被打断和获准后失效。停用会撤销旧帧与待交付计划，未进入的申请不会收到 `Exit`。
