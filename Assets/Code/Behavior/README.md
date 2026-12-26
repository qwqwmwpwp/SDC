# 角色行为与帧时序

[Player.CurrentBehaviors](../Player.cs) 返回当前[槽位](BehaviorSlots.cs)的副本。上下身指向同一非空实例时，该行为占用全身，每轮只推进一次。[BehaviorPlan](BehaviorPlan.cs) 保存下一轮的目标槽位、获准的操作和待交付冲击，交接时还要复核。

## 谁驱动角色

| 运行位置 | 行为来源 |
| --- | --- |
| 本机玩家 | [玩家输入](../Input/PlayerInputPipeline.cs)驱动普通行为。房主直接在战场提交动作，客机本地执行移动和射击预测 |
| 单机或主机的 AI | 完整行动时由[敌人输入](../Input/EnemyInputPipeline.cs)驱动规划。简化巡逻只推进移动，休眠时没有 `Player` 实例 |
| 主机上的远端玩家 | 普通运动由客机上报。主机处理击倒、硬直、移动补位和换弹续接，远端开火按请求逐发复核 |
| 客机上的其他角色 | 按运动快照和主机控制状态表现，没有普通规划器，`Player.Combat` 为空 |

[战场记录](../Match/BattleActor.cs)中的 `Life.Control` 保存受控阶段。单机或主机由角色提交变化，[PlayerSync](../Network/PlayerSync.cs) 负责版本检查和运动交接。击倒至起身由主机接管全身，客机按收到的阶段和经过时间推进表现。

初始同步后，客机每次收到新版本的控制状态，[Player.ReceiveControl](../Player.cs) 都会作废旧帧和待交接计划。首次失去装备权限时撤销武器输入。主机处理掉线时撤销远端武器操作，保留角色计划，重连不会重置击倒进度。

## 从申请到执行

下表按本机角色正常运行的一帧排列，括号内为脚本执行顺序。开火、选槽等一次性请求随计划交接，移动方向和视向使用本轮采样。

