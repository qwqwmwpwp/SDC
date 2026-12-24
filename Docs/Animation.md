# 角色动画与回放规范

## 从现象找入口

| 现象 | 先查 |
| --- | --- |
| 根节点前冲过远 | [运动目标](../Assets/Code/Behavior/MoveBehavior.cs)、[固定步制动](../Assets/Code/Behavior/MoveRules.cs)与[转向测量](Decisions.md#移动与转向) |
| 根节点已停，脚仍滑动 | [移动动画](../Assets/Code/Animation/Locomotion/LocomotionAnimation.cs)的步幅、相位和跑停占比 |
| 动作选对了，姿势或权重不对 | [播放提交](../Assets/Code/Animation/Playback/AnimationPlayback.cs)、[骨骼约束](../Assets/Code/Animation/Rig/CharacterRigPose.cs)与[资源绑定](../Assets/PrefabsAndData/README.md#动画标定与绑定) |
| 近墙枪身反转、换配件后偏离目标 | [武器挂点](../Assets/Code/Animation/Rig/CharacterWeaponMount.cs)提供目标、视线和当前枪长。[武器约束](../Assets/Code/Animation/Rig/WeaponAimConstraint.cs)在躯干转动后重读枪托位置。实际接触查[帧末射击](../Assets/Code/Behavior/README.md#开火与换弹) |

[Player.Present](../Assets/Code/Player.cs) 分开读取目标与实速。运动副本从 [MotionSync.Sample](../Assets/Code/Network/MotionSync.cs) 取插值观测，全身接管时改用行为输出的目标。各端通过 [CharacterAnimation](../Assets/Code/Animation/CharacterAnimation.cs) 本地选片和混合。预计停步距离沿用物理固定步的制动规则。

## 动作怎样交接

- **走跑与弧线跑**　共用循环相位。步态重新出现时定位一次，持续移动只更新方向、走跑比例、弧线和步频。避免每帧用 `Play` 重置相位。
- **[跑停](../Assets/Code/Animation/Locomotion/ForwardRunStop.cs)** 按剩余制动距离查片段时间。停稳后继续收势，再次输入时允许迈步接管。
- **[掉头](../Assets/Code/Animation/Locomotion/ForwardRunTurn.cs)** 等身体实际转动再定左右，按累计偏航采样。原方向残速决定制动表现，剩余角度和新方向实速决定何时交回步态。
- **[接步](../Assets/Code/Animation/Locomotion/GaitPhase.cs)** 只在交接时比较双脚承重、支撑变化和相对位置。用上次求值间隔计算支撑变化率。被打断的动作淡出时继续采样，低速贴墙时按实速缩小步幅。
- **全身接管**　从可见姿势过渡，先占用待机份额，再按比例淡出移动。同一次击倒从倒下到卧地不重播。释放骨骼的条件见[受击与死亡](Decisions.md#受击与死亡)。

## 当前控制器约定

[player.controller](../Assets/PrefabsAndData/Characters/player.controller) 从下到上有五个覆盖层。仅基础层默认权重为 1，仅上身层使用遮罩。改布局时同步核对 [CharacterMotion](../Assets/Code/Animation/CharacterMotion.cs)。连续参数只在数值变化或控制器重绑后提交。控制器内不另设自动切换。

| 层 | 采样约定 |
| --- | --- |
| `Base Layer` | 待机、击倒、起身与死亡起势。`CrossFadeInFixedTime` 的时长和偏移用秒，`Play` 的入口用归一化相位 |
| `Gait` | `MoveX`、`MoveZ` 表示局部方向，`RunWeight` 表示走跑比例，`ArcWeight` 带转向符号，`GaitSpeed` 是步频倍率 |
| `Stop` | 左右脚跑停按 `RunStopTime` 归一化采样 |
| `Turn` | 左右掉头各有两种脚步入口，按 `RunTurnTime` 归一化采样 |
| `Upper Body` | [抬枪](../Assets/Code/Animation/UpperBody/RifleRaiseMotion.cs)按 `RifleRaiseTime` 采样。30 帧/秒下第 7 帧抵肩，肩部权重已到 1，片段延续至第 9 帧 |

**层权重不能直接相加。** 若掉头、跑停、步态最终占比为 40%、30%、30%，`Turn` 覆盖 40% 后还剩 60%，`Stop` 取剩余的一半，`Gait` 用完余量。对应层权重依次为 40%、50%、100%。上身遮罩单独计算。

## 用录像检查切换

1. 运行时打开 [Tools/SDC/动画流转研究](../Assets/Code/Animation/Editor/AnimationStudyWindow.cs)，选战场中生成的活动角色根节点和模型 Animator，点「开始录制」。复现问题后点「停止并保存」，在「录像目录」查找 `.poseclip`。默认位置是 `Application.persistentDataPath/AnimationStudies`。
2. 编辑模式打开录像，用「上一处切换」「下一处切换」逐帧对照根节点、支撑脚和朝向。优先复查跑停再起步、掉头中瞄准和起步时被击倒。
3. [采集器](../Assets/Code/Animation/Editor/AnimationStudyCapture.cs)记录根节点世界位姿、IK 后的骨骼局部姿势和渲染绑定。逐帧比较场上的材质引用，重建录像布局时通过 `CharacterCameraFade.OriginalMaterial` 把渐隐副本还原为原材质的资源标识。[预览器](../Assets/Code/Animation/Editor/AnimationStudyPreview.cs)依赖原网格和材质，不能用姿势录像验证[战斗镜头的屏幕裁剪](Camera.md#沿画面定位)。
4. [时间轴](../Assets/Code/Animation/Editor/AnimationStudyTimeline.cs)只推断切换，状态时间可能不同于外部采样时间。输入时刻与同帧命令需另查。

长录像用临时文件缓存骨骼帧。评估开销时分开测多角色动画、录制写盘和停录压缩。
