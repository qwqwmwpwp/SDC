# 库存与武器构建

开局只复制随身装备，战中使用独立库存。个人结算时按结果替换本机随身清单，仓库和待领物品留在本机。

## 存档与出战

| 阶段 | 数据与排查入口 |
| --- | --- |
| 大厅读档 | [LocalProfile](../Assets/Code/UI/Lobby/LocalProfile.cs) 依次读取 `Application.persistentDataPath/Loadout.json` 和 `.bak` 备份。无档时按[大厅配置](../Assets/PrefabsAndData/README.md#大厅与整备)建新档。已有档案均无法读取时，使用临时装备并保留原文件 |
| 准备出战 | [LoadoutKit](../Assets/Code/Inventory/LoadoutTemplate/LoadoutKit.cs) 打包选槽和[十个随身槽位](../Assets/Code/Inventory/LoadoutTemplate/LoadoutSlots.cs)。客机收到载图通知时锁定本次整备，单机和房主在首次放行时锁定 |
| 进入战场 | 单机或主机按本地物品定义和容器形状校验清单，给物品重新编号。[BattleInventory](../Assets/Code/Inventory/BattleInventory.cs) 管理本局库存。已入场角色重连时沿用原库存，[AI 休眠](LocalLoading.md#恢复与排查)时库存交还战场记录 |
| 联机同步 | [InventorySession](../Assets/Code/Network/InventorySession.cs) 向本人发送私有库存，首次完整应用后才确认入场。其他观察者只收到[当前手持与可见穿戴](../Assets/Code/Inventory/LoadoutTemplate/RoleLoadoutController.Replica.cs)，看不到备用枪和容器内容 |

**旧档兼容。** [物品定义](../Assets/PrefabsAndData/README.md#物品与手持模型)按 `DefinitionId` 恢复。用资产名作编号的定义改名前，将旧名称填入 `definitionId`。缩格先查旧物品是否越界。变更[槽位编号](../Assets/Code/Inventory/LoadoutTemplate/LoadoutUIContracts.cs)或仓库页数时需兼容旧顺序。只有含待领物品的本地库存用格式 2，在仓库页后追加待领清单。普通存档、出战和结算仍用格式 1。

## 个人结算与恢复

- **撤离成功**　[战果快照](../Assets/Code/Inventory/BattleSettlement.cs)保留结束时的全部随身装备、装配和物资。按局号和角色号写回一次，重复战果不会覆盖之后的整备。
- **阵亡、放弃或超时**　仅保留结束时的保险箱及箱内物品。原来穿戴口袋的角色会补回空口袋。阵亡和放弃产生可搜索的遗物，超时不生成遗物。
- **主机异常关闭**　已结算者保留结果。未结算者可先重连，或在大厅选择「恢复整备」，放弃本局新增物资。按已收到的排除清单扣除其他人已确认带出的原物，包括被拆走的配件。限制见[本地档案取舍](Decisions.md#事件与数据归属)。
- **原容器或父件已被带出**　[恢复逻辑](../Assets/Code/Inventory/LoadoutTemplate/LoadoutKit.Recovery.cs)保留未被带出的内容和配件，依次尝试兼容的空装备槽、随身容器、仓库。放不下的随档保存，腾出空间后重新打开整备时[自动领取](../Assets/Code/UI/Lobby/LocalProfile.cs)。

## 背包交互

- **大厅**　[Workshop](../Assets/Code/UI/Lobby/Workshop.cs) 和[整备控制器](../Assets/Code/Inventory/WorkshopEquipment.cs) 共用内嵌窗口的 GameObject 作地址。每次进入整备新建会话，翻页只切换仓库来源。
- **战斗**　Tab 开关背包。[BattleUI.Bind](../Assets/Code/UI/BattleUI.cs) 在启用窗口前调用 `ConfigureBattle`，与 [LocalRoleBackpack](../Assets/Code/Inventory/LocalRoleBackpack.cs) 共用本机玩家根对象作地址。

| 输入 | 预期行为 |
| --- | --- |
| 左键拖动、R 旋转 | [拖动逻辑](../Assets/Code/Inventory/LoadoutTemplate/Presentation/LoadoutDragVisual.cs)以指针选容器，按抓取格和目标格距计算原点。旋转时抓取格随物品转动 |
| Ctrl + 左键 | 整备与当前仓库页双向存取。战斗只快捷拾取，丢弃须拖到地面。按下和点击时均须按住 Ctrl，已拖动或来源快照变化时跳过 |
| Esc、切页、关窗 | Esc 或切换装备与健康页可撤销未提交的拖动。[关窗](../Assets/Code/Inventory/LoadoutTemplate/Presentation/LoadoutWindowUI.cs)前还原拖动物品。拖动或等待回执时不能翻仓库页或打开武器构建 |
| 横拖角色 | 从[角色画面](../Assets/Code/UI/LoadoutCharacterPreview.cs)开始拖动，[展示台](../Assets/Code/UI/LoadoutPortrait.cs)旋转镜头和灯，隐藏时停用，销毁时释放纹理 |

[快捷选位](../Assets/Code/Inventory/LoadoutTemplate/Presentation/LoadoutDragController.cs)从右栏取物时依次查背包、弹挂、口袋。每处先试原朝向，长宽不同时再试旋转，最后查兼容的空装备槽。保险箱内格留给手动放置。

## 仓库与地面

快捷存取、拖放预览和提交共用[落点规则](../Assets/Code/Inventory/LoadoutTemplate/LoadoutOperations.cs)。

- **仓库存取**　右栏为空时先查当前页，新档只填充第一页。只有背包新入库时要求清空，交换入库也适用。旧档中已入库的非空背包仍可整理和取出。
- **切换来源**　[附近物资](../Assets/Code/Inventory/InventoryGround.cs)按距离排列。Tab 打开背包，Q、E 切换来源。地图物资和遗物只能取到空位，不能放入或交换。附近没有可写地面时追加空地面页，取空只读来源后切到可写地面。
- **角色遗物**　[掉落规则](../Assets/Code/Inventory/LoadoutTemplate/LoadoutSlots.cs)保留弹挂、背包本体和内格，口袋只交出内容，保险箱不参与。散装装备无法排入同一网格时逐件分区。移交仍失败时记录错误并尝试保留快照至关局，不重复生成可拾取来源。
- **整包落地**　把容器从装备槽拖到任一有效地面散物格，即使该格已有物品也不占格、不交换。右栏为每个容器[单列本体槽和原内格](../Assets/Code/Inventory/LoadoutTemplate/LootSource.cs)。本体只与对应装备槽交接，交换同类容器时内容物一起移动。

**回执排查。** [窗口](../Assets/Code/Inventory/LoadoutTemplate/LocalLoadoutWindow.cs)在大厅直接提交本地事务，单机和房主直连战场库存，客机经网络提交给主机。[存取会话](../Assets/Code/Inventory/LoadoutTemplate/LoadoutTransferSession.cs)按请求号去重。库存更新可能先于回执到达，来源图标消失后仍按原会话和请求号等结果。8 秒超时只结束界面等待，重试前核对最新库存。

## 武器构建

仅大厅整备开放。右键枪械通过 `LoadoutChannels.InspectWeapon` 指定实例。「武器构建」按钮优先打开手持枪，未持枪时取第一把可用枪。[构建窗口](../Assets/Code/UI/Lobby/GunsmithView.cs)叠在整备页上，背包继续接收更新，返回时保留仓库页和滚动位置。

| 操作 | 行为与排查入口 |
| --- | --- |
| 选择枪械和配件 | [GunsmithSession](../Assets/Code/Inventory/LoadoutTemplate/GunsmithSession.cs) 从装备槽、已穿戴容器和所有仓库页找枪。可用原枪部件、独立配件和弹匣，其他枪上的部件须先卸下。整备页「补满随身弹匣」只用随身独立弹匣和散装子弹 |
| 试装与对比 | 点击[槽位卡片](../Assets/Code/UI/Lobby/GunsmithSlots.cs)展开候选，悬停预览，点击换件或卸下并预检空间。左键拖动旋转，滚轮缩放，按住 Tab 对比原枪。[属性面板](../Assets/Code/UI/Lobby/GunsmithStats.cs)使用同一种参考弹计算差值 |
| 新建与重置 | 「新建预设」从裸枪开始。「重置改装」恢复打开这把枪时的装配 |
| 保存与载入 | 关闭「仅看已有配件」可试装并保存缺件搭配。档案按枪械定义和预设名保存槽位路径、配件定义。载入优先匹配同槽原件，余弹、膛弹和耐久取自实际物品 |
| 应用与返回 | 点击「应用改装」或收起候选列表后按 Enter。Esc 先关弹窗或候选列表。有未应用的改动时，返回或换枪需确认放弃试装，已保存的预设保留 |

**应用改装**

1. 缺件时只能试装和保存预设。角色库存或任一仓库页版本变化后，需重新打开改装。
2. [库存事务](../Assets/Code/Inventory/LoadoutTemplate/RoleLoadoutController.Gunsmith.cs)先在副本中腾出取件格，按父件和局部槽名组装，复核必需槽、兼容与互斥。槽位缺失或引线错位查[父件挂点和样式](../Assets/PrefabsAndData/README.md#武器构建)。
3. 枪留在原装备槽或原容器。若原格放不下或挤占退件空间，可在[原容器内另选位置](../Assets/Code/UI/Lobby/GunsmithPlacement.cs)并确认。
4. 退件按占格面积从大到小放置。每件先试同槽新件腾出的原位，再找仓库空位（枪所在页优先），最后找随身容器。枪或退件放不下，整笔操作不提交。

## 复验场景

- **个人结算**　把本局拾取物分别放进保险箱和背包，分局验证撤离、阵亡、放弃和超时。核对回到整备后的清单、可搜索的遗物和重复接收结果后的装备。
- **断线恢复**　甲丢下装有物品的背包，乙取出内容后只带走包体并完成结算。甲收到排除清单后模拟主机中断，恢复时应只扣包体。填满可用空间再试，重读档案并腾出位置，确认物品只领取一次。
- **跨栏拖放**　抓住地面 1 × 2 弹匣中部拖到空背包第一行。原位留虚线，仅背包内两格高亮。松开后占用增加两格，物品内部无分隔线。另试松手前按 Esc，位置与占用应不变。
- **非空背包**　在大厅分别尝试快捷入库和拖放交换，确认拒绝后内容不变。战斗中将整包拖到已有散物的地面格，确认散物保留，拾回后包内物品和布局不变。
- **跨页改装**　把枪与镜座、瞄具分放两页。给原本未装镜座的枪试装，保存预设后放弃试装，核对库存、出战手持和仓库页未变。载入并应用，核对取件和枪身占格。直接卸下镜座再应用，瞄具应随镜座整组退回。
