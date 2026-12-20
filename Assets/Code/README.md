# 代码目录

[Player.cs](Player.cs) 负责单个角色的更新时序。追踪跨模块调用时看 [项目概览](../../Docs/Project.md)，调整行为竞争、打断或接入新动作时看 [行为系统](Behavior/README.md)。

## 按修改目的找入口

| 想改什么 | 从哪里看 |
| --- | --- |
| 玩家操作、敌人巡逻与交战 | [Input](Input/) 中的玩家和敌人输入管线生成意愿，[Camera](Camera/) 提供观察与肩射视角 |
| 行为切换、受击和移动规则 | [Behavior](Behavior/) 负责判断与执行。[Physics](Physics/) 处理刚体接触、支撑、弹道命中和布娃娃 |
| 动作播放、步态与骨骼约束 | [Animation](Animation/) 处理通用表现，[Models](Models/) 维护特定模型的附属运动 |
| 装备、扣弹、背包和界面 | [Inventory](Inventory/) 负责装备与库存。[背包界面](Inventory/LoadoutTemplate/Presentation/) 处理容器展示和拖放，[UI](UI/) 负责武器与健康显示 |
| 游戏标签与配置类型 | [Foundation/Tags](Foundation/Tags/) 提供游戏标签。配置类型随功能代码存放，配置实例放在 [预制体与数据目录](../PrefabsAndData/README.md) |

## 编写和移动脚本

- 按功能归档，由负责该功能的类型维护状态和规则。仅供编辑器使用的脚本放在对应功能的 `Editor` 子目录，例如 [动画导入与预览工具](Animation/Editor/)。
- 类型名用 PascalCase，可挂载组件的文件名与类名一致。类型和方法声明上方用一句中文说明职责。每个源码文件最多 500 行，含注释和空行。
- 移动或重命名已引用脚本时保留原有 `.meta`。跨目录移动前核对所属 `.asmdef` 和依赖方向，尤其是背包各程序集与 [照小兔独立程序集](Models/ZhaoXiaoTu/SDC.Models.ZhaoXiaoTu.asmdef)。
