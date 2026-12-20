# 预制体与数据

`Assets/PrefabsAndData` 按功能存放可复用的预制体和随包配置。预制体按对象命名，配置按对象与用途命名。脚本和 ScriptableObject 类型放在 [Code](../Code/README.md)，模型、贴图与动画源文件放在 [Art](../Art/README.md)。

## 角色配置

[原玩家](Characters/player.prefab) 和 [照小兔](Characters/player_照小兔.prefab) 是两份独立预制体。[敌人](Characters/Enemy.prefab) 是原玩家的变体，覆盖了输入管线和阵营等设置。修改原玩家时要考虑敌人的继承项，修改共用配置时还要考虑照小兔。

| 想调整的内容 | 配置入口 |
| --- | --- |
| 实际移动速度、加速、制动和转向 | 角色预制体上的 [Player](../Code/Player.cs) 参数及场景实例覆盖 |
| 走跑混合的参考速度、弧线跑转速 | [PlayerAnimations.asset](Characters/PlayerAnimations.asset) 提供参考值，实际刚体速度由运动规则和物理步决定 |
| 动画状态、片段和混合树 | [player.controller](Characters/player.controller) 由两份玩家预制体共用 |
| 生命、部位容量、伤害倍率、硬直和击倒门槛 | 两份玩家预制体共用 [CharacterCombatStats.asset](Characters/CharacterCombatStats.asset) |

## 动画标定与绑定

[绑定工具](../Code/Animation/Editor/CharacterControllerBindings.cs) 在相关资源导入后，从控制器和[动画素材](../Art/README.md)提取接地相位、跑停距离、掉头转角标定和受伤动作时长，刷新两份玩家预制体。也可从 `Player` 组件菜单选择「更新动画状态与步态」。同一轮刷新复用同一控制器的解析结果，仍要分别检查角色、变体和场景实例的覆盖项。

- **共享轨迹**　[FootTrackBaker](../Code/Animation/Editor/FootTrackBaker.cs) 将双脚承重和相对位置写入 `PlayerAnimations.asset`，按 [CharacterMotion](../Code/Animation/CharacterMotion.cs) 编号索引。调整枚举顺序时，按动作名迁移旧槽位，或更新烘焙版本并重新生成。仅比较槽数和采样点数无法发现同长度的错位。
- **绑定失败**　先查[控制器布局](../../Docs/Animation.md#当前控制器约定)、必需状态、模型的双脚支撑通道和速度标定。必需项校验失败时保留该角色原有标定。布局有效时，个别跑停或掉头片段缺失、标定失效，只停用对应槽位，优先使用其他有效候选，无可用候选时回到普通步态。

## 物品与手持模型

- [Definitions](Inventory/Definitions/) 记录显示名、图标、占格、装备类型和可选的专用手持预制体。[SlotRules](Inventory/SlotRules/) 存放各装备槽的规则。
- [Manifests](Inventory/Manifests/) 存放运行时物品的片段模板。[物品清单目录](Inventory/物品清单目录.asset) 按完整物品类型标签查找清单，新增需要按类型恢复的物品时核对登记。
- [Weapons](Weapons/) 存放武器、配件和枪口特效预制体。[UI](UI/) 存放背包、健康面板和武器 HUD 的界面预制体。

**同一清单可以对应不同外观。** [MetalRifle](Inventory/Definitions/MetalRifle.asset) 与 [AK47](Inventory/Definitions/AK47.asset) 共用 [金属步枪清单](Inventory/Manifests/金属步枪_写实.asset)。前者沿用清单的 [手持模型](Weapons/Weapon_Rifle_Real_Metal_Held.prefab)，后者在物品定义中指定了 [AK47 模型](Weapons/AK47.prefab)。只换外观时先核对定义的 `heldPrefab`，避免误改共享清单。

## 维护引用

多个对象共用一组参数时引用同一份配置。改动前从资源的 `.meta` 取得 GUID，查找引用它的预制体、场景和配置，再核对变体及实例覆盖。移动或改名时保留原有 `.meta`。
