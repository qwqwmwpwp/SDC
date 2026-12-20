# SDC 项目概览

SDC 目前已经把第三人称移动、肩射、敌人巡逻与交战、武器装备、背包和部位损伤接到同一套角色系统上。玩家和敌人的区别主要在于谁提供输入。调整敌人的瞄准判断可从 AI 入手，调整开火、受击或移动规则则会影响共用这套逻辑的角色。

**核对范围**　Unity 2022.3.62f3，`main` 分支。移动与动画部分核对至 `352e5ab` 及后续工作区改动。其他系统沿用 `e3936af` 时的记录。设计取舍见 [设计决策](Decisions.md)。

## 当前进度

- **已提交**　`6a153ca` 加入模型，`700640e` 实现死亡布娃娃，`e3936af` 更新攻击流程，`b624246` 更新 IK，`352e5ab` 引入五层动画播放、脚步轨迹匹配和独立姿势回放。
- **后续工作区改动**　调整了低速换向、全身动作接管和支撑脚趋势计算，合并重复的播放与约束状态。录像改用临时文件缓存骨骼帧。运行时、编辑器和独立回放工具已通过离线编译，实际表现与开销仍待验证。

## 从场景找到角色

| 观察目标 | 入口 | 要留意的关系 |
| --- | --- | --- |
| 默认玩家和战斗 | [SampleScene](../Assets/Scenes/SampleScene.unity) | 核对时为 [构建设置](../ProjectSettings/EditorBuildSettings.asset) 中启用的场景 |
| 照小兔的骨骼、武器挂点和附属运动 | [SampleScene_照小兔](../Assets/Scenes/SampleScene_照小兔.unity) | 使用独立的 [照小兔预制体](../Assets/PrefabsAndData/Characters/player_照小兔.prefab)，适合与原角色对照 |
| 工厂环境与通行 | [Factory_Buildings](../Assets/Scenes/Factory_Buildings.unity) | 核对建筑碰撞、导航数据和实际路线时使用 |

[Enemy.prefab](../Assets/PrefabsAndData/Characters/Enemy.prefab) 引用 [player.prefab](../Assets/PrefabsAndData/Characters/player.prefab) 作为源预制体，排查敌人差异时还要看覆盖项。原玩家与照小兔各自绑定模型，共用 [PlayerAnimations.asset](../Assets/PrefabsAndData/Characters/PlayerAnimations.asset)。为单个模型调整这份配置时，另一个角色的步态也会受影响。

## 角色在一帧里如何工作

以 [Player.cs](../Assets/Code/Player.cs) 为入口。普通行为的判断和执行分属相邻两次角色更新，物理按固定步独立推进。槽位竞争、打断规则和新行为的接入方式见 [角色行为系统](../Assets/Code/Behavior/README.md)。

1. **交接和执行**　`Update` 优先处理死亡。正常情况下，[状态机](../Assets/Code/Behavior/BehaviorStateMachine.cs) 应用上一轮计划，再采集连续输入、处理选槽并更新行为。首次启用或恢复时，缺少有效下身计划才补做判断。
2. **表现和镜头**　`Present` 推进逻辑上身姿态，把全身动作进度、运动目标、物理观测、预计制动距离和受击信息交给 [CharacterAnimation](../Assets/Code/Animation/CharacterAnimation.cs)。随后 [CharacterView](../Assets/Code/Camera/CharacterView.cs) 刷新观察信息。武器提交仍需等模型求值。
3. **提交和下一轮判断**　`Player.LateUpdate` 在模型求值后复核武器操作。[CharacterPlanPhase](../Assets/Code/Behavior/CharacterPlanPhase.cs) 在各角色提交后调用 `FinishFrame`，由 [CharacterPlanHandoff](../Assets/Code/Behavior/CharacterPlanHandoff.cs) 保留下轮计划。同步停用、换装或死亡都可能让先前的操作失效。

**独立的物理步**　`FixedUpdate` 读取最近的运动目标。[MoveRules](../Assets/Code/Behavior/MoveRules.cs) 计算转向和速度变化，[CharacterPhysics](../Assets/Code/Physics/CharacterPhysics.cs) 处理接触、支撑与刚体驱动。一个画面帧可能对应零个或多个物理步。

