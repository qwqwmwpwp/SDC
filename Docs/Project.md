# SDC 项目概览

使用 [Unity 2022.3.62f3](../ProjectSettings/ProjectVersion.txt)。打开 [Lobby.unity](../Assets/Scenes/Lobby.unity) 体验完整流程。单独打开已登记的战斗地图按 Play 时，编辑器会补载大厅，沿用本机档案进入单机。

## 从大厅到战场

| 阶段 | 负责对象与数据 |
| --- | --- |
| 启动 | [MatchSession](../Assets/Code/Match/MatchSession.cs) 载入本机档案，组织切图和[菜单](../Assets/Code/UI/Lobby/MatchPanel.cs)。大厅阶段不加载战斗地图。 |
| 角色整备 | 在大厅切换默认角色或照小兔，整理[随身装备](Inventory.md#存档与出战)。仓库枪可直接[改装](Inventory.md#武器构建)，带入战场前须取到身上。 |
| 组队 | [MatchRoom](../Assets/Code/Network/MatchRoom.cs) 管理席位、地图和准备状态。房间配置变更会撤销准备。主客机的 [OnlineSession.Protocol](../Assets/Code/Network/OnlineSession.cs) 必须一致。 |
| 开局 | 大厅常驻，各端叠加载入地图。主机等首批在线成员载图完成，先分配真人出生点和观察范围，再登记 AI。首批在线客机都确认本人库存后才激活角色、启动巡逻计时并放行。 |
| 战斗 | [BattleWorld](../Assets/Code/Match/BattleWorld.cs) 管理单机或主机的战场记录与 AI，[OnlineSession](../Assets/Code/Network/OnlineSession.cs) 按连接同步，[BattleClient](../Assets/Code/Match/BattleClient.cs) 管理本机玩家、镜头、界面和模型。三者的交接见[局部加载](LocalLoading.md)。 |
| 退场 | 停止会话、释放角色并卸载地图。载入中取消会等该次加载完成再卸载。单机回首页，联机回房间列表。 |

[构建列表](../ProjectSettings/EditorBuildSettings.asset)首项是大厅。单机默认进入[训练场](../Assets/Scenes/SampleScene.unity)，房主还可选[工厂](../Assets/Scenes/Factory_Buildings.unity)。新增地图时同步更新构建列表和 [MatchCatalog.Maps](../Assets/Code/Match/MatchCatalog.cs)，按[战场装配](../Assets/PrefabsAndData/README.md#战场装配)核对出生点、巡逻路线、镜头和 HUD。

## 按现象定位

| 现象 | 排查顺序 |
| --- | --- |
| 看不到房间或进不去 | [局域网发现](../Assets/Code/Network/MatchDiscovery.cs) → [列表的版本、地图与席位判断](../Assets/Code/UI/Lobby/RoomBrowser.cs) → `MatchRoom.Admit`。用直连区分发现和入座问题。 |
| 已准备但仍在等待 | 查 `Seat.Ready` → `MapLoadedMessage` → [OnlineSession.Attach](../Assets/Code/Network/OnlineSession.cs) → `InventoryConfirmed` → `EnterBattle`。Mirror 就绪只开放增量同步。载图和库存确认分别计时，查 [Seat.EntryDeadline](../Assets/Code/Network/MatchRoom.cs)。 |
| 重连后找不到原角色 | 先查本机大厅的 [returnKeys](../Assets/Code/Match/MatchSession.cs)，再查主机是否已回收原席位。凭据仅存于内存，重启客户端后同一档案也无法找回原角色。保留哪些状态见[掉线处理](Decisions.md#大厅与战场)。 |
| 读档失败或装备没带进对局 | 按[存档与出战](Inventory.md#存档与出战)区分临时装备、仓库、随身清单和旁观者看到的穿戴。 |
| 背包预览与实机不同 | 核对[三栏背包](../Assets/PrefabsAndData/README.md#背包界面)在整备和战斗界面中的覆盖，图标错位查[素材与切片](../Assets/Art/README.md#背包素材)。 |
| 右栏空白、拖放失败或没收到回执 | 先查[窗口地址与输入](Inventory.md#背包交互)，再查[仓库页、地面来源与回执](Inventory.md#仓库与地面)。 |
| 枪上缺配件、引线错位或改装失败 | 模型与引线查[父件挂点和样式](../Assets/PrefabsAndData/README.md#武器构建)。应用失败查[缺件、占格和退件](Inventory.md#武器构建)。 |
| 背包与武器显示不一致 | 比对已确认库存与[当前装备](../Assets/Code/Inventory/CharacterEquipment.cs)的 `ItemId`，再查[武器 HUD](../Assets/Code/UI/LocalWeaponHud.cs)读取的待选槽和[预测余弹](../Assets/Code/Behavior/CharacterCombatStatus.cs)。 |
| 远处角色消失或仍有实例 | 按[角色视距](LocalLoading.md#角色视距)分别核对本机模型、客机订阅和主机实例。AI 未休眠、唤醒后位置或装备变化见[恢复与排查](LocalLoading.md#恢复与排查)。 |
| 玩家、敌人或远端角色动作不同 | 先查[角色驱动端](../Assets/Code/Behavior/README.md#谁驱动角色)与控制阶段，再核对输入、行为占用和运动插值。 |
| 角色只显示轮廓或重进视距后姿态异常 | 查[模型装卸与精度](Animation.md#模型装卸与精度)、[战斗模型](../Assets/Code/Models/ActorModel.cs)和[动画绑定](../Assets/PrefabsAndData/README.md#动画标定与绑定)。 |
| 中弹后停火、受击侧不对或没有回弹 | 先按[单发伤害和控制门槛](../Assets/Code/Behavior/README.md#受击与控制)确认预期，再查[局部受击](Animation.md#局部受击)和[联机方向](Decisions.md#受击与死亡)。制作与替换见[受击片段](../Assets/Art/README.md#制作局部受击片段)。 |
| 换源后误射、换弹被打断 | 查[输入源接入与替换](../Assets/Code/Behavior/README.md#输入源接入与替换)，核对切换发生在按键采集前、计划交接后还是帧末提交前。 |
| 转向前冲、滑步或动作跳变 | 对照[刚体运动](../Assets/Code/Physics/CharacterPhysics.cs)、[位置纠偏](../Assets/Code/Network/MotionSync.cs)和[动画交接](Animation.md#动作怎样交接)。 |
| 换肩突跳、开镜偏移或角色遮挡 | 查[镜头避障与渐隐](Camera.md#沿画面定位)，分别观察肩位、机距和本机外观。 |
| 准星变红、没有命中图标或音效 | 分开查[枪管受阻和命中反馈](Camera.md#准星与命中反馈)。客机的命中提示要等主机确认伤害。 |
| 扣弹与伤害不一致 | 按[开火路径](../Assets/Code/Behavior/README.md#开火与换弹)区分房主本地候选、客机请求和 AI 射击，再查[逐弹丸复核](../Assets/Code/Physics/BattleShot.cs)与[伤害汇总](../Assets/Code/Physics/BulletImpacts.cs)。 |

## 验证范围

以下是既往检查的覆盖范围。各专题列出复验场景。

| 范围 | 已有证据 | 尚待验证 |
| --- | --- | --- |
| 大厅与联机 | 本机副本检查过单机往返、取消载入、双端换图、慢端等待、补入和重连 | 跨机器网络和多人负载 |
| 局部加载 | 本机无图形模式，训练场单机与 KCP 双端。客机与 AI 交火时，远处的房主端未加载这两者的模型。另查过击倒与控制交还、巡逻休眠与唤醒、生命与库存恢复、重连、房主死亡后补入及尸体重现 | 画面、性能收益与 Player 构建 |
| 背包与改装 | 副本 Play Mode 用两款角色在 1920 × 1080 和 1366 × 768 检查过健康页、跨栏拖放、旋转与取消、拖动中关窗再开、快捷拾取和仓库存取。地面物资为临时样本 | [整包落地与跨页改装](Inventory.md#复验场景)、多人存取与 Player 构建 |
| 角色与动画 | 两款模型的控制器、遮罩、片段源骨骼和 Rig 引用已静态核对 | [转向距离](Decisions.md#移动与转向)、连续动作手感、[受击时的位移、姿势与射击](Animation.md#受击复验)、[输入与库存边界](../Assets/Code/Behavior/README.md#输入与库存复验) |
| 镜头与射击 | 镜头改造时核对过资源引用，完成 Editor 配置的 C# 离线编译及部分 Direct3D 渐隐 Shader 变体编译 | [换肩避障和退镜回伸](Camera.md#复验场景)、两款角色渐隐与回放、双端近距命中和音画反馈 |
