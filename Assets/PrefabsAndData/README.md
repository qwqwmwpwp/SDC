# 预制体与数据

预制体按对象命名，配置按对象与用途命名。类型定义放在 [Code](../Code/README.md)，源素材放在 [Art](../Art/README.md)。改共享配置前，用 `.meta` 中的 GUID 查引用，再看变体与场景覆盖。

## 大厅与整备

[车站大厅.asset](UI/车站大厅.asset) 绑定两款角色、[输入系统](UI/InventoryEventSystem.prefab)、[背包界面](#背包界面)和[大厅素材](../Art/UI/Lobby/)。

- **按钮错位**　`normal` 和 `active` 都按 [TitleMenu](../Code/UI/Lobby/TitleMenu.cs) 的顺序配置。依次为 `play`、`lobby`、`settings`、`quit`、`create`、`join`。
- **初始物品不符**　[本地档案](../Code/UI/Lobby/LocalProfile.cs)优先读 `Loadout.json`，再读备份。`startingStock` 只填充新档仓库的第一页。新档随身装备看玩家预制体对[角色装备控制器](Inventory/角色装备控制器.prefab)的覆盖。

## 背包界面

打开[背包UI管理器](UI/背包UI管理器.prefab)调整三栏，参考分辨率为 1920 × 1080。管理器开启 Canvas 供预览，两款[玩家预制体](#角色配置)保持开局隐藏。

| 要改什么 | 修改位置与生效条件 |
| --- | --- |
| 角色和装备 | [角色展示](UI/角色展示.prefab) 调画面区域、阴影和生命条。管理器的 `LoadoutCharacterPreview` 绑定待机片段，照小兔覆盖模型、名称和附属运动。六个装备槽共用[通用物品槽UI](UI/通用物品槽UI.prefab) |
| 标题和格距 | [背包](UI/背包.prefab) 的 `ContainerUI` 管理标题、容量和本体槽。按画布单位计，随身格 `cellSize` 为 68 × 68，地面和仓库格边长 `externalCellSize` 为 96，格间距 `spacing` 为 1 |
| 边框和反馈 | `ContainerUI → Grid View` 调整外线、内线宽度，默认 2 和 1.5。格线颜色在 `ItemLayer → LoadoutFrame`，底色与放置反馈在[单元格](UI/单元格.prefab)。[物品UI](UI/物品UI.prefab) 单独控制物品整框、名称和数量 |
| 提示和页签 | [物品信息](UI/物品信息.prefab) 显示悬浮详情和操作结果。[LoadoutLeftTabsUI](../Code/Inventory/LoadoutTemplate/Presentation/LoadoutLeftTabsUI.cs) 控制页签。改键时核对[战斗提示](UI/战斗标识与操作提示.prefab)和 `Workshop` 的整备提示 |

**改容量**　`LoadoutFrame.previewGrid` 只画编辑器示例。运行时标题显示已占格数与有效格总数。随身容器在[角色装备控制器](Inventory/角色装备控制器.prefab)的 `BackpackContainerController` 上选 `layoutMode`，矩形用 `gridSize`，异形用 `validCells`，当前最多 5 列。地面行数见 [LootSource](../Code/Inventory/LoadoutTemplate/LootSource.cs)，仓库页数和行数见 [LoadoutKit](../Code/Inventory/LoadoutTemplate/LoadoutKit.cs)。

**改层级**　`ItemLayer` 直接挂在 `gridRoot` 下，共用左上原点。格子根节点关闭自动布局，格线、拖动残影和浮窗关闭射线检测。[右栏列表](../Code/Inventory/LoadoutTemplate/Presentation/LootContainerListUI.cs)复用 `firstView`，追加分区从 `containerPrefab` 实例化。

**整备**　[Workshop](../Code/UI/Lobby/Workshop.cs) 在激活前调用 `ConfigureLobby`。大厅隐藏战斗装饰、角色预览和页签，右栏显示当前仓库页。存取规则见[背包交互](../Code/README.md#背包交互)。

## 角色配置

[默认玩家](Characters/player.prefab)和[照小兔](Characters/player_照小兔.prefab)各自独立。[敌人](Characters/Enemy.prefab)继承默认玩家，移除玩家输入组件并覆盖 `inputPipelines[0]`。入场阵营由 `Player.Configure` 指定。

[战场](../Code/Match/Battlefield.cs)从大厅登记的模型预制体生成玩家，地图上的 `playerTemplate` 提供出生位置。直接从战场启动时，`sceneModel` 参与档案初始化，已有存档可指定其他模型。敌人从场景中的 `enemyTemplates` 生成，保留巡逻点等实例覆盖。

| 要改什么 | 配置入口 |
| --- | --- |
| 输入来源 | 在角色根节点挂载输入组件，按采集顺序填入 `Player.inputPipelines`。改动数组后核对敌人变体的槽位和引用，见[替换规则](../Code/Behavior/README.md#输入源接入与替换) |
| 刚体速度、加速、制动和转向 | 修改实际生成来源上的 [Player](../Code/Player.cs) 参数。两款玩家分别检查，敌人另查变体和场景覆盖 |
| 走跑混合参考速度、弧线跑转速 | 两款角色共用 [PlayerAnimations.asset](Characters/PlayerAnimations.asset) |
| 状态、片段、混合树 | 共用 [player.controller](Characters/player.controller) |
| 生命、部位容量、伤害倍率和受击门槛 | 共用 [CharacterCombatStats.asset](Characters/CharacterCombatStats.asset) |

## 动画标定与绑定

[绑定工具](../Code/Animation/Editor/CharacterControllerBindings.cs)随相关资源导入刷新两款玩家预制体，也可在 `Player` 组件菜单选择「更新动画状态与步态」。

- [FootTrackBaker](../Code/Animation/Editor/FootTrackBaker.cs) 按 [CharacterMotion](../Code/Animation/CharacterMotion.cs) 编号将双脚承重和相对位置写入 `PlayerAnimations.asset`。枚举重排可能让同长度的轨迹错位，按动作名迁移或升级烘焙版本后重建。
- 绑定失败先查[控制器布局](../../Docs/Animation.md#当前控制器约定)、必需状态、支撑通道和速度标定。必需项失败保留原标定。单个跑停或掉头槽缺片时先用其他有效候选，全缺才回到普通步态。

## 物品与手持模型

- **显示与占格**　[Definitions](Inventory/Definitions/) 配置名称、[图标](../Art/README.md#背包素材)和装备类型，[SlotRules](Inventory/SlotRules/) 控制可放位置。[创建物品](../Code/Inventory/LoadoutTemplate/LoadoutItemDefinition.cs)时，有运行时实例就按[装配结果](../Code/Inventory/Items/ItemAssemblySizeCalculator.cs)取尺寸，否则用定义的 `size`。
- **恢复与登记**　[恢复物品](../Code/Inventory/LoadoutTemplate/LoadoutReplicaItems.cs)时，`definitionId` 须能从初始槽位、容器本体与内容或 `runtimeItemDefinitions` 查到。[清单](Inventory/Manifests/)定义运行时片段，按类型恢复时还须用完整类型标签在[物品清单目录](Inventory/物品清单目录.asset)登记。
- **手持外观**　优先用定义的 `heldPrefab`，再取清单。[MetalRifle](Inventory/Definitions/MetalRifle.asset) 与 [AK47](Inventory/Definitions/AK47.asset) 共用[金属步枪清单](Inventory/Manifests/金属步枪_写实.asset)。前者沿用[清单模型](Weapons/Weapon_Rifle_Real_Metal_Held.prefab)，后者指定 [AK47 模型](Weapons/AK47.prefab)。
