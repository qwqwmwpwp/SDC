# SDC 项目概览

使用 [Unity 2022.3.62f3](../ProjectSettings/ProjectVersion.txt)。打开 [Lobby.unity](../Assets/Scenes/Lobby.unity) 体验完整流程。单独打开已登记的战斗地图按 Play 时，编辑器会补载大厅，沿用本机档案进入单机。

## 从大厅到战场

| 阶段 | 负责对象与数据 |
| --- | --- |
| 启动 | [MatchSession](../Assets/Code/Match/MatchSession.cs) 载入本机档案，组织切图和[菜单](../Assets/Code/UI/Lobby/MatchPanel.cs)。从大厅启动时按需加载战场。 |
| 角色整备 | 默认角色和照小兔共用[本机档案](../Assets/Code/UI/Lobby/LocalProfile.cs)的整备库存。仓库枪可直接[改装](Inventory.md#武器构建)，出战前须取到身上。开局用[随身清单](Inventory.md#存档与出战)建立独立的本局库存。 |
| 组队 | [MatchRoom](../Assets/Code/Network/MatchRoom.cs) 管理席位、地图和准备状态。变更房间配置会撤销客机的准备。主客机的 [OnlineSession.Protocol](../Assets/Code/Network/OnlineSession.cs) 必须一致。 |
| 开局 | 大厅常驻，各端叠加载入地图。主机等首批在线成员载图完成，先分配真人出生点和观察范围，再按模式登记 AI。首批在线客机都确认本人库存后才激活角色、启动巡逻计时并放行。 |
| 补入与重连 | 不计入首批等待。新玩家确认本人库存后，主机按场上占用选定出生点，补齐[附近副本](LocalLoading.md#恢复与排查)再放行。已参战者重连沿用原角色和本局库存。 |
| 战斗 | [BattleWorld](../Assets/Code/Match/BattleWorld.cs) 管理单机或主机的战场记录与 AI，[OnlineSession](../Assets/Code/Network/OnlineSession.cs) 按连接同步，[BattleClient](../Assets/Code/Match/BattleClient.cs) 管理本机玩家、镜头、界面和模型。三者的交接见[局部加载](LocalLoading.md)。 |
| 个人结算 | [战局](../Assets/Code/Match/BattleRound.cs)判定撤离、阵亡、放弃或超时。玩家可从[结算页](../Assets/Code/Match/MatchSession.Raid.cs)返回整备。房主继续托管，客机可以离房。 |
| 整局结束 | 所有参战玩家都有结果后停止对局。主机短暂等待在线玩家确认战果，再通知关房并卸载地图。保留当前结算页或整备操作，联机下一局重新建房。 |

[构建列表](../ProjectSettings/EditorBuildSettings.asset)首项是大厅。单机玩家在整备后选图，联机由房主在房间设置中选择[训练场](../Assets/Scenes/SampleScene.unity)或[工厂](../Assets/Scenes/Factory_Buildings.unity)。新增地图时同步更新构建列表和 [MatchCatalog.Maps](../Assets/Code/Match/MatchCatalog.cs)，按[战场装配](../Assets/PrefabsAndData/README.md#战场装配)核对点位、镜头和 HUD。

## 搜索与撤离

靠近物资按 Tab 搜索，用 Q、E [切换附近来源](Inventory.md#仓库与地面)。撤离时在区域内连续停留，离区后重新排队、重新计时。以下以训练场为例。

| 撤离点 | 如何撤离 |
| --- | --- |
| 西门 | 随时进入，停留 4 秒。 |
| 南哨 | 入区自动预占个人凭证，停留 4 秒成功后扣除。中断释放预占。 |
| 北站 | 一人按 F 消耗公共凭证开启本批。交票后 5 秒内可加入，第 10 秒发车。按入区顺序取前 2 人，提交者离开不返还凭证。 |
| 东门 | 开局 15 秒后首批开始，停留 5 秒，发车后间隔 12 秒再开下一批。每批 2 人，按入区顺序分配。 |

**候补与截止。** 有人离开或阵亡，满足本批停留时间的候补者依次递补，发车时间不变。局时归零后停止补入和递补，已获名额且正在倒计时的人可完成本次撤离，离区即失败。其余未撤离者超时。物品去向见[个人结算与恢复](Inventory.md#个人结算与恢复)。

**观战。** 已进入战场且仍连接的玩家结算后，有存活队友时可从结算页观战。Tab 切换队友，Esc 返回结算。队友离场时自动换人，无目标时结束观战。仅重连补领战果的玩家不加载地图。

## 按现象定位

| 现象 | 排查顺序 |
| --- | --- |
| 看不到房间或进不去 | [局域网发现](../Assets/Code/Network/MatchDiscovery.cs) → [列表的版本、地图与席位判断](../Assets/Code/UI/Lobby/RoomBrowser.cs) → `MatchRoom.Admit`。用直连区分发现和入座问题。 |
| 已准备但仍在等待 | 查客机的 [Seat.Step](../Assets/Code/Network/MatchRoom.cs)。`Loading` 从主机发出载图通知起限 60 秒，`Syncing` 等[本人完整库存](../Assets/Code/Network/InventorySession.cs)确认限 30 秒。`Loaded` 和 `Confirmed` 等同伴时不计时。 |
| 已看到副本却不能操作 | Mirror 就绪只开放同步。核对当前连接、房间号与配置版本，库存回执还须匹配本人角色号。沿 [Confirmed → Release → Enter](../Assets/Code/Network/OnlineSession.cs) 查放行，重连时再查控制权交还。 |
| 取消开局后整备仍锁定 | 载图操作需等完成后卸载。查[撤销入场](../Assets/Code/Network/OnlineSession.cs)或[关房通知](../Assets/Code/Network/OnlineSession.Raid.cs)的局号和未放行角色号是否匹配。普通掉线仍保留出战记录。 |
| 重连后找不到原角色 | 核对 [PendingRound、PendingActor](../Assets/Code/UI/Lobby/LocalProfile.cs) 和主机的离线席位或已结算记录。`returnKeys` 仅供列表判断。重启客户端会丢失内存中的重连凭据。 |
| 有人还在撤离，自己却看到关闭 | [队列](../Assets/Code/Match/ExtractionQueue.cs)分别判断新到者和本批成员。[HUD](../Assets/Code/UI/RaidHud.cs) 只推算显示时间。训练场东门末班第 593 秒开始，第 598 秒发车，第 594 秒才到已赶不上。 |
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

入场、库存与射击重构后，已静态核对调用，10 个程序集通过 Editor 配置的 C# 离线编译。下表的早期实测未覆盖搜打撤流程和本次重构，仍待 Unity 与联机复验。

| 范围 | 已有证据 | 尚待验证 |
| --- | --- | --- |
| 搜索、撤离与结算 | 已静态核对调用和配置 | Unity 导入与 Play Mode、同帧致死和撤离、末班递补、房主取消载入或退回整备、客机重连补领、[物品恢复](Inventory.md#复验场景)与双端关房 |
| 大厅与联机 | 本机副本检查过单机往返、取消载入、双端换图、慢端等待、补入和重连 | 载图与库存确认分别超时、旧连接迟到回执、纯 PvP 无敌人模板开局、跨机器网络和多人负载 |
| 局部加载 | 训练场无图形模式下检查过单机与 KCP 双端。客机与 AI 交火时，远处的房主端未加载两者的模型。另查过控制交还、巡逻休眠、生命与库存恢复、重连、房主死亡后补入及尸体重现 | 补入前后 AI 感知切换、休眠后库存版本与射击冷却、画面、性能收益与 Player 构建 |
| 背包与改装 | 副本 Play Mode 用两款角色在 1920 × 1080 和 1366 × 768 检查过健康页、跨栏拖放、旋转与取消、拖动中关窗再开、快捷拾取和仓库存取。地面物资为临时样本 | [整包落地与跨页改装](Inventory.md#复验场景)、多人存取与 Player 构建 |
| 角色与动画 | 两款模型的控制器、遮罩、片段源骨骼和 Rig 引用已静态核对 | [转向距离](Decisions.md#移动与转向)、连续动作手感、[受击时的位移、姿势与射击](Animation.md#受击复验)、[输入与库存边界](../Assets/Code/Behavior/README.md#输入与库存复验) |
| 镜头与射击 | 镜头改造时核对过资源引用，完成 Editor 配置的 C# 离线编译及部分 Direct3D 渐隐 Shader 变体编译 | [换肩避障和退镜回伸](Camera.md#复验场景)、两款角色渐隐与回放、双端近距命中和音画反馈 |
