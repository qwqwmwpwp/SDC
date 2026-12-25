# 预制体与数据

预制体按对象命名，配置按对象与用途命名。类型定义放在 [Code](../Code/README.md)，源素材放在 [Art](../Art/README.md)。改共享配置前，用 `.meta` 中的 GUID 查引用，再看变体与场景覆盖。

## 大厅与整备

[大厅场景](../Scenes/Lobby.unity)独立放置[输入系统](UI/InventoryEventSystem.prefab)，由 [LobbyCanvas](../Code/UI/Lobby/LobbyCanvas.cs) 引用[各页面](UI/大厅/)。[车站大厅.asset](UI/车站大厅.asset)配置角色顺序和初始仓库。存档和房间使用角色下标，新增角色放在列表末尾。

- **按钮错位**　[主菜单](UI/大厅/主菜单.prefab)的 `TitleMenu.entries` 依次为开始、联机、设置、退出、创建、加入。逐项核对点击区域 `area`、标签 `label` 和高亮图 `highlighted`。
- **初始物品不符**　[本地档案](../Code/UI/Lobby/LocalProfile.cs)优先读 `Loadout.json`，再读备份。`startingStock` 只填充新档仓库的第一页。新档随身装备取大厅角色列表第 0 项，先查[角色基底](Characters/角色基底.prefab)对[角色装备控制器](Inventory/角色装备控制器.prefab)的覆盖，再查默认玩家的覆盖。

## 背包界面

打开[背包UI管理器](UI/背包UI管理器.prefab)调整共用三栏，参考分辨率为 1920 × 1080。大厅和战场的差异分别在[角色整备](UI/大厅/角色整备.prefab)和[战斗界面](UI/战斗界面.prefab)的嵌套实例上调整。

| 要改什么 | 修改位置与生效条件 |
| --- | --- |
| 角色和装备 | [角色展示](UI/角色展示.prefab) 调画面区域、阴影和生命条。[角色预览](../Code/UI/LoadoutCharacterPreview.cs)从 `Player.Appearance` 取得纯外观预制体，名称、预览取景与持枪偏移在 [CharacterAppearance](../Code/Models/CharacterAppearance.cs) 上调。六个装备槽共用[通用物品槽UI](UI/通用物品槽UI.prefab) |
| 标题和格距 | [背包](UI/背包.prefab) 的 `ContainerUI` 管理标题、容量和本体槽。按画布单位计，随身格 `cellSize` 为 68 × 68，地面和仓库格边长 `externalCellSize` 为 96，格间距 `spacing` 为 1 |
| 边框和反馈 | `ContainerUI → Grid View` 调整外线、内线宽度，默认 2 和 1.5。格线颜色在 `ItemLayer → LoadoutFrame`，底色与放置反馈在[单元格](UI/单元格.prefab)。[物品UI](UI/物品UI.prefab) 单独控制物品整框、名称和数量 |
| 提示和页签 | [物品信息](UI/物品信息.prefab) 显示悬浮详情和操作结果。[LoadoutLeftTabsUI](../Code/Inventory/LoadoutTemplate/Presentation/LoadoutLeftTabsUI.cs) 控制页签。改键时核对[战斗提示](UI/战斗标识与操作提示.prefab)和 `Workshop` 的整备提示 |

**改容量**　`LoadoutFrame.previewGrid` 只画编辑器示例。运行时标题显示已占格数与有效格总数。随身容器在[角色装备控制器](Inventory/角色装备控制器.prefab)的 `BackpackContainerController` 上选 `layoutMode`，矩形用 `gridSize`，异形用 `validCells`，当前最多 5 列。地面行数见 [LootSource](../Code/Inventory/LoadoutTemplate/LootSource.cs)，仓库页数和行数见 [LoadoutKit](../Code/Inventory/LoadoutTemplate/LoadoutKit.cs)。

**改层级**　`ItemLayer` 直接挂在 `gridRoot` 下，共用左上原点。格子根节点关闭自动布局，格线、拖动残影和浮窗关闭射线检测。[右栏列表](../Code/Inventory/LoadoutTemplate/Presentation/LootContainerListUI.cs)复用 `firstView`，追加分区从 `containerPrefab` 实例化。

