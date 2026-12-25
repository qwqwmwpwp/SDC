# SDC 项目概览

使用 [Unity 2022.3.62f3](../ProjectSettings/ProjectVersion.txt)。打开 [Lobby.unity](../Assets/Scenes/Lobby.unity) 体验完整流程。单独打开已登记的战斗地图按 Play 时，编辑器会补载大厅，沿用本机档案进入单机。

## 从大厅到战场

| 阶段 | 负责对象与数据 |
| --- | --- |
| 启动 | [MatchSession](../Assets/Code/Match/MatchSession.cs) 载入本机档案，组织切图和[菜单](../Assets/Code/UI/Lobby/MatchPanel.cs)。大厅阶段不加载战斗地图。 |
| 角色整备 | 右键装备栏、随身容器或仓库里的枪，打开[武器构建](../Assets/Code/README.md#武器构建)。应用后枪仍在原装备槽或原容器。要带进对局，须将仓库里的枪取到身上。 |
| 组队 | [MatchRoom](../Assets/Code/Network/MatchRoom.cs) 管理席位、地图和准备状态。房间配置变更会撤销准备。主客机协议须一致，版本见 [OnlineSession.Protocol](../Assets/Code/Network/OnlineSession.cs)。 |
| 开局 | 大厅常驻，各端叠加载入战场并设为活动场景。主机等首批在线成员载图完成，生成停用的角色并发送出生和库存快照。首批客机全部确认本人库存后，主机才激活角色并放行。 |
| 退场 | 停止会话、释放角色并卸载地图。载入中取消会等该次加载完成再卸载。单机回首页，联机回房间列表。 |

[构建列表](../ProjectSettings/EditorBuildSettings.asset)首项是大厅。单机默认进入[训练场](../Assets/Scenes/SampleScene.unity)，房主还可选[工厂](../Assets/Scenes/Factory_Buildings.unity)。要用照小兔，在大厅「角色整备」中切换角色。新增地图时同步更新构建列表和 [MatchCatalog.Maps](../Assets/Code/Match/MatchCatalog.cs)，按[战场装配](../Assets/PrefabsAndData/README.md#战场装配)核对出生点、巡逻路线、镜头和 HUD。

## 按现象定位

| 现象 | 排查顺序 |
| --- | --- |
| 看不到房间或进不去 | [局域网发现](../Assets/Code/Network/MatchDiscovery.cs) → [列表的版本、地图与席位判断](../Assets/Code/UI/Lobby/RoomBrowser.cs) → `MatchRoom.Admit`。用直连区分发现和入座问题。 |
| 已准备但仍在等待 | 查 `Seat.Ready` → `MapLoadedMessage` → [OnlineSession.Attach](../Assets/Code/Network/OnlineSession.cs) → `InventoryConfirmed` → `EnterBattle`。Mirror 就绪只允许接收增量，放行另等本人库存确认。重连还要查原席位是否已被替换。 |
| 装备没带进对局 | [本地档案](../Assets/Code/UI/Lobby/LocalProfile.cs) → [出战校验](../Assets/Code/Inventory/LoadoutTemplate/LoadoutKit.cs) → [库存同步](../Assets/Code/Network/InventorySession.cs)。区分随身物品、仓库和其他玩家能看到的外观。 |
| 背包预览与实机不同 | 对照[三栏背包](../Assets/PrefabsAndData/README.md#背包界面)在角色整备和战斗界面中的覆盖，图标错位查[素材与切片](../Assets/Art/README.md#背包素材) |
| 枪上缺少配件、引线错位或无法应用 | 模型与引线查[父件挂点和槽位样式](../Assets/PrefabsAndData/README.md#武器构建)。应用失败按[装配与退件规则](../Assets/Code/README.md#武器构建)核对缺件、库存变化和连续空格。 |
| 右栏没有物品 | [附近地面](../Assets/Code/Inventory/InventoryGround.cs)新建时为空。大厅仓库先核对[档案来源](../Assets/PrefabsAndData/README.md#大厅与整备)和当前页 |
| 开包、拾取或拖放异常 | 按[背包交互](../Assets/Code/README.md#背包交互)核对窗口地址、指针命中和会话回执 |
| 背包与武器显示不一致 | 对照库存已确认的物品和[当前装备](../Assets/Code/Inventory/CharacterEquipment.cs)的 `ItemId`。再查[武器 HUD](../Assets/Code/UI/LocalWeaponHud.cs)读取的待选槽和[预测余弹](../Assets/Code/Behavior/CharacterCombatStatus.cs)。 |
| 玩家、敌人或远端角色动作不同 | 先查[角色驱动端](../Assets/Code/Behavior/README.md#谁驱动角色)，再比较输入、行为占用和[网络控制状态](../Assets/Code/Network/PlayerSync.cs)。 |
| 换源后误射、换弹被打断 | 查[输入源接入与替换](../Assets/Code/Behavior/README.md#输入源接入与替换)，核对切换发生在按键采集前、计划交接后还是帧末提交前。 |
| 转向前冲、滑步或动作跳变 | 对照[刚体运动](../Assets/Code/Physics/CharacterPhysics.cs)、[位置纠偏](../Assets/Code/Network/MotionSync.cs)和[动画交接](Animation.md#动作怎样交接)。 |
| 换肩突跳、开镜偏移、准星变红或角色遮挡 | 先查[战斗镜头与准星](Camera.md)，区分镜头可用空间、角色局部渐隐和真实枪管阻挡。 |
| 扣弹与伤害不一致 | 查[开火时序](../Assets/Code/Behavior/README.md#开火与换弹)、[主机开火许可](../Assets/Code/Network/CombatAuthority.cs)和[逐弹丸复核](../Assets/Code/Network/CombatHitValidator.cs)，再看[伤害汇总](../Assets/Code/Physics/BulletImpacts.cs)。 |

## 验证范围

- **大厅迁移**　在本机副本验证过单机往返、取消载入、双端换图、慢端等待、中途加入和断线重连。跨机器网络表现和多人负载仍待实测。
- **背包界面**　副本 Play Mode 覆盖两款角色、1920 × 1080 和 1366 × 768，检查了健康页、跨栏拖放、旋转与取消、拖动中关窗再开、快捷拾取和仓库存取。地面物资为临时样本。多人同步和 Player 构建尚未验证。
- **移动与动画**　连续动作手感仍待实测。转向距离的测量方法见[设计决策](Decisions.md#移动与转向)，画面判读见[录像检查](Animation.md#用录像检查切换)。
- **战斗镜头与近距射击**　镜头改造时已核对资源引用，通过 Editor 配置下的 C# 离线编译和渐隐 Shader 的部分 Direct3D 变体离线编译。URP 附加光阴影代码有一条 X4000 警告。墙角换肩、退镜回伸、两款角色渐隐与回放、双端近距命中仍待[实机复验](Camera.md#复验场景)。

**改装复查**　选一把仓库里未装镜座的枪，试装另一页的镜座和瞄具。保存预设后放弃试装，核对库存、出战手持和仓库页保持原状。重新打开预设并应用，核对取件和枪身占格。再卸下镜座并应用，确认瞄具随镜座一起退回。

**跨栏复查**　从地面抓住 1 × 2 弹匣中部拖到空背包第一行。原位留虚线，仅背包内两格高亮。松开后占用增加 2 格，物品内部无分隔线。按 Esc 取消时，位置和占用不变。

### 角色改动的验证边界

镜头重构前，角色调度与战斗逻辑在临时副本通过了 28 项 Play Mode 检查，覆盖抵肩前点射与撤销、玩家和 AI 切换、同帧开关背包、受击交接、换枪、HUD 预测回退及部分回调异常。远端请求和预测使用内存模拟。这批结果未覆盖当前镜头与近距射击改动、双端联网、Player 构建或操作手感。

以下是静态审查发现的待复验情形。现有玩家与敌人预制体均为单输入槽。

| 复验条件 | 风险及观察点 |
| --- | --- |
| 输入系统已记录按键，角色采集前同帧卸下又装回原键鼠源 | [重新启用映射](../Assets/Code/Input/PlayerInputPipeline.cs)可能重读旧的开火、换弹或选槽按键。区分它与已验证的采集后撤销。 |
| 自定义输入源在采集或许可查询中停用 | 查是否仍采纳选槽或换弹。扳机和视线分属不同来源时，确认任一方失效都能阻止扣弹。 |
| 客机预测扣弹后、请求发出前发生异常 | [预测库存](../Assets/Code/Inventory/CharacterFirearmInventory.cs)可能等不到回执。检查最后一发的余弹与后续开火资格。 |
| 只停用并恢复角色库存组件 | [AI 火控](../Assets/Code/Input/EnemyFireControl.cs)可能把暂时不可用缓存为缺弹。保持同一把枪且无新库存提交，观察能否恢复开火。 |
