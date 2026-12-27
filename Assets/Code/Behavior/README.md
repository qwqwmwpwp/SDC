# 角色行为与帧时序

**申请阶段只判断，交接时复核，失效的请求不能产生执行效果。** [Player.CurrentBehaviors](../Player.cs) 返回当前槽位副本，上下身共用同一非空实例时只推进一次。[BehaviorPlan](BehaviorPlan.cs) 只保存下轮目标、操作和冲击。

## 谁驱动角色

| 运行位置 | 行为来源 |
| --- | --- |
| 本机玩家 | [玩家输入](../Input/PlayerInputPipeline.cs)驱动。房主直接提交，客机执行本地移动和射击预测 |
| 单机或主机的 AI | [敌人输入](../Input/EnemyInputPipeline.cs)驱动完整行动。简化巡逻只推进移动，休眠时无 `Player` |
| 主机上的远端玩家 | 客机上报普通运动。主机处理击倒、硬直、移动补位和换弹续接，逐发复核开火 |
| 客机上的其他角色 | 只按运动快照和主机控制状态表现，无普通规划器，`Player.Combat` 为空 |

[战场记录](../Match/BattleActor.cs)的 `Life.Control` 由单机或主机更新，[PlayerSync](../Network/PlayerSync.cs) 检查版本并交接运动。击倒至起身由主机接管全身，客机按阶段和经过时间推进表现。

**控制更新与掉线的区别**　初始同步后，客机每收到新版控制状态，`Player.ReceiveControl` 都作废旧帧和待交接计划，首次失去装备权限时撤销武器输入。掉线时主机撤销远端武器操作，保留角色计划和击倒进度。

## 从申请到执行

**所有角色完成本帧提交后，才能规划下一轮。** 否则先规划的角色可能晚一帧响应同帧射击。开火、选槽随上轮计划交接，移动方向和视向取本轮采样。下表是本机角色的当前实现，括号内为脚本执行顺序。

| 时机 | 调用与结果 |
| --- | --- |
| `Player.Update`（−5） | [交接](CharacterPlanHandoff.cs)上轮计划。死亡优先，强制控制可替换普通计划。首次启用或恢复时，缺下身计划才用默认输入补判。 |
| `UpdateActive` | [状态机](BehaviorStateMachine.cs)依次退出、续接、进入，再交付受击、采集输入、选槽并推进上下身。按输出调整[移动胶囊](../Physics/CharacterPosture.cs)，主机发送局部反应和控制状态。 |
| `AdvancePose` 与视角 | 读取实速，推进或同步[举枪进度](CharacterPoseState.cs)，有模型才提交动画。随后 [CharacterView](../Camera/CharacterView.cs) 按 `UsesAimCamera` 刷新本机镜头，按需取中心射线。AI 提供世界目标和观察线。 |
| Animator 求值 | [武器约束](../Animation/Rig/WeaponAimConstraint.cs)按本帧胸口与枪托位置求瞄准方向，再由手臂 IK 跟随握点。 |
| `Player.LateUpdate`（−5） | 有模型时采样最终姿势。存活角色更新观察点，复核并提交射击。帧令牌有效就标记本轮已提交，未开枪也一样。 |
| [ShoulderCameraRig.LateUpdate](../Camera/ShoulderCameraRig.cs)（−4） | 刷新准星、受阻和命中标记。晚入场、菜单接管或死亡等未求值帧补刷镜头。换肩、开镜和后坐恢复每帧只推进一次。 |
| [CharacterPlanPhase](CharacterPlanPhase.cs)（+1） | `FinishFrame` 用合并输入和待处理冲击规划下一轮。死亡、强制控制或未提交时跳过普通规划。 |
| 背包（+5）与[武器 HUD](../UI/LocalWeaponHud.cs)（+10） | HUD 每帧读[预测余弹、待确认槽位与换弹进度](CharacterCombatStatus.cs)。选槽提示可先变，枪械图标与备用匣数量跟随已确认装备。单发扣弹无需重建装备显示。 |
| [Battlefield.LateUpdate](../Match/Battlefield.cs)（+20） | 单机或主机发布角色状态、处理 AI 遗物，再[判定个人结果](../Match/BattleRound.cs)。同帧致死先于撤离。对局继续才调度 AI。各端经 `FramePublished` 采样，客机无需本地战场权威记录。 |

