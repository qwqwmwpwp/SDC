# 美术素材

`Assets/Art` 存放模型、材质、贴图、动画、音频、字体和界面图像。组装后的角色、武器和界面放在 [预制体与数据目录](../PrefabsAndData/README.md)。工厂建筑及配套材质另见 [Maps/Factory](../Maps/Factory/)。

## 素材入口

- [ZhaoXiaoTu](ZhaoXiaoTu/) 包含照小兔的模型、贴图和材质。替换骨架时核对 [模型附属运动](../Code/Models/ZhaoXiaoTu/ZhaoSecondaryMotion.cs) 所绑定的发辫、裙摆和身体骨骼。
- [Weapons](Weapons/) 按武器和共用素材归档。手持模型的选择由 [物品定义和清单](../PrefabsAndData/Inventory/) 控制。
- [UI](UI/) 按背包、健康面板、武器 HUD 和共用图像归档。字体在 [Fonts](Fonts/)，音频在 [Audio](Audio/)。

## GaspFix 动画素材

[导入工具](../Code/Animation/Editor/) 根据以下源文件生成动画片段。排查动作变化时，从控制器引用的片段回查对应源文件。

| 源文件 | 导入内容 |
| --- | --- |
| [GaitCycles](GaspFix/GaitCycles/) 下的 `.gaitcycle` | 将循环姿势和双脚支撑曲线映射到共用步态相位 |
| 同目录的 `.supportclip` | 为待机、跑停和掉头生成双脚支撑曲线，同时提供跑停距离或掉头转角标定 |
| [Injuries](GaspFix/Injuries/) 下的 `.bodymotion` | 根据关键姿势生成击倒、起身和死亡片段 |
| [RifleRaise.riflepose](GaspFix/RifleRaise.riflepose) | 根据抵肩姿势与手臂、躯干轨迹生成抬枪片段 |

步态和支撑片段通过 `sourceGuid` 与 `sourceClipId` 定位源动画。替换 FBX 后若只有部分动作异常，除检查 `.meta` 外，还要检查相应的子资源编号是否仍能解析。控制器与角色预制体的绑定见 [角色配置](../PrefabsAndData/README.md)。

重新裁切片段时，按裁切后的时间轴核对以下数据。

- [跑停示例](GaspFix/GaitCycles/RunStopLeftFoot.supportclip) 的 `remainingMeters` 按源片段帧率采样，单位为米，逐项递减到零。零距离之后要留出收势时间。
- [掉头示例](GaspFix/GaitCycles/RunTurnLeftLeftFoot.supportclip) 的 `turnTiming.angleTimes` 依次记录转过总角程 25%、50%、75% 时的归一化时刻。检查实际转角采样区间的左右脚支撑，接步由曲线与轨迹决定，无需另填出口脚标记。

## 更新素材

同一对象的配套文件放在一起，文件名标明对象和用途，例如 `Hair.png` 与 `Hair.mat`。多个预制体使用同一素材时直接复用引用。更新、改名或移动素材时保留原有 `.meta`，避免断开场景和预制体引用。