## 按现象定位

| 现象 | 首先核对 | 接着看 |
| --- | --- | --- |
| 玩家与敌人表现不同 | [玩家输入](../Assets/Code/Input/PlayerInputPipeline.cs)、[敌人输入](../Assets/Code/Input/EnemyInputPipeline.cs) | [输入合并与撤销](../Assets/Code/Input/CharacterInputControl.cs)，判断差异是否已出现在行为执行前 |
| 能移动但脚步、停步或掉头不自然 | [移动目标](../Assets/Code/Behavior/MoveBehavior.cs) 与实际速度、支撑状态 | [步态相位](../Assets/Code/Animation/Locomotion/GaitPhase.cs)、特殊动作交接、[播放提交](../Assets/Code/Animation/Playback/AnimationPlayback.cs) 与控制器绑定 |
| 需要复查切换前后的姿势和路线 | [动画流转研究](Animation.md#用录像检查切换) 中逐帧查看根节点和支撑脚 | 区分层权重、片段权重和外部采样时间。输入时刻另行对齐 |
| 已按下开火却没有射击 | [攻击行为](../Assets/Code/Behavior/AttackBehavior.cs) 是否获准，[武器执行](../Assets/Code/Behavior/CharacterWeaponExecution.cs) 是否拿到本帧有效视线 | [装备](../Assets/Code/Inventory/CharacterEquipment.cs) 中的武器实例和 [库存扣弹](../Assets/Code/Inventory/LoadoutTemplate/RoleLoadoutController.Firearm.cs) 是否一致 |
| 弹丸命中和扣血不符 | [发射与散布](../Assets/Code/Inventory/WeaponEmitter.cs)、[瞬时弹道](../Assets/Code/Physics/HitscanBullet.cs) | [按目标汇总命中](../Assets/Code/Physics/BulletImpacts.cs) 后，[生命组件](../Assets/Code/Behavior/CharacterHealth.cs) 分别计算部位原始损伤和总生命倍率伤害 |
| 背包显示与实际手持不符 | [本地背包](../Assets/Code/Inventory/LocalRoleBackpack.cs) 与 [角色库存](../Assets/Code/Inventory/LoadoutTemplate/RoleLoadoutController.cs) | 空槽回退后的实际武器、库存提交时机与 [武器 HUD](../Assets/Code/UI/LocalWeaponHud.cs) 刷新 |
| 倒地姿势突变或模型抽动 | 死亡时查 [起势](../Assets/Code/Animation/FullBody/DeathAnimation.cs) 与 [布娃娃](../Assets/Code/Physics/CharacterRagdoll.cs) 的交接 | 仅照小兔发辫或裙摆异常时，查 [模型附属运动](../Assets/Code/Models/ZhaoXiaoTu/ZhaoSecondaryMotion.cs) |

## 还需要哪些运行证据

以下是针对相关改动的观察点，可按问题选用。现有静态核对无法判断这些表现是否达标。

- **转向距离**　同一平地、初速和物理步长下比较 45°、90° 与 180°，默认满速 5 米/秒，固定步长 0.02 秒。验证掉头前冲时，以首次采用反向目标的物理步起点为原点，取制动期间刚体水平位移沿原速度方向的最大正投影。录像中的根节点可能经过插值，精确测量用物理步记录。
- **动作交接**　对照不同画面帧率下的跑停再起步、掉头中改向或瞄准、反向后斜贴墙和刚起步时被击倒。逐帧看支撑脚是否回抽、是否闪回待机、低速时步幅能否收小。
- **回放与开销**　对照现场与重开录像后的同一源帧，检查根节点、IK 后的双脚和换绑后的裙摆。多角色运行时的动画开销与编辑器录制、停录保存的开销分开测量。
- **战斗**　在抬枪过程中换装、撤销输入或受到致死伤害，核对实际射击、扣弹、命中和武器显示能否对应同一次操作。
- **死亡与模型**　对照两个玩家预制体，观察奔跑中死亡、坡面失去支撑和起身中死亡时的速度继承与穿插。照小兔还要看连续急转时发辫是否突然甩动。
