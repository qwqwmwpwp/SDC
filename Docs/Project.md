# SDC 项目概览

使用 [Unity 2022.3.62f3](../ProjectSettings/ProjectVersion.txt)。在编辑器打开 [Lobby.unity](../Assets/Scenes/Lobby.unity) 体验完整流程。单独打开战斗地图按 Play 时，编辑器会补载大厅并直接开始单机。

## 从大厅到战场

| 阶段 | 负责对象与数据 |
| --- | --- |
| 启动与整备 | [MatchSession](../Assets/Code/Network/MatchSession.cs) 载入本机档案，初始化房间发现和[菜单](../Assets/Code/Network/MatchPanel.cs)。大厅阶段不加载战斗地图。 |
| 组队 | [MatchRoom](../Assets/Code/Network/MatchRoom.cs) 管理席位、地图和准备状态。房间配置变更会撤销准备。主客机协议须一致，版本见 `MatchSession.Protocol`。 |
| 开局 | 大厅常驻。各端用 `LoadSceneMode.Additive` 异步加载战场并将其设为活动场景。主机等首批已准备的在线成员全部载入，再生成角色、发送出生和库存快照。 |
| 退场 | 停止会话、释放角色并卸载地图。载入中取消会等该次加载完成再卸载。单机回首页，联机回房间列表。 |

[构建列表](../ProjectSettings/EditorBuildSettings.asset)的首项是大厅。单机默认进入[训练场](../Assets/Scenes/SampleScene.unity)，房主还可选[训练场 · 照小兔](../Assets/Scenes/SampleScene_照小兔.unity)和[工厂](../Assets/Scenes/Factory_Buildings.unity)。每张地图的 [Battlefield](../Assets/Code/Network/Battlefield.cs) 持有停用的角色模板、出生点、镜头和 HUD。实际模型由整备选择。新增地图时，核对构建列表、`Battlefield.Maps`、`MapName` 和地图根节点绑定。

## 按现象定位

| 现象 | 排查顺序 |
| --- | --- |
| 看不到房间或进不去 | [局域网发现](../Assets/Code/Network/MatchDiscovery.cs) → [列表的版本、地图与席位判断](../Assets/Code/UI/Lobby/RoomBrowser.cs) → `MatchRoom.Admit`。用直连区分发现和入座问题。 |
| 已准备但仍在等待 | 查看玩家准备 `Seat.Ready` → 地图确认 `MapLoadedMessage` → 初始同步 `MatchSession.Attach`。重连还要查原席位是否已被替换。 |
| 装备没带进对局 | [本地档案](../Assets/Code/UI/Lobby/LocalProfile.cs) → [出战校验](../Assets/Code/Inventory/LoadoutTemplate/LoadoutKit.cs) → [库存同步](../Assets/Code/Network/InventorySession.cs)。区分随身物品、仓库和其他玩家能看到的外观。 |
| 背包预览与实机不同 | 布局和格数查[背包界面](../Assets/PrefabsAndData/README.md#背包界面)及玩家预制体覆盖，图标错位查[素材与切片](../Assets/Art/README.md#背包素材) |
| 右栏没有物品 | [附近地面](../Assets/Code/Network/InventoryGround.cs)新建时为空。大厅仓库先核对[档案来源](../Assets/PrefabsAndData/README.md#大厅与整备)和当前页 |
| 开包、拾取或拖放异常 | 按[背包交互](../Assets/Code/README.md#背包交互)核对窗口地址、指针命中和会话回执 |
| 背包与武器显示不一致 | 比较[当前装备](../Assets/Code/Inventory/CharacterEquipment.cs)和[武器 HUD](../Assets/Code/UI/LocalWeaponHud.cs)读取的 `ItemId`，再查库存提交和待确认的射击。 |
| 玩家、敌人或远端角色动作不同 | 先查[角色驱动端](../Assets/Code/Behavior/README.md#谁驱动角色)，再比较输入、行为占用和[网络控制状态](../Assets/Code/Network/Player.Network.cs)。 |
| 转向前冲、滑步或动作跳变 | 对照[刚体运动](../Assets/Code/Physics/CharacterPhysics.cs)、[位置纠偏](../Assets/Code/Network/MotionSync.cs)和[动画交接](Animation.md#动作怎样交接)。 |
| 扣弹与伤害不一致 | 查[开火时序](../Assets/Code/Behavior/README.md#开火与换弹)、[主机开火许可](../Assets/Code/Network/CombatAuthority.cs)和[逐弹丸复核](../Assets/Code/Network/CombatHitValidator.cs)，再看[伤害汇总](../Assets/Code/Physics/BulletImpacts.cs)。 |

## 验证范围

- **大厅迁移**　在本机副本验证过单机往返、取消载入、双端换图、慢端等待、中途加入和断线重连。跨机器网络表现和多人负载仍待实测。
- **背包界面**　副本 Play Mode 覆盖两款角色、1920 × 1080 和 1366 × 768，检查了健康页、跨栏拖放、旋转与取消、拖动中关窗再开、快捷拾取和仓库存取。地面物资为临时样本。多人同步和 Player 构建尚未验证。
- **移动与动画**　连续动作手感仍待实测。转向距离的测量方法见[设计决策](Decisions.md#移动与转向)，画面判读见[录像检查](Animation.md#用录像检查切换)。

**跨栏复查**　从地面抓住 1 × 2 弹匣中部拖到空背包第一行。原位留虚线，仅背包内两格高亮。松开后占用增加 2 格，物品内部无分隔线。按 Esc 取消时，位置和占用不变。