| 时机 | 调用与结果 |
| --- | --- |
| `Player.Update`（−5） | [交接器](CharacterPlanHandoff.cs)交出上轮计划。死亡优先，强制控制可替换普通计划。首次启用或恢复时，缺少下身计划才用默认输入补判。 |
| `UpdateActive` | [状态机](BehaviorStateMachine.cs)依次退出、续接、进入，再交付受击、采集输入、执行选槽并推进上下身。按行为输出调整[移动胶囊](../Physics/CharacterPosture.cs)，主机发送局部反应和控制状态。 |
| `AdvancePose` 与视角 | 读取实际运动，推进或同步[举枪进度](CharacterPoseState.cs)。有模型时提交[角色动画](../Animation/CharacterAnimation.cs)。随后 [CharacterView](../Camera/CharacterView.cs) 按 `UsesAimCamera` 刷新本机镜头，按需取中心射线。AI 提供世界目标和观察线。 |
| Animator 求值 | [武器约束](../Animation/Rig/WeaponAimConstraint.cs)用本帧胸口与枪托位置求瞄准方向，再由手臂 IK 跟随握点。 |
| `Player.LateUpdate`（−5） | 有模型时采样最终姿势。存活角色更新观察点，再复核并提交待发射击。帧令牌仍有效就标记本轮已提交，即使没有开枪。 |
| [ShoulderCameraRig.LateUpdate](../Camera/ShoulderCameraRig.cs)（−4） | 刷新[准星、受阻和命中标记](../../../Docs/Camera.md#准星与命中反馈)。晚入场、菜单接管或死亡等未求值的帧在此补刷镜头。同一帧只推进一次换肩、开镜和后坐恢复。 |
| [CharacterPlanPhase](CharacterPlanPhase.cs)（+1） | 所有角色完成上述提交后，`FinishFrame` 用合并输入和待处理冲击规划下一轮。死亡、强制控制或未完成提交时跳过普通规划。 |
| 背包（+5）与武器 HUD（+10） | 读取提交后的库存与[战斗状态](CharacterCombatStatus.cs)。 |
| [Battlefield.LateUpdate](../Match/Battlefield.cs)（+20） | 单机或主机发布角色状态、处理 AI 遗物，再由 [BattleRound](../Match/BattleRound.cs) 判定个人结果。同帧致死优先于撤离。对局继续时再调度 AI。联机各端经 `FramePublished` 采样，客机无需本地战场权威记录。 |

**简化巡逻例外。** [战场](../../../Docs/LocalLoading.md#巡逻与休眠)给出巡逻方向后，`Player.Update` 复用移动行为，有模型时继续提交动画。帧末更新观察点后跳过武器提交和下一轮规划。出现待交接冲击或武器操作时退出简化路径。

`FixedUpdate` 独立取最近的运动目标，死亡或运动副本跳过主动驱动。瞄准横移时，上身可指定朝向和速度，下身保留实时移动方向。[速度请求](MovementRequest.cs)留空沿用下身选择，显式给零表示停步。

## 输入源接入与替换

1. 继承 [CharacterInputPipeline](../Input/CharacterInputPipeline.cs)，按[预制体配置](../../PrefabsAndData/README.md#角色配置)登记。战场在激活角色前调用 `Bind`，此时不能依赖 `Awake` 已执行。检查身份及所需场景引用，不适用时返回 `false`。本机玩家从 `CharacterInputSetup.Camera` 取得镜头，敌人从 `PatrolPoints` 取得本局路线。
2. [CharacterInputControl](../Input/CharacterInputControl.cs) 按槽位顺序合并输入。`Collect` 只改自己负责的字段，保留前序管线的阻断。每轮重新提供观察意图。扳机和视线可来自不同管线，`AllowsShotCommit` 应只读。已挂载的来源停用时要主动撤销武器输入。
3. 用 `Player.Input.SourceAt` 查询槽位。角色存活且由本机驱动时，可用 `TryReplace` 接入同一角色根节点上的来源，传 `null` 卸下。返回成功且来源改变后，旧输入和视线立即失效，下次采集使用新来源。当前任一槽位变化都会撤销**整组武器操作**，包括其他来源发起的换弹。联机控制权保持不变。

**验收**　抵肩前点按开火再松开，条件持续满足时应只发一枪。等待期间换源，旧请求应取消。已进入计划的冲击仍按原判定交付。另见[输入与库存复验](#输入与库存复验)。

## 谁能打断谁

[规划器](BehaviorPlanner.cs)先对运行中的行为调用 `Evaluate`，在槽位副本上释放自然结束的行为。完整候选顺序为 **击倒 → 硬直 → 武器动作 → 瞄准**。已预留的部位不能重复申请。抢占仍在运行的行为须通过各冲突者的 `CanBeInterruptedBy`。空闲下身由 [MoveBehavior](MoveBehavior.cs) 补齐。

## 受击与控制

单机或主机由 [CharacterHealth](CharacterHealth.cs) 即时结算。部位累计原始伤害，总生命按部位倍率扣减。同一发对同一目标的弹丸合计伤害，以扣血最多的一颗确定反应部位和方向。两次行为判断间每发都扣血，只取最强一发决定反应。连中两发各 20 点的子弹不会合并触发击倒。

[ClassifyImpact](CharacterCombatStats.cs) 在结算时确定 [InjuryImpact.Control](InjuryImpact.cs)。`InterruptOnInjury` 当即检查是否撤销操作。正常帧由 `FinishFrame` 取走冲击，下一次 `UpdateActive` 交付。首次启用或恢复时若需补判，`Player.Update` 可在当轮取走并交付冲击。下表按[当前配置](../../PrefabsAndData/Characters/CharacterCombatStats.asset)和单发扣血量判断，致死优先。

| 条件 | 命中当帧与下一轮交接 |
| --- | --- |
| 普通受击，低于 30 | 保留移动、抵肩、待发射击及换弹进度。交接时仅传[局部反应](BodyProgress.cs)，不占行为槽位。 |
| [硬直](InjuryBehavior.cs)，达到 30 且低于 40 | 当帧撤销尚未提交的武器操作，交接时占上身 0.25 秒，下身仍可移动。击倒可抢占，普通武器动作不能抢占。再次硬直延长截止时间。 |
| [击倒](KnockdownBehavior.cs)，达到 40 | 当帧撤销待提交操作，接管全身时清除硬直和局部反应。运动目标归零，由固定步制动。卧地至少 1.2 秒，站姿空间足够才起身。期间再受非致死伤害不重播倒下。 |
| 致死 | 立即撤销武器操作，记录速度与支撑，停用移动胶囊。个人结算无需等待下次更新的 [DeathBehavior](DeathBehavior.cs) 或[死亡起势](../Animation/FullBody/DeathAnimation.cs)交出骨骼。[InterceptLethal](CharacterHealth.cs) 仅预留致死拦截入口，当前没有队友救援。 |

[局部反应强度](BodyProgress.cs)为 `min(1, √(单发扣血量 / 30))`。这里的 30 是独立的动作幅度标尺。调整硬直门槛或将 `staggerSeconds` 设为零都不会改变这条曲线。选片与混合见[局部受击](../../../Docs/Animation.md#局部受击)，取舍见[受击与死亡](../../../Docs/Decisions.md#受击与死亡)。

**复现边界**　满血角色被当前步枪标准弹单发命中手臂、腿、躯干、头部，分别扣 13、16、20、40。横移点射时躯干中弹应继续抵肩并按原请求开火，爆头会直接击倒。标准弹覆盖不到硬直，复验时可用单发 35 点躯干伤害。

**退场**　只卸载模型时，活动角色保留行为和举枪进度。角色根节点停用时，[Player.OnDisable](../Player.cs) 作废帧令牌和待交付计划，清除输入、武器动作和待播的远端反应。生命组件中尚未取走的冲击仍保留。AI 休眠前先交还库存，生命由[战场记录](../../../Docs/LocalLoading.md#恢复与排查)保留。

## 开火与换弹

- **申请与撤销。** [AttackBehavior](AttackBehavior.cs) 用 `WeaponOrder` 绑定原枪，获准开火时同时保留原扳机来源。进入或续接查 `IsValid`，执行查 `CanContinue`。改选当帧由 [CharacterCombat](CharacterCombat.cs) 撤旧枪动作，保留改选意图。开包即撤武器输入，同帧关包也不能恢复旧请求。
- **抵肩与提交。** 点射可跨帧等待抵肩。[武器执行](CharacterWeaponExecution.cs)在帧末复核扳机源、视线源、帧令牌和原枪。玩家还需本帧动画已提交，从真实枪口查询本机受击区，离线直接结算。AI 使用逻辑抵肩进度、枪位和目标身体，模型加载状态不决定开火许可。
- **近距射击。** 举枪和本发射击共用同一条视线。[准星查询](../Camera/ReticleTarget.cs)提供动画目标。[弹道](../Physics/HitscanBullet.cs)在帧末同步碰撞体，先查胸口到枪口的首个阻挡，畅通时再沿视线重查目标。通常从枪口向目标汇聚，目标过近、落到枪口后方或偏角过大时沿视线平行发射。阈值集中在 [ShotAim](../Physics/ShotAim.cs)。
- **受阻提示。** [WeaponEmitter](../Inventory/WeaponEmitter.cs) 在同帧同枪开火后复用本发阻挡结果，其余符合条件的帧只预查枪管段。换枪、撤销输入或换弹时隐藏红叉。
- **联机复核。** 客机预测扣弹并上报候选命中。主机的 [CombatAuthority](../Network/CombatAuthority.cs) 收到请求后立即复核整发。拒绝时通知客机撤销预测，获准后扣弹，再用 [CombatHitValidator](../Network/CombatHitValidator.cs) 回查有效姿态。房主本人由 [HostShots](HostShots.cs) 提供当时的显示姿态。两条路径共用 [BattleShot](../Physics/BattleShot.cs) 逐颗复核散布、射程、部位和遮挡。落空不补命中，也不退弹。
- **结算与反馈。** [BulletImpacts](../Physics/BulletImpacts.cs) 按目标结算伤害，合并整发反馈。单机和房主在结算时通过 [ShotFeedback](ShotFeedback.cs) 通知本人，客机等 [CombatHitConfirmed](../Network/CombatNetwork.cs) 回执后再通知。显示条件见[准星与命中反馈](../../../Docs/Camera.md#准星与命中反馈)。
- **方向依据。** [InjuryImpact](InjuryImpact.cs) 分开记录结算时的来弹方向与联机复核姿态下的方向、横向偏移。目标转身时对照[受击与死亡](../../../Docs/Decisions.md#受击与死亡)。
- **换弹。** 主机收到远端请求后用 `BeginRemoteReload` 启动。与本机一样，由 `AttackBehavior.Update` 推进 [ReloadAction](ReloadAction.cs)。换匣、上膛和动作结束是不同时间点，中断保留已提交的弹药变化。客机按原枪和请求号匹配回执。

## 接入普通行为

继承 [BehaviorBase](BehaviorBase.cs)，在 `Player.Awake` 为每个角色创建实例，按执行端和申请顺序注册。

1. `Evaluate` 只读条件，用 `BehaviorRequest` 声明所需部位。`Restart` 可让同一实例退出再进入。
2. `Enter` 初始化，`Continue` 更新获准参数，`Update` 输出本帧需求，`Exit` 释放状态。一次性操作获准后再消费。
3. 检查正常续接、被打断和获准后失效。停用会撤销旧帧与待交付计划，未进入的申请不会收到 `Exit`。

## 输入与库存复验

下列风险来自静态审查，均待复验。

| 复验条件 | 观察点 |
| --- | --- |
| 输入系统已记录按键，角色采集前同帧卸下再装回原键鼠源 | [重新启用映射](../Input/PlayerInputPipeline.cs)是否重读开火、换弹或选槽按键。与采集后撤销分开检查 |
| 自定义输入源在采集或许可查询时停用 | 检查选槽或换弹是否仍被采纳。扳机和视线来自不同来源时，任一方失效都应阻止扣弹 |
| 客机预测扣弹后、请求发出前发生异常 | [预测库存](../Inventory/CharacterFirearmInventory.cs)可能等不到回执，核对最后一发的余弹显示和后续开火资格 |
| 只停用再恢复角色库存组件，保持同一把枪且无新库存提交 | 检查 [AI 火控](../Input/EnemyFireControl.cs)是否把暂时不可用缓存为缺弹，观察能否恢复开火 |
