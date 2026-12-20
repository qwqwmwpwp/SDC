# 角色行为系统

[Player](../Player.cs) 为每个角色创建独立的行为实例。[BehaviorPlanner](BehaviorPlanner.cs) 决定下一轮由谁占用身体，[BehaviorStateMachine](BehaviorStateMachine.cs) 负责实际切换与执行。**普通计划在帧末形成，到下一次角色更新时才交接。**

查看当前动作时读 `Player.CurrentBehaviors`。它返回读取当时的 [BehaviorSlots](BehaviorSlots.cs) 副本。`Upper` 和 `Lower` 分别表示上下身，指向同一非空实例时表示全身行为。全身行为每轮只更新一次。

## 从申请到执行

| 时机 | 发生的事 | 排查入口 |
| --- | --- | --- |
| 第 N 帧提交 | `Player.LateUpdate` 在模型求值后复核并提交本轮武器操作。提交过程中可能触发其他角色受伤或死亡。 | [CharacterWeaponExecution.Commit](CharacterWeaponExecution.cs) |
| 第 N 帧末判断 | [CharacterPlanPhase.LateUpdate](CharacterPlanPhase.cs) 在各角色提交后调用 `Player.FinishFrame`。存活且完成本轮提交的角色用输入和待处理冲击生成计划。 | [BehaviorPlan](BehaviorPlan.cs) 保存目标槽位、重启标记、武器指令、选槽和冲击 |
| 下一次交接 | `Player.Update` 优先处理死亡。普通计划由 `ApplyPlan` 对照实际占用，依次退出、续接、进入。首次启用或恢复时若没有下身计划，就用默认输入补做判断。 | [CharacterPlanHandoff](CharacterPlanHandoff.cs) 持有待交付计划并使失效帧的回调停止写入 |
| 本轮执行 | `UpdateActive` 依据实际占用决定受击表现，采集最新输入并处理选槽，再由状态机推进上身和独立下身。 | [BehaviorFrame 与 BehaviorOutput](BehaviorOutput.cs) 区分实时参数和执行结果 |

例如，角色边瞄准边横移时，[瞄准行为](AimBehavior.cs) 提出朝向、定向移动模式和可选速度，[移动行为](MoveBehavior.cs) 保留实时位移方向与输入强度，生成运动目标。[MovementRequest](MovementRequest.cs) 中速度留空表示沿用下身选择，显式给零表示停步。物理固定步使用最近的运动目标，不消费下轮行为计划。

## 谁能打断谁

1. 规划器先对正在运行的实例调用 `Evaluate`。返回空申请表示自然结束，只在槽位副本上释放。运行中的候选参与本轮竞争时复用这次结果。
2. 按 `Player.Awake` 的注册顺序处理 **击倒 → 硬直 → 武器动作 → 瞄准**。本轮已经预留的部位不能重复申请。若所需部位仍由其他行为占用，申请者需要得到每个冲突者的同意，具体由 `CanBeInterruptedBy` 判断。
3. 上身可以为空，下身空缺由 `MoveBehavior` 补齐，静止时也保留此行为。切换全身与分部占用时两个部位一起交接。计划中的 `Restart` 标记能让同一实例退出再进入。

例如，[硬直](InjuryBehavior.cs) 占用上身时，下身仍可移动。普通武器动作不能打断硬直，[击倒](KnockdownBehavior.cs) 可以接管全身。击倒期间再次受击仍会扣血，倒地进度继续推进。卧地时间到达后还要确认有站立空间。

## 计划获准后仍可能失效

- **换装或撤销输入**　[攻击行为](AttackBehavior.cs) 把申请时的武器实例和操作保存在 `WeaponOrder` 中。进入或续接时用 `IsValid` 复核，执行期间用 `CanContinue` 复核。失效后释放占用，本轮不重新竞争。即使已抬枪，帧末仍要核对视线来源、装备和开火许可。
- **停用与恢复**　`Player.OnDisable` 撤销待交付计划并停止状态机。未进入的申请不会收到 `Exit`。重新启用时，仍在有效期内的硬直或击倒可以沿用原有进度。
- **致死**　[CharacterHealth](CharacterHealth.cs) 立即结算数值并记录首次致死方向。存活时每轮判断取走最强的待处理非致死冲击。死亡后由 `Player.UpdateDeath` 直接让 [DeathBehavior](DeathBehavior.cs) 接管全身，跳过普通竞争。动画与布娃娃交接见 [设计决策](../../../Docs/Decisions.md)。

## 接入普通行为

1. 继承 [BehaviorBase](BehaviorBase.cs)，在 `Player.Awake` 为每个角色创建实例，按期望的申请顺序传入规划器。默认移动单独传入。
2. 在 `Evaluate` 里只读条件，用 `BehaviorRequest` 声明本次需要的部位和重启意图。需要保护进行中动作时，重写 `CanBeInterruptedBy`。一次性操作留到获准后消费。
3. 用 `Enter` 初始化、`Continue` 更新获准参数、`Update` 输出本帧需求、`Exit` 释放本次状态。可被外部撤销的条件分别在交接和执行时复核。
4. 顺着调用检查正常续接、被打断和获准后失效三种情况。涉及全身占用时，确认同一实例每轮只执行一次，退出后下身能恢复移动。