**整备**　角色整备的预制体覆盖控制战斗装饰、角色预览和页签的显隐。[Workshop](../Code/UI/Lobby/Workshop.cs) 在 `Awake` 中用 `ConfigureLobby` 绑定窗口地址和仓库标题，进入页面时启用窗口，右栏显示当前仓库页。存取规则见[背包交互](../Code/README.md#背包交互)。

## 武器构建

[角色整备](UI/大厅/角色整备.prefab)的 `Workshop.buildButton` 绑定入口按钮，`gunsmithPrefab` 指向[武器构建](UI/大厅/武器构建.prefab)。在构建预制体上调整模型视口、卡片模板、引线和属性面板。试装与应用规则见[武器构建流程](../Code/README.md#武器构建)。

- **新增槽位**　先在父物品的[清单](Inventory/Manifests/)配置 `slotId` 和允许类型，再在父模型的 [ItemAssemblyModelView](../Code/Inventory/Combat/ItemAssemblyModelView.cs) 上以同名 `slotId` 绑定 `slotMounts` 挂点。枪身提供 `magazine`、`muzzle`、`rail`，[基础镜座](Weapons/Basic_Optic_Mount.prefab)提供 `optic`。装上镜座才会出现瞄具槽。
- **卡片与引线**　`GunsmithView.slots.styles` 按槽名配置图标、锚点、引线颜色和卡片偏移。样式缺失时使用默认值。模型或挂点缺失先查[手持模型](#物品与手持模型)，再核对父件上的挂点和配件模型。

## 战场装配

[大厅](../Scenes/Lobby.unity)的 [MatchSession](../Code/Match/MatchSession.cs) 通过 `lobby` 取玩家列表，通过 `enemyPrefab` 引用[敌人](Characters/Enemy.prefab)的输入组件。编辑器直接从战场启动也沿用档案选择，新档默认使用第 0 个角色。

在地图根节点的 [Battlefield](../Code/Match/Battlefield.cs) 上检查以下引用。

| 字段 | 装配方式 |
| --- | --- |
| `playerSpawn` | 用 Transform 标记单机玩家或房主的出生位姿。主机为其他玩家在附近选位 |
| `enemySpawns` | 每项的 `origin` 指定出生位姿，`patrolPoints` 按巡逻顺序排列。单机或主机在绑定输入时传入路线，客机按主机下发的位姿生成副本 |
| `cameraRig` | 指向本图[战斗镜头](战斗镜头.prefab)实例中 `Camera Target` 上的 `ShoulderCameraRig`。主相机、虚拟相机、准星和渐隐 Shader 随预制体配置，见[镜头调参](../../Docs/Camera.md#调整镜头) |
| `battleUI` | 指向本图[战斗界面](UI/战斗界面.prefab)的 [BattleUI](../Code/UI/BattleUI.cs)，由它绑定生命与武器 HUD、背包、角色预览和健康面板。准星与枪口受阻标志由战斗镜头管理 |

战场在停用的「待入场角色」节点下实例化角色，绑定身份、输入和同步端后才激活。本机角色激活时绑定镜头与 HUD，退场时先解绑再销毁角色。

## 角色配置

[默认玩家](Characters/player.prefab)和[照小兔](Characters/player_照小兔.prefab)共用[角色基底](Characters/角色基底.prefab)和[战斗 Rig](Characters/战斗Rig.prefab)，各自绑定[外观](Characters/外观/)与骨骼。[敌人](Characters/Enemy.prefab)继承默认玩家，移除玩家输入组件并覆盖 `inputPipelines[0]`。入场阵营由 `Player.Configure` 指定。

| 要改什么 | 配置入口 |
| --- | --- |
| 输入来源 | 在角色根节点挂载输入组件，按采集顺序填入 `Player.inputPipelines`。基底上的玩家输入绑定 [PlayerActions](../Code/Input/PlayerActions.inputactions)。改动数组后核对敌人变体的槽位和引用，见[替换规则](../Code/Behavior/README.md#输入源接入与替换) |
| 刚体速度、加速、制动和转向 | 共同参数在角色基底的 [Player](../Code/Player.cs) 上修改，再检查两款玩家与敌人变体的覆盖 |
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
- **手持与改装预览**　[ResolveGrips](../Code/Inventory/CharacterEquipment.cs) 依次查物品定义的 `heldPrefab`、清单的 `HeldPrefab` 和装备片段的 `EquipPrefab`。[MetalRifle](Inventory/Definitions/MetalRifle.asset) 与 [AK47](Inventory/Definitions/AK47.asset) 共用[金属步枪清单](Inventory/Manifests/金属步枪_写实.asset)。前者沿用[清单模型](Weapons/Weapon_Rifle_Real_Metal_Held.prefab)，后者指定 [AK47 模型](Weapons/AK47.prefab)。
- **预览缺失**　[展示台](../Code/UI/Lobby/GunsmithStage.cs)读取枪械根节点的 `WeaponGrips`，检查 `AimAxis`、`ShotView` 和 `ShotView` 同节点的 `ItemAssemblyModelView`。配件优先取自身模型，缺省时取父槽的 `fallbackModel`。AK47 和金属步枪的弹匣分别绑定[AK47 弹匣](Weapons/AK47_Magazine.prefab)和[步枪弹匣](Weapons/Rifle_30_Magazine.prefab)。
