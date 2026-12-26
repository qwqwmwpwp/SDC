# 代码目录

按功能归档。跨模块排查从[项目概览](../../Docs/Project.md)进入，配置实例见[预制体与数据](../PrefabsAndData/README.md)。

| 改动 | 入口 |
| --- | --- |
| 大厅、房间、切图与同步 | [UI/Lobby](UI/Lobby/) 组织页面，[Match](Match/) 负责对局与战场装配，[Network](Network/) 管理连接、房间和同步 |
| 搜索、撤离与结算 | [InventoryGround](Inventory/InventoryGround.cs) 管物资来源，[ExtractionQueue](Match/ExtractionQueue.cs) 管名额和凭证，[BattleRound](Match/BattleRound.cs) 判定个人结果。[联机传输](Network/OnlineSession.Raid.cs)和[本机结算页](Match/MatchSession.Raid.cs)读取同一份战果 |
| [局部加载](../../Docs/LocalLoading.md) | [BattleWorld](Match/BattleWorld.cs) 调度 AI 和实例，[ActorInterest](Network/ActorInterest.cs) 管理各席位的订阅，[BattleClient](Match/BattleClient.cs) 管理本机视图 |
| 角色与输入 | [Player](Player.cs) 装配并调度角色，接入新功能先看[角色模块协作](#角色模块协作)和[输入源接入与替换](Behavior/README.md#输入源接入与替换) |
| 战斗镜头与准星 | [镜头调参](../../Docs/Camera.md#调整镜头)与[命中反馈](../../Docs/Camera.md#准星与命中反馈)分开排查。枪管阻挡和伤害复核见[开火与换弹](Behavior/README.md#开火与换弹) |
| 行为与物理 | [Behavior](Behavior/README.md) 决定身体占用和运动目标，[Physics](Physics/) 处理刚体、支撑、弹道及布娃娃 |
| 受击与死亡 | [受击与控制](Behavior/README.md#受击与控制)决定操作能否继续，[局部受击](../../Docs/Animation.md#局部受击)负责肩颈选片与躯干响应。击倒、起身与死亡走全身动作 |
| 动画与模型 | [CharacterAnimation](Animation/CharacterAnimation.cs) 组合动作，[AnimationPlayback](Animation/Playback/AnimationPlayback.cs) 统一写入 Animator，[ActorModel](Models/ActorModel.cs) 绑定骨骼、武器挂点与布娃娃 |
| 库存与显示 | [Inventory](Inventory/) 管理装备和事务，[UI](UI/) 管理预览和 HUD。按任务查[存档与出战](../../Docs/Inventory.md#存档与出战)、[背包交互](../../Docs/Inventory.md#背包交互)或[武器构建](../../Docs/Inventory.md#武器构建) |
| 公共能力 | [Foundation/Events](Foundation/Events/) 提供事件总线，[Foundation/Tags](Foundation/Tags/) 提供游戏标签 |

## 角色模块协作

- **安排执行时机。** 需要同帧交接的逻辑由 `Player` 按[角色时序](Behavior/README.md#从申请到执行)调用。子模块由所属模块组织。独立回调要说明所读结果何时可用，例如武器 HUD 在角色扣弹后刷新。
- **确定数据归属。** 每份状态由一处维护。AI 的目标记忆和点射计数留在输入源内，换枪后仍有效的射速冷却由[装备模块](Inventory/CharacterEquipment.cs)按物品身份保留。固定依赖在装配时传入，需要替换的来源由所属模块提供查找和切换。
- **按存续时间放置状态。** 跨 AI 休眠仍需使用的数据放入[战场记录](Match/BattleActor.cs)或[本局库存](Inventory/BattleInventory.cs)。未完成的操作要能阻止回收。只在实例存活时持有行为计划，使用时再取当前武器挂点，避免引用已卸载的骨骼。
- **分开读取与执行。** AI 和武器 HUD 通过 `Player.Combat.Status` 获取[当次读数](Behavior/CharacterCombatStatus.cs)，用完即弃。执行开火、换弹和撤销时走[战斗入口](Behavior/CharacterCombat.cs)复核，不缓存攻击行为或用上次读数代替授权。预测被拒时即使没有库存提交通知，HUD 也要能恢复余弹。

## 跨系统事件

[EventBus](Foundation/Events/EventBus.cs) 在本机主线程同步派发。业务模块定义频道和载荷，按需引用 [SDC.Events](Foundation/Events/SDC.Events.asmdef)。模块内部计算直接调用，跨端传输交给网络层。

- **命令与通知**　`SubscribeExclusive` 限定同一频道和来源只有一个命令执行者。无参通知用 `Subscribe`，有参通知用 `Subscribe<T>`，载荷类型与发布端一致。
- **按引用匹配来源**　[背包频道](Inventory/LoadoutTemplate/LoadoutChannels.cs)按角色或窗口地址投递开关与状态，按开窗会话投递操作与回执，按角色库存实例发布 `Committed`。副本同步也会触发 `Committed`，避免重复执行交易。
- **先订阅再发布**　本机请求可能同步完成。先登记请求号并监听回执，回调后复核会话，操作结束或窗口停用时释放订阅。

## 编写与精简

- 类型用 PascalCase，可挂载组件与文件同名。类型和方法上方用一句中文说明职责。源码文件接近或超过 500 行时，检查是否混入可独立变化的职责。拆分以减少依赖和重复为准，避免为凑行数增加转发。
- 编辑器工具放对应功能的 `Editor` 目录。需要挂到运行对象的[回放采样时钟](Animation/AnimationStudyFrameClock.cs)放在目录外，用 `UNITY_EDITOR` 限定。跨目录移动先查 `.asmdef` 的归属和引用方向。
- 可独立变化的参数分开维护。共享标定在编辑期生成，运行时只维护角色自身状态。缓存要有失效与释放时机。
- 评估精简效果或统计规模时，以实施前的工作区为基线，计入新增、删除和未跟踪文件。运行时与编辑器源码分开统计，资源和生成数据单列。区分调用次数、内存估算与实测耗时。

## 删除与替换

1. **划定范围。** 从入口追到最终写入，查清共用方和退出后仍要保留的状态。删除序列化字段或资源前，按字段名和 GUID 查预制体、变体、场景覆盖及旧档读取，先保留迁移所需数据。
2. **解除引用后删除。** 先断开调用、订阅和资源绑定，再删除被替代的分支、重复状态及失效配置。删除 Unity 资产时一并移除对应 `.meta`，移动或改名则随资产保留。核对旧入口和残留引用后再接入新实现。
3. **沿原路径复核。** 检查初始化、运行、退出和再次进入，确认同一结果只由一处写入。例如替换战场调度时，既要移除大厅的旧调用，也要保留没有本地 `BattleWorld` 的客机运动采样。
