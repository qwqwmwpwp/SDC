# 代码目录

按功能归档。跨模块排查从[项目概览](../../Docs/Project.md)进入，配置实例见[预制体与数据](../PrefabsAndData/README.md)。

| 改动 | 入口 |
| --- | --- |
| 大厅、房间、切图与同步 | [UI/Lobby](UI/Lobby/) 组织页面，[Match](Match/) 负责对局与战场装配，[Network](Network/) 管理连接、房间和同步 |
| 角色与输入 | [Player](Player.cs) 装配并调度角色，接入新功能先看[角色模块协作](#角色模块协作)和[输入源接入与替换](Behavior/README.md#输入源接入与替换) |
| 战斗镜头与准星 | [镜头调参与排查](../../Docs/Camera.md)涵盖换肩、避障和渐隐。视线、枪管阻挡和命中复核见[开火与换弹](Behavior/README.md#开火与换弹) |
| 行为与物理 | [Behavior](Behavior/README.md) 决定身体占用和运动目标，[Physics](Physics/) 处理刚体、支撑、弹道及布娃娃 |
| 动画与模型 | [Animation](Animation/) 选片、播放与约束，[Models](Models/) 处理模型专属运动 |
| 库存与显示 | [Inventory](Inventory/) 管理装备和事务，[背包交互](#背包交互)处理输入与反馈，[UI](UI/) 显示角色预览和 HUD |
| 公共能力 | [Foundation/Events](Foundation/Events/) 提供事件总线，[Foundation/Tags](Foundation/Tags/) 提供游戏标签 |

## 角色模块协作

- **安排执行时机。** 需要同帧交接的逻辑由 `Player` 按[角色时序](Behavior/README.md#从申请到执行)调用。子模块由所属模块组织。独立回调要说明所读结果何时可用，例如武器 HUD 在角色扣弹后刷新。
- **确定数据归属。** 每份状态由一处维护。AI 的目标记忆和点射计数留在输入源内，换枪后仍有效的射速冷却由[装备模块](Inventory/CharacterEquipment.cs)按物品身份保留。固定依赖在装配时传入，需要替换的来源由所属模块提供查找和切换。
- **分开读取与执行。** AI 和武器 HUD 通过 `Player.Combat.Status` 获取[当次读数](Behavior/CharacterCombatStatus.cs)，用完即弃。执行开火、换弹和撤销时走[战斗入口](Behavior/CharacterCombat.cs)复核，不缓存攻击行为或用上次读数代替授权。预测被拒时即使没有库存提交通知，HUD 也要能恢复余弹。

## 跨系统事件

[EventBus](Foundation/Events/EventBus.cs) 在本机主线程同步派发。业务模块定义频道和载荷，按需引用 [SDC.Events](Foundation/Events/SDC.Events.asmdef)。模块内部计算直接调用，跨端传输交给网络层。

- **命令与通知**　`SubscribeExclusive` 限定同一频道和来源只有一个命令执行者。无参通知用 `Subscribe`，有参通知用 `Subscribe<T>`，载荷类型与发布端一致。
- **按引用匹配来源**　[背包频道](Inventory/LoadoutTemplate/LoadoutChannels.cs)按角色或窗口地址投递开关与状态，按开窗会话投递操作与回执，按角色库存实例发布 `Committed`。副本同步也会触发 `Committed`，避免重复执行交易。
- **先订阅再发布**　本机请求可能同步完成。先登记请求号并监听回执，回调后复核会话，操作结束或窗口停用时释放订阅。

## 背包交互

战斗按 Tab 开关背包。[LocalRoleBackpack](Inventory/LocalRoleBackpack.cs) 和 `LoadoutTemplateUI` 的 `roleAddress` 应指向同一玩家根对象。[整备界面](UI/Lobby/Workshop.cs)和[整备控制器](Inventory/WorkshopEquipment.cs)用本次窗口的 GameObject 作地址。

| 输入 | 预期与排查入口 |
| --- | --- |
| 左键拖动、R 旋转 | [LoadoutDragVisual](Inventory/LoadoutTemplate/Presentation/LoadoutDragVisual.cs) 以指针选容器，按抓取格和目标格距计算原点。旋转时抓取格随物品转动 |
| Ctrl + 左键 | 战斗只拾取，丢弃须拖到地面。整备可与当前仓库页双向存取。按下和点击时都须按住 Ctrl，已拖动或来源快照变化时跳过 |
| Esc、切页、关窗 | Esc 和切换装备、健康页可撤销尚未提交的拖动。[关窗](Inventory/LoadoutTemplate/Presentation/LoadoutWindowUI.cs)先还原物品，再隐藏 Canvas。拖动或等待回执时不能翻仓库页 |
| 横拖角色 | [LoadoutCharacterPreview](UI/LoadoutCharacterPreview.cs) 只接受从角色画面开始的拖动。[LoadoutPortrait](UI/LoadoutPortrait.cs) 旋转预览镜头和灯，隐藏时停用展示台，销毁时释放纹理 |

**快捷选位**　[LoadoutDragController](Inventory/LoadoutTemplate/Presentation/LoadoutDragController.cs) 从右栏取物时依次查背包、弹挂、口袋的空位。每处先试原朝向，长宽不同时再试旋转，最后查兼容的空装备槽。保险箱内格留给手动放置。

**提交与回执**　[LoadoutOperations](Inventory/LoadoutTemplate/LoadoutOperations.cs) 判定落点。[LocalLoadoutWindow](Inventory/LoadoutTemplate/LocalLoadoutWindow.cs) 将整备操作交给本地事务，对局操作经 [InventorySession](Network/InventorySession.cs) 交主机复核。远端快照可能先于回执到达，来源图标消失时仍按会话和请求号等回执。8 秒超时只结束界面等待，重试前核对最新库存。

## 编写与精简

- 类型用 PascalCase，可挂载组件与文件同名。类型和方法上方用一句中文说明职责。每个源码文件最多 500 行，含注释和空行。
- 编辑器工具放对应功能的 `Editor` 目录。需要挂到运行对象的[回放采样时钟](Animation/AnimationStudyFrameClock.cs)放在目录外，用 `UNITY_EDITOR` 限定。跨目录移动先查 `.asmdef` 的归属和引用方向。
- 从输入追到最终写入，合并重复判断和纯转发。先保留迁移数据，再移除旧入口、旧分支和失效标定，接入新实现后查残留引用。
- 可独立变化的参数分开维护。共享标定在编辑期生成，运行时只维护角色自身状态。缓存要有失效与释放时机。
- 以实施前的工作区为基线，计入新增、删除和未跟踪文件。分别统计运行时与编辑器源码，资源和生成数据单列。区分调用次数、内存估算与实测耗时。
