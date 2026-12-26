# 战场角色局部加载

**玩家 2 靠近敌人，房主离两者都很远。** 主机让敌人行动并结算双方的伤害和弹药，玩家 2 在自己的视距内装配敌人模型。房主端无需为这两名角色创建模型、Animator 或手持外观。

## 谁决定加载

| 要判断的事 | 负责对象 | 范围外的处理 |
| --- | --- | --- |
| 哪些角色需要实际运行 | 单机和主机的 [BattleWorld](../Assets/Code/Match/BattleWorld.cs) 汇总战斗与观察需求，[Battlefield](../Assets/Code/Match/Battlefield.cs) 创建和回收场景实例 | 参战玩家保留实例，符合条件的 AI 只留本局记录 |
| 哪台客机需要哪名角色 | [OnlineSession](../Assets/Code/Network/OnlineSession.cs) 管理连接和同步端，[ActorInterest](../Assets/Code/Network/ActorInterest.cs) 按战场发布的位置为各席位维护订阅 | 退订销毁该客机的副本，主机保留在途射击所需的历史 |
| 本机要显示谁 | [BattleClient](../Assets/Code/Match/BattleClient.cs) 以本人或当前观战队友的交互位置为中心，由 [ActorVisibility](../Assets/Code/Match/ActorVisibility.cs) 管理模型 | 操作本人时保留自身模型。其他角色越界时移除模型和临时轮廓 |

## 角色视距

房主在「创建房间」或「房间设置」中调整[角色视距](../Assets/Code/UI/Lobby/RoomOptions.cs)，每次 10 米，全房共用距离值，各端独立判距。开局前应用变更会取消准备。单机沿用默认值。换肩、开镜和镜头避障不改变范围。

[BattleRange](../Assets/Code/Match/BattleWorld.cs) 取[清单目录](../Assets/PrefabsAndData/Inventory/物品清单目录.asset)中的最长武器射程，至少按 100 米算，向上取整后加 20 米作为交战距离。默认视距 150 米，上限 500 米，两者都不能低于交战距离。当前步枪射程 100 米，可选视距为 120 至 500 米。

下表按默认视距列出三维距离。更改视距时，客机预取半径始终比视距多 20 米，退订再多留 20 米。战场以本机视距或客机预取半径为准，提前 5 米唤醒，退出时再多留 5 米。

