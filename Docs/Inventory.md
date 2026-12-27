# 库存与武器构建

**库存的生命周期独立于窗口和角色实例。** 大厅与每个战场角色各持一份 `RoleInventory`。角色组件负责模板和绑定，关窗、卸载模型或 AI 休眠都不能重置物品和版本。出战只复制随身装备，结算只替换随身清单，仓库和待领物品留在本机。

## 存档与出战

| 阶段 | 数据与排查入口 |
| --- | --- |
| 大厅读档 | [LocalProfile](../Assets/Code/UI/Lobby/LocalProfile.cs) 先读 `Application.persistentDataPath/Loadout.json`，解码或穿戴校验失败再读 `.bak`。无档按[大厅配置](../Assets/PrefabsAndData/README.md#大厅与整备)建档，有档但均不可读时用临时装备，保留原文件 |
| 准备出战 | [LoadoutKit](../Assets/Code/Inventory/LoadoutTemplate/LoadoutKit.cs) 打包选槽和十个随身槽位。客机收到载图通知时锁定整备，单机和房主首次放行时锁定 |
| 进入战场 | 单机或主机按本地目录校验装备、重建内格、重新发号并生成随机属性。已入场角色重连或 [AI 唤醒](LocalLoading.md#生成与回收)时沿用原库存和版本 |
| 联机同步 | [InventorySession](../Assets/Code/Network/InventorySession.cs) 只向本人发送私有库存。[穿戴数据](../Assets/Code/Inventory/LoadoutTemplate/RoleInventory.Replica.cs)整批校验再写入，首次完整应用后才确认入场。其他人只收到手持物和头盔、防弹衣、弹挂、背包本体，不含内格 |

### 存档格式与替换

- **只读写当前格式。** [个人档案](../Assets/Code/UI/Lobby/LocalProfile.cs)为 v2，[整备清单](../Assets/Code/Inventory/LoadoutTemplate/LoadoutKit.cs)为 v3，[物品树](../Assets/Code/Inventory/Items/RuntimeItemTreeCodec.cs)为 v4。本机档案在随身清单后写入仓库页和待领清单，无待领物品时写入数量 0。出战与结算只传随身清单。
- **保留现有数据时**，核对物品定义编号、[槽位](../Assets/Code/Inventory/LoadoutTemplate/LoadoutSlots.cs)和仓库页顺序、容器格形及[片段与修饰器下标](../Assets/Code/Inventory/Items/RuntimeItemSnapshotCodec.cs)。读档保留物品编号和属性，结算写回重新编号并保留属性。
- **明确要求重置整备时**，先依照[删除与替换](../Assets/Code/README.md#删除与替换)核对待领物品、改枪预设及结算记录的清理范围。用[角色基底和大厅配置](../Assets/PrefabsAndData/README.md#大厅与整备)重建随身装备和仓库，保留玩家标识、昵称、角色选择与个人设置。回读 `Loadout.json` 和 `.bak`，确认两份都能按当前格式还原。普通读档失败仍按上表处理。

## 个人结算与恢复

[个人战果](../Assets/Code/Inventory/BattleSettlement.cs)按局号和角色号写回一次，重复战果不能覆盖后续整备。区分战果应用与档案落盘。战果已应用而写盘失败时，[本机档案](../Assets/Code/UI/Lobby/LocalProfile.cs)保留新库存并重试保存。

- **撤离成功**　保留结束时全部随身装备、装配和物资。
- **阵亡、放弃或超时**　只保留保险箱及内容，原有口袋补回空袋。仅阵亡与放弃生成可搜索的遗物。
- **主机异常关闭**　已结算者保留结果。未结算者可重连，或在大厅「恢复整备」并放弃本局新增物资。按已收到的排除清单扣除他人带出的原物和拆走的配件。见[清单缺失时的风险](Decisions.md#事件与数据归属)。
- **原容器或父件已被带出**　[恢复](../Assets/Code/Inventory/LoadoutTemplate/LoadoutKit.Recovery.cs)时将遗留内容和配件依次放入兼容空槽、随身容器、仓库。放不下的随档保存，腾出空间后重开整备自动领取。

## 背包交互

- **大厅**　[整备页](../Assets/Code/UI/Lobby/Workshop.cs)与[控制器](../Assets/Code/Inventory/WorkshopEquipment.cs)共用内嵌窗口的 GameObject 作地址。领取待领物品后再绑定库存。选枪、上膛、补弹和翻页直接调用控制器。首次显示手持状态后仅在相关提交时刷新，关窗时退订。
- **战斗**　Tab 开关背包。[BattleUI.Bind](../Assets/Code/UI/BattleUI.cs) 在启用前调用 `ConfigureBattle`，与 `LocalRoleBackpack` 共用本机玩家根对象作地址。

| 输入 | 预期行为 |
| --- | --- |
| 左键拖动、R 旋转 | [拖动](../Assets/Code/Inventory/LoadoutTemplate/Presentation/LoadoutDragVisual.cs)按指针选容器，按抓取格和目标格距定位。抓取格随物品旋转 |
| Ctrl + 左键 | 整备与当前仓库页双向存取，战斗只快捷拾取，丢弃须拖到地面。按下和点击时均须按住 Ctrl，拖动过或来源快照已变则跳过 |
| 悬停时库存刷新 | [拖动控制器](../Assets/Code/Inventory/LoadoutTemplate/Presentation/LoadoutDragController.cs)在本批更新后复核指针命中。同一会话、同一容器或槽位的同一件物品沿用悬停并更新提示。按压和未提交拖动仍随原快照失效 |
| Esc、切页、关窗 | Esc、切换装备与健康页或关窗都要还原未提交的拖动。拖动或等待回执时禁止翻仓库页、打开武器构建 |
| 横拖角色 | 在角色画面拖动可旋转[展示台](../Assets/Code/UI/LoadoutPortrait.cs)镜头和灯。隐藏时停用，销毁时释放纹理 |

[窗口会话](../Assets/Code/Inventory/LoadoutTemplate/LoadoutWindowSession.cs)按快照预览，翻页只换右栏来源。快捷取物依次查背包、弹挂、口袋，各处先原朝向再旋转，最后查兼容空装备槽。健康页跳过隐藏的六个装备槽，保险箱内格只供手动放置。

## 仓库与地面

**同一操作的预览和提交共用[落点规则](../Assets/Code/Inventory/LoadoutTemplate/LoadoutOperations.cs)。** 快捷存取与拖放都须遵守。穿戴、交换、读档和归还都要查[槽位类别与标签](../Assets/Code/Inventory/LoadoutTemplate/LoadoutRuleSnapshot.cs)，空槽也有限制。容器本体数量须为一，内格须同类且禁止嵌套容器。

- **仓库**　新档只填第一页，快捷入库只查当前页。仅背包新入库时须清空，含交换入库。仓库内已有的非空背包仍可整理和取出。
- **地面**　[附近物资](../Assets/Code/Inventory/InventoryGround.cs)按距离排列，Q、E 切换。地图物资和遗物只允许取到空位。附近没有可写地面时追加空地面页，取空只读来源后切到可写地面。
- **遗物**　弹挂和背包连同内格掉落，口袋只掉内容，保险箱不参与。散装装备放不下时逐件分区。移交仍失败则记录错误，尝试保留快照至关局，避免重复生成。
- **整包落地**　从装备槽拖弹挂或背包到有效地面格，已有散物原样保留。[右栏](../Assets/Code/Inventory/LoadoutTemplate/LootSource.cs)单列本体槽和原内格。本体只与对应装备槽交接，同类交换时内容随包走。口袋和保险箱本体不可丢弃。

### 提交与回执

**同一存取请求至多生效一次。** 物品来源和目标一起写入或同时保持原状。库存更新只能说明数据变化，不能代替该请求的回执。

1. **查原请求**　大厅本地提交，单机和房主直连[战场库存](../Assets/Code/Inventory/BattleInventory.cs)，客机提交给主机。执行方先在[本次开窗的回执表](../Assets/Code/Inventory/LoadoutTemplate/LoadoutTransferSession.cs)查请求号。重发时有记录且意图一致就返回原结果，同号不同操作或回执已过期都拒绝。
2. **提交新请求**　只从角色和当前可访问来源解析两端，按预览编号、位置和版本[复核后一起写入](../Assets/Code/Inventory/LoadoutTemplate/PreparedLoadoutOperation.cs)。目标过期就拒绝，不改投其他格。取空遗物会切页，所以[存取会话](../Assets/Code/Inventory/LoadoutTemplate/LoadoutTransferSession.cs)先保存结果，再依次发布 `Committed`、外部来源变化和角色库存变化。
3. **确认完成**　客机可能先收到库存更新。来源图标消失或窗口失焦后，[窗口会话](../Assets/Code/Inventory/LoadoutTemplate/LoadoutWindowSession.cs)仍按原请求号等[操作回执](../Assets/Code/Inventory/LoadoutTemplate/LoadoutOperationContracts.cs)。8 秒超时只结束界面等待。迟到的旧回执不会解除下一笔等待或触发整窗刷新，主机推送的库存变化仍照常显示。

## 整备补弹与上膛

- **补满随身弹匣**　持枪时显示。按槽位编号和容器内物品顺序，[跨堆取兼容子弹](../Assets/Code/Inventory/LoadoutTemplate/RoleInventory.Runtime.cs)一次补给随身独立弹匣。含保险箱，跳过枪上弹匣、仓库和被占用物品。弹药不足按顺序尽量装填，一发也没装入时不提交。
- **上膛**　空膛且枪上弹匣首发兼容时显示。[执行](../Assets/Code/Inventory/LoadoutTemplate/RoleInventory.Firearm.cs)时复核实际手持与占用，和地图枪械共用[首发入膛逻辑](../Assets/Code/Inventory/Items/WeaponItemState.cs)。

## 武器构建

**试装和预设不改变实物，应用时整笔提交。** 改装绑定选中的枪械实例，不能因手持切换而改到另一把枪。

仅大厅整备开放。右键指定枪械，按钮优先打开手持枪，否则取第一把可用枪。[构建窗口](../Assets/Code/UI/Lobby/GunsmithView.cs)覆盖整备页，背包仍接收更新，返回时保留仓库页和滚动位置。

| 操作 | 行为与排查入口 |
| --- | --- |
| 选择枪械和配件 | [查找](../Assets/Code/Inventory/LoadoutTemplate/GunsmithSession.cs)范围含装备槽、已穿戴容器和所有仓库页。可用原枪部件、独立配件和弹匣，其他枪上的部件须先卸下 |
| 试装与对比 | 点击槽位卡片展开候选，悬停预览，点击换件或卸下并预检空间。左键拖动旋转，滚轮缩放，按住 Tab 对比原枪。[属性差值](../Assets/Code/UI/Lobby/GunsmithStats.cs)用同种参考弹计算 |
| 新建与重置 | 「新建预设」从裸枪开始。「重置改装」恢复打开这把枪时的装配 |
| 保存与载入 | 关闭「仅看已有配件」可试装并保存缺件搭配。按枪械定义和预设名保存槽位路径、配件定义。载入优先用同槽原件，余弹、膛弹和耐久取自实物 |
| 应用与返回 | 点击「应用改装」或收起候选后按 Enter。Esc 先关弹窗或候选。有未应用改动时，返回或换枪须确认放弃试装，已存预设保留 |

### 应用改装

1. 缺件时只能试装和保存预设。角色库存或任一仓库页版本变化后，需重新打开改装。
2. [改装事务](../Assets/Code/Inventory/LoadoutTemplate/RoleInventory.Gunsmith.cs)在随身库存和所有仓库页的同一工作副本上，先腾出取件格，再按父件和局部槽名组装，复核必需槽、兼容与互斥。缺槽或引线错位查[父件挂点和样式](../Assets/PrefabsAndData/README.md#武器构建)。
3. 枪留在原装备槽或原容器。原格放不下或挤占退件空间时，可在[原容器内另选位置](../Assets/Code/UI/Lobby/GunsmithPlacement.cs)并确认。
4. 退件按面积从大到小，先试同槽新件腾出的原位，再找仓库空位（枪所在页优先），最后查随身容器。枪或退件放不下，原装配与各页库存都须保持不变。

## 复验场景

- **个人结算**　把本局拾取物分别放进保险箱和背包，分局验证撤离、阵亡、放弃和超时。核对回到整备后的清单、可搜索的遗物和重复接收结果后的装备。
- **断线恢复**　甲丢下装有物品的背包，乙取出内容后只带走包体并完成结算。甲收到排除清单后模拟主机中断，恢复时应只扣包体。填满可用空间再试，重读档案并腾出位置，确认物品只领取一次。
- **取空遗物**　附近可写地面留一件散物。客机取走遗物最后一件物品，自动切页后在原会话立即重发同一请求。应返回原成功结果，物品只入包一次。用相同请求号改取散物应被拒绝，散物仍在原位。
- **跨栏拖放**　抓住地面 1 × 2 弹匣中部拖到空背包第一行。原位留虚线，仅背包内两格高亮。松开后占用增加两格，物品内部无分隔线。另试松手前按 Esc，位置与占用应不变。
- **批量补弹**　携带两个各缺 5 发的独立弹匣和两堆兼容子弹，分别为 3 发、4 发。补弹后应依次增加 5 发、2 发，枪上弹匣和仓库不变。再次点击不应产生新提交。
- **非空背包**　在大厅分别尝试快捷入库和拖放交换，确认拒绝后内容不变。战斗中将整包拖到已有散物的地面格，确认散物保留，拾回后包内物品和布局不变。
- **跨页改装**　把枪与镜座、瞄具分放两页。给原本未装镜座的枪试装，保存预设后放弃试装，核对库存、出战手持和仓库页未变。载入并应用，核对取件和枪身占格。直接卸下镜座再应用，瞄具应随镜座整组退回。