**简化巡逻**　[战场](../../../Docs/LocalLoading.md#巡逻与休眠)提供方向，`Player.Update` 复用移动行为，有模型时仍提交动画。帧末更新观察点，跳过武器提交和规划。有待交接的冲击或武器操作时恢复普通流程。

**固定步**　`FixedUpdate` 取最近的运动目标，死亡或运动副本跳过主动驱动。瞄准横移时上身可指定朝向和速度，下身保留实时移动方向。[速度请求](MovementRequest.cs)留空沿用下身选择，显式给零表示停步。

## 输入源接入与替换

1. **绑定**　继承 [CharacterInputPipeline](../Input/CharacterInputPipeline.cs)，在[预制体](../../PrefabsAndData/README.md#角色配置)登记。激活前调用 `Bind`，不能依赖 `Awake`。核对身份和引用，不适用时返回 `false`。本机镜头取 `CharacterInputSetup.Camera`，敌人路线取 `PatrolPoints`。
2. **合并**　[输入控制器](../Input/CharacterInputControl.cs)按槽位顺序采集。`Collect` 只改负责字段，保留前序阻断，每轮提供观察意图。扳机和视线可来自不同管线，`AllowsShotCommit` 只读。已挂载来源停用时主动撤销武器输入。
3. **替换**　用 `Player.Input.SourceAt` 查槽位。存活且本机驱动时，`TryReplace` 可接入同一根节点上的来源，传 `null` 卸下。任一槽位实际变化即清除旧输入与视线，撤销**整组武器操作**，含其他来源的换弹。下次采集用新来源，联机控制权不变。

**验收**　抵肩前点按开火再松开，条件持续满足时只发一枪。等待期间换源应撤销旧请求，已进入计划的冲击仍须交付。另查[同帧换源与预测异常](#输入与库存复验)。

## 谁能打断谁

[规划器](BehaviorPlanner.cs)先对运行中的行为调用 `Evaluate`，在副本上释放自然结束的占用。按 **击倒 → 硬直 → 武器动作 → 瞄准** 申请，跳过已预留部位。抢占须通过所有冲突者的 `CanBeInterruptedBy`。空闲下身由 [MoveBehavior](MoveBehavior.cs) 补齐。

## 受击与控制

**伤害逐发即时结算，控制效果与动作幅度分开。** 两次判断间只取最强一发决定反应。两发各 20 点不会合并触发击倒。

单机或主机由 [CharacterHealth](CharacterHealth.cs) 累加部位原始伤害，按部位倍率扣减生命。同一发对同一目标合计弹丸伤害，扣血最多的弹丸决定反应部位和方向。

[ClassifyImpact](CharacterCombatStats.cs) 结算时确定控制效果，`InterruptOnInjury` 立即判断是否撤销武器操作。正常帧由 `FinishFrame` 取走冲击，下次 `UpdateActive` 交付。首次启用或恢复时的补判可当轮取走并交付。下表按[当前配置](../../PrefabsAndData/Characters/CharacterCombatStats.asset)和单发扣血量判断，致死优先。

| 条件 | 命中当帧与下一轮交接 |
| --- | --- |
| 普通受击，低于 30 | 保留移动、抵肩、待发射击及换弹进度。交接时只传局部反应，不占槽。 |
| [硬直](InjuryBehavior.cs)，达到 30 且低于 40 | 当帧撤销未提交的武器操作。交接时占上身 0.25 秒，下身仍可移动。击倒可抢占，普通武器动作不能抢占。再次硬直延长截止时间。 |
| [击倒](KnockdownBehavior.cs)，达到 40 | 当帧撤销待提交操作，接管全身时清除硬直和局部反应。运动目标归零，固定步制动。卧地至少 1.2 秒且站姿空间足够才起身。期间非致死受击不重播倒下。 |
| 致死 | 立即撤销武器操作，记录速度与支撑，停用移动胶囊。个人结算无需等下轮 [DeathBehavior](DeathBehavior.cs) 或死亡起势交出骨骼。`InterceptLethal` 仅预留入口，当前无队友救援。 |

[局部反应强度](BodyProgress.cs)为 `min(1, √(单发扣血量 / 30))`。这里的 30 只管动作幅度，改硬直门槛或将 `staggerSeconds` 设为零都不影响曲线。选片与混合见[局部受击](../../../Docs/Animation.md#局部受击)。

**复现边界**　满血角色被当前步枪标准弹单发命中手臂、腿、躯干、头部，分别扣 13、16、20、40。横移点射时躯干中弹应继续抵肩开火，爆头直接击倒。标准弹覆盖不到硬直，可用单发 35 点躯干伤害复验。

**退场**　只卸载模型时保留行为和举枪进度。角色根节点停用时，`Player.OnDisable` 作废旧帧和待交付计划，清除输入、武器动作和待播远端反应，保留生命组件中未取走的冲击。[AI 休眠](../../../Docs/LocalLoading.md#生成与回收)前交还库存，战场记录保留生命。

## 开火与换弹

**开火获准才扣弹，实际造成伤害才反馈命中。** 合法开火后弹丸复核落空不退弹，换弹中断也不撤销已经提交的变化。

- **申请与撤销**　[AttackBehavior](AttackBehavior.cs) 用 `WeaponOrder` 绑定原枪，获准开火时保留原扳机来源。进入或续接查 `IsValid`，执行查 `CanContinue`。改选当帧由 [CharacterCombat](CharacterCombat.cs) 撤销旧枪动作，保留改选意图。开包即撤武器输入，同帧关包也不恢复。
- **抵肩与提交**　点射可跨帧等抵肩。收势期间可申请下一发，仍查[原枪冷却](../Inventory/WeaponRuntime/FirearmRuntime.cs)和供弹。[帧末](CharacterWeaponExecution.cs)复核扳机源、视线源、帧令牌和原枪。本机玩家须已提交本帧动画，从真实枪口查受击区，离线直接结算。AI 用逻辑抵肩进度、枪位和目标身体，无模型也可开火。
- **近距射击**　举枪和射击共用视线。[准星](../Camera/ReticleTarget.cs)给出动画目标。[弹道](../Physics/HitscanBullet.cs)帧末同步碰撞体，先查胸口至枪口的首个阻挡，畅通才沿视线重查目标。通常由枪口向目标汇聚，过近、在枪口后方或[偏角过大](../Physics/ShotAim.cs)时平行发射。
- **受阻提示**　[WeaponEmitter](../Inventory/WeaponEmitter.cs) 同帧同枪复用本发阻挡结果，其余符合条件的帧只预查枪管段。换枪、撤销输入或换弹时隐藏红叉。
- **远端扣弹**　客机预测弹序并上报候选命中。[主机](../Network/CombatAuthority.cs)校准请求和射击姿态，枪械检查发送节拍。[库存](../Inventory/LoadoutTemplate/RoleInventory.Firearm.cs)按实际膛弹和配件计算本发参数，用同一结果核对弹序、弹丸数和射击间隔，通过才扣弹。整发被拒时撤销预测，即使没有库存提交，HUD 也须恢复余弹。
- **联机命中**　扣弹后，[客机候选](../Network/CombatHitValidator.cs)回查有效姿态，[房主候选](HostShots.cs)用当时的显示姿态。共用 [BattleShot](../Physics/BattleShot.cs) 逐颗复核散布、射程、部位和遮挡，落空不补命中。
- **结算与反馈**　[BulletImpacts](../Physics/BulletImpacts.cs) 按目标结算，合并整发反馈。单机和房主结算时通知本人，客机等 [CombatHitConfirmed](../Network/CombatNetwork.cs) 回执。显示条件见[准星与命中反馈](../../../Docs/Camera.md#准星与命中反馈)。
- **目标转身**　[InjuryImpact](InjuryImpact.cs) 分别记录结算时的来弹方向和联机复核姿态下的方向、横向偏移。选用依据见[受击与死亡](../../../Docs/Decisions.md#受击与死亡)。
- **换弹**　主机用 `BeginRemoteReload` 启动远端换弹，与本机共用 [ReloadAction](ReloadAction.cs)。[选匣](../Inventory/CharacterFirearmInventory.cs)优先尝试弹量多的兼容备用匣，同量按库存顺序预检交换。无可换弹匣时，空膛仍可用当前弹匣上膛。`AttackBehavior.Update` 分阶段推进换匣、上膛和结束。客机按原枪和请求号匹配回执。

## 接入普通行为

继承 [BehaviorBase](BehaviorBase.cs)，在 `Player.Awake` 为每个角色创建实例，按执行端和申请顺序注册。

1. `Evaluate` 只读条件，用 `BehaviorRequest` 声明所需部位。`Restart` 可让同一实例退出再进入。
2. `IsValid` 在进入和续接前复核申请，`CanContinue` 在执行前复核当前行为。到 `Enter` 或 `Continue` 再消费获准参数，`Update` 输出本帧需求。
3. 检查正常续接、被打断和获准后失效。`Exit` 只释放已进入行为的状态，未进入的申请收不到 `Exit`。

## 输入与库存复验

下列风险来自静态审查，均待复验。

| 复验条件 | 观察点 |
| --- | --- |
| 输入系统已记录按键，角色采集前同帧卸下再装回原键鼠源 | [重新启用映射](../Input/PlayerInputPipeline.cs)是否重读开火、换弹或选槽按键。与采集后撤销分开检查 |
| 自定义输入源在采集或许可查询时停用 | 检查选槽或换弹是否仍被采纳。扳机和视线来自不同来源时，任一方失效都应阻止扣弹 |
| 客机预测扣弹后、请求发出前发生异常 | [预测库存](../Inventory/CharacterFirearmInventory.cs)可能等不到回执，核对最后一发的余弹显示和后续开火资格 |
| 只停用再恢复 [RoleLoadoutController](../Inventory/LoadoutTemplate/RoleLoadoutController.cs)，保留同一份库存和同一把枪，无新提交 | 检查 [AI 火控](../Input/EnemyFireControl.cs)是否把暂时不可用缓存为缺弹，观察能否恢复开火 |
