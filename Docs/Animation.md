# 角色动画与回放规范

玩家和敌人共用这条动画流程。改动前先分清问题出在角色实际走过的路线、动作交接，还是录制与显示。手感目标和历史取舍见 [设计决策](Decisions.md)，场景与验证缺口见 [项目概览](Project.md)。

## 在哪里改

| 需要改变的结果 | 负责位置 | 维护边界 |
| --- | --- | --- |
| 移速、转向、制动距离 | [MoveBehavior](../Assets/Code/Behavior/MoveBehavior.cs) 给出目标，[MoveRules](../Assets/Code/Behavior/MoveRules.cs) 计算固定步变化，[CharacterPhysics](../Assets/Code/Physics/CharacterPhysics.cs) 驱动刚体 | 物理负责角色位移与朝向。停步距离按同一固定步规则预测，动画不再积分一遍速度 |
| 选哪个动作、从哪一帧接入、各占多少 | [CharacterAnimation](../Assets/Code/Animation/CharacterAnimation.cs) 协调全身与上身，[LocomotionAnimation](../Assets/Code/Animation/Locomotion/LocomotionAnimation.cs) 决定移动表现 | 读取运动目标与画面对应的实速、转角和支撑。输入变化可以先于物理反馈 |
| 如何把选定动作交给 Animator | [AnimationPlayback](../Assets/Code/Animation/Playback/AnimationPlayback.cs) | 统一写状态、采样参数和层权重。Animator 求值混合树并输出姿势，控制器内不另设自动切换规则 |
| 脚底贴地、握枪、局部受击 | [CharacterRigPose](../Assets/Code/Animation/Rig/CharacterRigPose.cs) | 站立约束共用恢复进度，左右手握力和受击部位分别处理。模型专属骨骼留在模型模块 |

掉头时，如果根节点已经停住，脚底仍在滑动，先查脚步相位和权重。如果根节点仍沿原方向冲得过远，先查运动目标和反向制动。

## 动作怎样交接

- **走跑和弧线跑**　共用循环相位。步态重新显露时定位一次，持续移动时只更新方向、走跑比例、弧线和步频。避免逐帧调用 `Play` 重新定位。
- **跑停**　[ForwardRunStop](../Assets/Code/Animation/Locomotion/ForwardRunStop.cs) 用剩余制动距离在标定曲线上查找片段时间。停稳后继续收势，重新输入时让迈步接管。
- **掉头**　[ForwardRunTurn](../Assets/Code/Animation/Locomotion/ForwardRunTurn.cs) 等身体实际开始转动再选左右，用累计偏航定位片段。原方向残速决定制动表现，剩余角度和新方向实速决定何时交回步态。
- **接步与打断**　[GaitPhase](../Assets/Code/Animation/Locomotion/GaitPhase.cs) 在交接时比较候选入口的双脚承重、承重变化方向和双脚相对位置。用上次求值的帧间隔换算支撑变化率。被打断的动作在淡出期间继续采样，换向过零只短暂保留步态，低速贴墙时应回到实际步幅。
- **全身接管**　击倒或有效死亡起势沿用当前可见姿势，在同一段过渡中先接管待机份额，再按原比例淡出移动动作。倒下与卧地共用片段，同一次倒地不重播。死亡起势不可用时保留最后姿势交给布娃娃。

## 当前控制器约定

[player.controller](../Assets/PrefabsAndData/Characters/player.controller) 从下到上有五个覆盖层。只有基础层默认权重为 1，只有上身层使用遮罩。修改布局时同时核对 [层与动作映射](../Assets/Code/Animation/CharacterMotion.cs) 和 [资源绑定](../Assets/PrefabsAndData/README.md)。

| 层 | 内容 | 播放参数 |
| --- | --- | --- |
| `Base Layer` | 待机、击倒、起身、死亡起势 | `CrossFadeInFixedTime` 的时长和偏移用秒，`Play` 的入口用归一化相位 |
| `Gait` | `Locomotion` 走跑混合树 | `MoveX`、`MoveZ` 为局部方向，`RunWeight` 为走跑比例，`ArcWeight` 为有符号弧线权重，`GaitSpeed` 为步频倍率 |
| `Stop` | 左右脚跑停 | `RunStopTime` 为归一化采样时间 |
| `Turn` | 左右转向各两种脚步入口 | `RunTurnTime` 为归一化采样时间 |
| `Upper Body` | 抬枪与抵肩 | `RifleRaiseTime` 与肩部权重取自同一份逻辑进度 |

**区分动作占比与层权重。** 移动模块提交步态、跑停和掉头的最终占比，总和最多为 1，余量留给基础层。假设掉头占 40%、跑停占 30%、步态占 30%。`Turn` 覆盖 40% 后还剩 60%，`Stop` 只需取剩余份额的一半，`Gait` 用完最后的 30%。因此录像中的三层权重依次为 40%、50%、100%，不能直接相加。上身遮罩单独处理。

## 用录像检查切换

从 [Tools/SDC/动画流转研究](../Assets/Code/Animation/Editor/AnimationStudyWindow.cs) 打开窗口。在运行模式选择角色根节点和模型 Animator，录制后点「停止并保存」。通过「录像目录」查找 `.poseclip`。在编辑模式打开录像，用「上一处切换」「下一处切换」定位，再逐帧检查接触脚、根节点位移和朝向。

- [采集器](../Assets/Code/Animation/Editor/AnimationStudyCapture.cs) 在帧末只读根节点世界位姿、渲染所需骨骼的最终局部姿势和 Animator 公开状态。保留 IK 与附属运动结果。更换装备或只替换蒙皮骨骼引用时也要识别新绑定。
- [预览器](../Assets/Code/Animation/Editor/AnimationStudyPreview.cs) 按录制帧直接还原姿势，不启动角色行为、控制器或 IK。完整外观仍需要项目中的网格和材质。骨骼帧用临时文件缓存，退出时释放。长录制还需关注索引内存、临时磁盘和停录压缩耗时。
- [时间轴](../Assets/Code/Animation/Editor/AnimationStudyTimeline.cs) 根据层参与情况、状态、过渡和主片段变化推断切换。状态时间不一定等于外部采样时间。录像无法还原同帧内的每条命令，也无法单独确定输入发生时刻。