| 对象 | 接近时 | 离开时 |
| --- | --- | --- |
| 本机显示的其他角色 | 150 米内请求模型，加载时显示临时轮廓。卸下后的 0.3 秒内，须进入视距边界内至少 2 米才重新请求 | 超过 150 米卸下。视距内的[动画精度](Animation.md#模型装卸与精度)另算 |
| 客机的网络副本 | 170 米内订阅，提前接收出生与装备 | 超过 190 米退订。再次进入使用新订阅编号，丢弃上次的迟到运动包 |
| 客机收到的运动 | 120 米内按正常节拍发送，当前大厅采样 25 Hz | 超过 125 米，持续运动按约 8 Hz 发送，起停、转向等变化可提前发送 |
| 普通巡逻 AI | 距房主或单机玩家 155 米内，或距在线客机角色、被观战队友 175 米内，提前恢复实例 | 分别超过 160 米和 180 米才考虑休眠，仍须等所有订阅和回查结束 |

**同样相距 185 米**，目标从近处走远时，客机已卸下模型，仍持有副本。从远处首次走近时，客机还没有副本。退订后，主机再保留 0.35 秒的[回查窗口](../Assets/Code/Network/MotionSync.cs)，复核退订前发出的射击。

## 巡逻与休眠

[战场记录](../Assets/Code/Match/BattleActor.cs)按本局编号保存阵营、模型编号、位置、朝向、速度、生命、部位损伤、控制阶段和死亡方向。巡逻另存步速、目标路点和路线。跨休眠追踪角色用编号，旧的 `Player`、刚体、同步端和骨骼引用都会失效。

战场每 0.2 秒检查需求，取要求最高的一档。已放行的玩家断线后失去本人的观察范围，存活角色仍能受击并触发附近 AI。

1. **完整行动**　活人靠近时，AI 通过[敌人输入](../Assets/Code/Input/EnemyInputPipeline.cs)感知、选目标和操作武器。判断半径取交战距离与「感知距离加 5 米」中的较大值，已有实例再多留 5 米。
2. **简化巡逻**　仍需实例时，空闲巡逻按战场节拍更新方向。角色仍按帧生成移动目标，固定步推进刚体，有模型时继续播放步态。追击、受控或有待处理操作时保留[正常流程](../Assets/Code/Behavior/README.md#从申请到执行)。
3. **休眠**　普通巡逻按[路线里程](../Assets/Code/Input/PatrolJourney.cs)推进。首段从实际脚下接入，之后按步速和经过时间推算位置，单点到达后停留。无人靠近整条路线且路点未变时跳过位置计算。玩家站着不动，巡逻兵走近也会唤醒。

远方出生的 AI 可直接建路线，等首批放行才开始计时。回收已有实例前，须等订阅与回查结束、库存可以交还。存活 AI 还须有地面支撑、无待交接的冲击或武器操作，路线通过[导航与通行检查](../Assets/PrefabsAndData/README.md#战场装配)。已死亡的 AI 等死亡行为接管后保留终点，无需规划路线。

## 生成与回收

- **个人结束**　[战局](../Assets/Code/Match/BattleRound.cs)清除原角色的观察范围。阵亡保留尸体，撤离、放弃和超时移除角色。已交付的遗物归[地面库存](Inventory.md#仓库与地面)，尸体再次出现不会重新掉落。
- **观战队友**　主机批准目标后，[连接订阅](../Assets/Code/Network/OnlineSession.Raid.cs)改以存活队友为中心，只接收公开副本。[战场记录](../Assets/Code/Match/BattleActor.cs)取本人观察半径和观战预取半径的较大值。切换或退出时重算，房主本人观战也适用。
- **创建或唤醒**　`BattleWorld.Materialize` 先让地图创建停用的角色，绑定记录与输入，再接入库存、本机视图和可选的同步端。激活后恢复巡逻路点和速度。客机按 `SpawnActor` 建立副本，读取主机发来的状态，不运行敌人输入。
- **仅卸下模型**　`Player.DetachModel` 解绑武器挂点、停止动画并销毁模型，保留活动角色。销毁实例不代表共享资源立即释放。[退回大厅](../Assets/Code/Match/MatchSession.cs)时才统一回收未引用资源。
- **客机退订**　收到 `LeaveActor` 后移除同步端和该副本。主机上其他席位仍可观察同一角色。
- **主机回收 AI**　先把库存交还战场记录，再撤销同步端，最后移除场景索引、清理加载请求并销毁实例。单机跳过网络步骤。整局退出才清空战场记录和地面库存。

## 恢复与排查

- **再次看见时位置不对**　先查路点是否移动、经过的路段是否仍可通行。受阻时从上次确认的位置恢复实例，避免穿过新障碍。补入和重连在发首包前调用 `PrepareObservation`，补入者确认库存并重新选点后再检查一次。
- **再次出现时生命或装备重置**　[生命组件](../Assets/Code/Behavior/CharacterHealth.cs)接回原记录。[战场库存](../Assets/Code/Inventory/BattleInventory.cs)一次性接回[物品树、选槽和版本](../Assets/Code/Inventory/LoadoutTemplate/RoleLoadoutController.cs)与[未过期的射击冷却](../Assets/Code/Inventory/CharacterEquipment.cs)。对照编号、部位损伤、武器物品 ID、弹量和版本。
- **远处 AI 仍有实例**　先查所有真人的位置，再查 [Player.CanSuspend](../Assets/Code/Player.cs)、`ActorInterest.Retained` 和 `PatrolJourney.TryCreate`。模型消失后，订阅和射击回查都可能仍在。
- **换回原输入源后仍不休眠**　[TryReplace](../Assets/Code/Input/CharacterInputControl.cs) 每次实际更换输入源都会递增 `SourceVersion`。`Player.IdlePatrol` 要求该值为 0，因此同一实例存活期间不再进入简化巡逻或休眠。
