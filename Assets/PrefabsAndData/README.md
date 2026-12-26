# 预制体与数据

预制体按对象命名，配置按对象与用途命名。类型定义放在 [Code](../Code/README.md)，源素材放在 [Art](../Art/README.md)。改共享配置前，用 `.meta` 中的 GUID 查引用，再看变体与场景覆盖。

## 大厅与整备

[大厅场景](../Scenes/Lobby.unity)独立放置[输入系统](UI/InventoryEventSystem.prefab)，由 [LobbyCanvas](../Code/UI/Lobby/LobbyCanvas.cs) 引用[各页面](UI/大厅/)。[车站大厅.asset](UI/车站大厅.asset) 的 `runtime` 指向[角色基底](Characters/角色基底.prefab)，`characters` 登记[战斗模型](#角色配置)的名称和资源路径。存档和房间使用角色下标，新增角色放在列表末尾。

- **按钮错位**　[主菜单](UI/大厅/主菜单.prefab)的 `TitleMenu.entries` 依次为开始、联机、设置、退出、创建、加入。逐项核对点击区域 `area`、标签 `label` 和高亮图 `highlighted`。
- **初始物品不符**　[本地档案](../Code/UI/Lobby/LocalProfile.cs)优先读 `Loadout.json`，再读备份。新档默认选择第 0 个模型，随身装备取角色基底中[角色装备控制器](Inventory/角色装备控制器.prefab)的槽位和容器覆盖。`startingStock` 只填充新档仓库的第一页。

## 背包界面

打开[背包UI管理器](UI/背包UI管理器.prefab)调整共用三栏，参考分辨率为 1920 × 1080。大厅和战场的差异分别在[角色整备](UI/大厅/角色整备.prefab)和[战斗界面](UI/战斗界面.prefab)的嵌套实例上调整。

| 要改什么 | 修改位置与生效条件 |
| --- | --- |
| 角色和装备 | 大厅只复用装备槽。战斗背包在[背包UI管理器](UI/背包UI管理器.prefab)绑定[展示台](UI/角色展示台.prefab)和待机片段，在[角色展示](UI/角色展示.prefab)调整画面、阴影和生命条。六个装备槽共用[通用物品槽UI](UI/通用物品槽UI.prefab) |
| 标题和格距 | [背包](UI/背包.prefab)的 [ContainerUI](../Code/Inventory/LoadoutTemplate/Presentation/ContainerUI.cs) 管理标题、容量和本体槽。随身和落地容器内格用 `cellSize`（68 × 68），地面散物、仓库等 `ContainerKind.None` 格用 `externalCellSize`（边长 96）。格间距 `spacing` 为 1，均按画布单位计 |
| 边框和反馈 | `ContainerUI → Grid View` 调整外线、内线宽度，默认 2 和 1.5。格线颜色在 `ItemLayer → LoadoutFrame`，底色与放置反馈在[单元格](UI/单元格.prefab)。[物品UI](UI/物品UI.prefab) 单独控制物品整框、名称和数量 |
| 提示和页签 | [物品信息](UI/物品信息.prefab) 显示悬浮详情和操作结果。[LoadoutLeftTabsUI](../Code/Inventory/LoadoutTemplate/Presentation/LoadoutLeftTabsUI.cs) 控制页签。改键时核对[战斗提示](UI/战斗标识与操作提示.prefab)和 `Workshop` 的整备提示 |

**改容量**　`LoadoutFrame.previewGrid` 只画编辑器示例。运行时标题显示已占格数与有效格总数。在[角色装备控制器](Inventory/角色装备控制器.prefab)的 `BackpackContainerController` 上选 `layoutMode`，矩形用 `gridSize`，异形用 `validCells`，最多 5 列。地面散物行数见 [LootSource](../Code/Inventory/LoadoutTemplate/LootSource.cs)，仓库页数和行数见 [LoadoutKit](../Code/Inventory/LoadoutTemplate/LoadoutKit.cs)。改容器形状或仓库容量前先查[旧档兼容](../../Docs/Inventory.md#存档与出战)。

**改层级**　`ItemLayer` 直接挂在 `gridRoot` 下，共用左上原点。格子根节点关闭自动布局，格线、拖动残影和浮窗关闭射线检测。[右栏列表](../Code/Inventory/LoadoutTemplate/Presentation/LootContainerListUI.cs)复用 `firstView`，追加分区从 `containerPrefab` 实例化。

**整备**　角色整备的预制体覆盖控制战斗装饰、角色预览和页签的显隐。[Workshop](../Code/UI/Lobby/Workshop.cs) 在 `Awake` 中用 `ConfigureLobby` 绑定窗口地址和仓库标题，进入页面时启用窗口，右栏显示当前仓库页。存取规则见[背包交互](../../Docs/Inventory.md#背包交互)。

## 武器构建

[角色整备](UI/大厅/角色整备.prefab)的 `Workshop.buildButton` 绑定入口按钮，`gunsmithPrefab` 指向[武器构建](UI/大厅/武器构建.prefab)。在构建预制体上调整模型视口、卡片模板、引线和属性面板。试装与应用规则见[武器构建流程](../../Docs/Inventory.md#武器构建)。

- **新增槽位**　先在父物品的[清单](Inventory/Manifests/)配置 `slotId` 和允许类型，再在父模型的 [ItemAssemblyModelView](../Code/Inventory/Combat/ItemAssemblyModelView.cs) 上以同名 `slotId` 绑定 `slotMounts` 挂点。枪身提供 `magazine`、`muzzle`、`rail`，[基础镜座](Resources/Weapons/Basic_Optic_Mount.prefab)提供 `optic`。装上镜座才会出现瞄具槽。
- **卡片与引线**　`GunsmithView.slots.styles` 按槽名配置图标、锚点、引线颜色和卡片偏移。样式缺失时使用默认值。模型或挂点缺失先查[手持模型](#物品与手持模型)，再核对父件上的挂点和配件模型。

## 战场装配

[大厅](../Scenes/Lobby.unity)的 [MatchSession](../Code/Match/MatchSession.cs) 通过 `lobby` 取得角色基底和模型目录。单机及需要 AI 的联机主机还通过 `enemyPrefab` 引用[敌人](Characters/Enemy.prefab)的输入组件。编辑器直接从战场启动也沿用档案选择。

在地图根节点的 [Battlefield](../Code/Match/Battlefield.cs) 上检查以下引用。

| 字段 | 装配方式 |
| --- | --- |
| `playerSpawn`、`rivalSpawns` | 单机和房主使用主出生点，合作队友在附近选位。对战和混合模式的对手优先在敌对锚点及外围找远离存活者的空位，无解再回主出生点附近。补入者确认库存后选点，重连沿用原角色 |
| `enemySpawns` | 每项的 `origin` 指定出生位姿，`patrolPoints` 按巡逻顺序排列。纯对抗可留空数组，不生成 AI，但主机初始化仍会检查已有条目的 `origin`，缺失会阻止载入 |
| `duration`、`exits` | 局时按秒配置，训练场 600 秒，工厂 900 秒。至少配置一个[撤离点](../Code/Match/RaidState.cs)，每项的半径和等待时间都须为正。用世界坐标标记脚下位置，垂直距离须小于 1.8 米 |
| `loot` | 每个[物资点](../Code/Inventory/InventoryGround.cs)填世界坐标、名称与条目。每条指定已登记的物品定义、数量和独立生成概率。枪械可填兼容弹匣。容器每件单独投放，不能投放口袋或保险箱。生成规则见 [MapLoot](../Code/Inventory/LoadoutTemplate/MapLoot.cs) |
| `cameraRig` | 指向本图[战斗镜头](战斗镜头.prefab)实例中 `Camera Target` 上的 `ShoulderCameraRig`。主相机、虚拟相机、准星和渐隐 Shader 随预制体配置，见[镜头调参](../../Docs/Camera.md#调整镜头) |
| `battleUI` | 指向本图[战斗界面](UI/战斗界面.prefab)的 [BattleUI](../Code/UI/BattleUI.cs)，由它绑定生命与武器 HUD、背包、角色预览和健康面板。准星与枪口受阻标志由战斗镜头管理 |

**远距巡逻。** 要让存活的敌人[进入休眠](../../Docs/LocalLoading.md#巡逻与休眠)，敌人模板的 `inputPipelines` 只配一个 `EnemyInputPipeline`。检查起点脚下支撑和胶囊空间。有路点且步速大于零时，起点与各路点要能在 0.45 米内采到 NavMesh，整条路线可达且通畅。[路线校验](../Code/Input/PatrolJourney.cs)失败时保留活动实例。无路点或步速为零时可原地等待。

**撤离点配置。** `opensAfter` 是开局至首次开放的秒数，`wait` 是连续停留时间，`capacity` 是每批名额，0 表示不限人数。`interval` 从本批发车起算。设置名额、间隔或公共凭证都会启用批次。`pass` 可选无凭证、个人或公共。公共凭证另用 `boarding` 设置交票后的上车时间。凭证查[定义](Inventory/Definitions/ExtractionPass.asset)和[清单](Inventory/Manifests/撤离凭证.asset)，实际班次见[训练场示例](../../Docs/Project.md#搜索与撤离)。

**本机装配。** 检查 `BattleUI` 已启用，除生命、武器、背包、预览和健康面板外，[raid](../Code/UI/RaidHud.cs) 的 `root`、`action`、`clock`、`routes`、`hint`、`marker` 也须绑定。缺项会阻止本机视图打开。两端按场景数组下标对应撤离点和物资标记，修改顺序时同步更新地图。

[ActorVisibility](../Code/Match/ActorVisibility.cs) 同步装配本人模型，异步加载视距内的其他模型。载入期间使用[轮廓材质](Characters/载入轮廓.mat)，存活角色首次提交动画后才一起切换外形和受击区。

## 角色配置

- **逻辑模板**　玩家和客机副本使用[角色基底](Characters/角色基底.prefab)。单机和主机的 AI 使用基底变体[敌人](Characters/Enemy.prefab)，替换输入组件和 `inputPipelines[0]`。两种模板都不挂模型。`Player.Configure` 从[战场角色记录](../Code/Match/BattleActor.cs)接入阵营和生命数据。
- **战斗模型**　[默认角色](Resources/Characters/player.prefab)和[照小兔](Resources/Characters/player_照小兔.prefab)的根节点挂 [ActorModel](../Code/Models/ActorModel.cs)，各自绑定骨骼、[战斗 Rig](Characters/战斗Rig.prefab)、受击区和布娃娃。登记到大厅时，`resource` 填相对 `Resources` 的无扩展名路径，如 `Characters/player`。名称须与外观的 `DisplayName` 一致。
- **纯外观**　[外观预制体](Characters/外观/)保留 Animator 和角色装饰，在战斗模型的嵌套实例上配置控制器、Rig 和碰撞体。[装配检查](../Code/Animation/Editor/CharacterPrefabBindings.cs)从嵌套实例更新 `ActorModel.Appearance`。[背包预览](../Code/UI/LoadoutCharacterPreview.cs)通过 `Player.Appearance` 取已入场角色的纯外观，名称、取景和持枪偏移在 [CharacterAppearance](../Code/Models/CharacterAppearance.cs) 上调。

| 要改什么 | 配置入口 |
| --- | --- |
| 输入来源 | 在角色根节点挂载输入组件，按采集顺序填入 `Player.inputPipelines`。基底上的玩家输入绑定 [PlayerActions](../Code/Input/PlayerActions.inputactions)。改动数组后核对敌人变体的槽位和引用，见[替换规则](../Code/Behavior/README.md#输入源接入与替换) |
| 刚体速度、加速、制动和转向 | 在角色基底的 [Player](../Code/Player.cs) 上修改，再检查敌人变体的覆盖 |
| 走跑参考速度、弧线跑转速与倒地时序 | 角色基底与两款战斗模型的 `gaitSettings` 共用 [PlayerAnimations.asset](Characters/PlayerAnimations.asset)。换标定时核对两端，角色未加载模型时也要推进倒地和起身 |
| 状态、片段、混合树 | 共用 [player.controller](Characters/player.controller) |
| 生命、部位容量、伤害倍率和受击门槛 | 共用 [CharacterCombatStats.asset](Characters/CharacterCombatStats.asset) |

## 动画标定与绑定

[绑定工具](../Code/Animation/Editor/CharacterControllerBindings.cs)随相关资源导入校验战斗模型和大厅目录。也可在 `ActorModel` 组件菜单选择「更新动画状态与步态」。同一份标定只能对应一个控制器。进入 Play Mode 和构建时还会检查场景覆盖，校验失败会阻止运行或构建。

- **战斗 Rig**　`RigBuilder` 依次启用 `Foot Grounding`、`Upper Body Offset`、`Weapon and Hands`、`Legs and Feet`。脚底探测使用的移动胶囊由角色装配时绑定。武器挂点放在 `spine_05` 下，避开锁骨、颈和头的子树，先求瞄准再求双臂 IK。
- **受击绑定**　使用[局部受击](../../Docs/Animation.md#局部受击)时，`rigPose.torsoBend` 绑定 `Upper Body Offset/Torso` 的 `OverrideTransform`。约束目标为 `root/pelvis/spine_01`，空间用 `Pivot`，来源留空，位置权重为零。单改[受击片段](../Art/README.md#制作局部受击片段)或遮罩只校验局部层，缺片只跳过对应反馈。
- **共享标定**　[FootTrackBaker](../Code/Animation/Editor/FootTrackBaker.cs) 按 [CharacterMotion](../Code/Animation/CharacterMotion.cs) 编号保存双脚承重和相对位置，按片段依赖更新。重排编号时同步迁移轨迹。[InjuryTrackBaker](../Code/Animation/Editor/InjuryTrackBaker.cs) 合并同组模型的倒地与起身采样，只保存需要修正的部位轨迹。
- **绑定失败**　先查[控制器布局](../../Docs/Animation.md#当前控制器约定)、必需状态、支撑通道和速度标定。必需项失败保留原标定。单个跑停或掉头槽缺片时先用其他有效候选，全缺才回到普通步态。

## 物品与手持模型

- **显示与占格**　[Definitions](Inventory/Definitions/) 配置名称、[图标](../Art/README.md#背包素材)和装备类型，[SlotRules](Inventory/SlotRules/) 控制可放位置。[创建物品](../Code/Inventory/LoadoutTemplate/LoadoutItemDefinition.cs)时，有运行时实例就按[装配结果](../Code/Inventory/Items/ItemAssemblySizeCalculator.cs)取尺寸，否则用定义的 `size`。
- **恢复与登记**　[恢复物品](../Code/Inventory/LoadoutTemplate/LoadoutReplicaItems.cs)时，`definitionId` 须能从初始槽位、容器本体与内容或 `runtimeItemDefinitions` 查到。留空时用资产名，改名前须保留[旧档使用的编号](../../Docs/Inventory.md#存档与出战)。[清单](Inventory/Manifests/)定义运行时片段，按类型恢复时还须用完整类型标签在[物品清单目录](Inventory/物品清单目录.asset)登记。
- **手持与改装预览**　[ResolveGrips](../Code/Inventory/CharacterEquipment.cs) 依次查物品显示数据的 `HeldModel`、清单的 `HeldModel` 和装备片段的 `EquipModel`。[MetalRifle](Inventory/Definitions/MetalRifle.asset) 与 [AK47](Inventory/Definitions/AK47.asset) 共用[金属步枪清单](Inventory/Manifests/金属步枪_写实.asset)。前者沿用[清单模型](Resources/Weapons/Weapon_Rifle_Real_Metal_Held.prefab)，后者在定义的 `heldModel.path` 填 `Weapons/AK47`，指向 [AK47 模型](Resources/Weapons/AK47.prefab)。
- **预览缺失**　[展示台](../Code/UI/Lobby/GunsmithStage.cs)读取枪械根节点的 `WeaponGrips`，检查 `AimAxis`、`ShotView` 和 `ShotView` 同节点的 `ItemAssemblyModelView`。配件优先取自身模型，缺省时取父槽的 `fallbackModel`。AK47 和金属步枪的弹匣分别绑定[AK47 弹匣](Resources/Weapons/AK47_Magazine.prefab)和[步枪弹匣](Resources/Weapons/Rifle_30_Magazine.prefab)。
