# 角色动画与回放规范

## 从现象找入口

| 现象 | 先查 |
| --- | --- |
| 根节点前冲过远 | [运动目标](../Assets/Code/Behavior/MoveBehavior.cs)、[固定步制动](../Assets/Code/Behavior/MoveRules.cs)与[转向测量](Decisions.md#移动与转向) |
| 根节点已停，脚仍滑动 | [移动动画](../Assets/Code/Animation/Locomotion/LocomotionAnimation.cs)的步幅、相位和跑停占比 |
| 动作选对了，姿势或权重不对 | [播放提交](../Assets/Code/Animation/Playback/AnimationPlayback.cs)、[骨骼约束](../Assets/Code/Animation/Rig/CharacterRigPose.cs)与[资源绑定](../Assets/PrefabsAndData/README.md#动画标定与绑定) |
| 扣血后没动作、反应方向不对或射击被打断 | 先查[受击与控制](../Assets/Code/Behavior/README.md#受击与控制)是否已进入硬直、击倒或死亡，再查[局部受击](#局部受击)的选片、权重和模型是否在场 |
| 近墙枪身反转、换配件后偏离目标 | 换件后先查 [WeaponView.Bind](../Assets/Code/Inventory/Combat/WeaponView.cs) 是否取到新配件的枪口。[武器挂点](../Assets/Code/Animation/Rig/CharacterWeaponMount.cs)据此计算枪长，[武器约束](../Assets/Code/Animation/Rig/WeaponAimConstraint.cs)在躯干转动后重读枪托位置。实际接触查[帧末射击](../Assets/Code/Behavior/README.md#开火与换弹) |

[Player.AdvancePose](../Assets/Code/Player.cs) 分开读取目标与实速。运动副本从 [MotionSync.Sample](../Assets/Code/Network/MotionSync.cs) 取插值观测，全身接管时改用行为输出的目标。预计停步距离沿用物理固定步的制动规则。

## 模型装卸与精度

活动角色维护举枪进度和全身控制阶段。进入[本机视距](LocalLoading.md#角色视距)挂载模型后，[CharacterAnimation](../Assets/Code/Animation/CharacterAnimation.cs) 按当前运动和动作进度选片、混合并提交约束。重挂不延续旧 Animator 的脚步相位，不补播已消费的受击。若挂载时已死亡，[ActorModel.ShowCorpse](../Assets/Code/Models/ActorModel.cs) 直接显示卧地姿势。

两款战斗模型的[精度设置](../Assets/Code/Animation/Rig/CharacterRigPose.cs)仅用于其他角色。距离超过 40 米时，每脚只采一个支撑点，停用手指细节、附属运动和蒙皮投影。回到 38 米以内恢复。简化时身体动作和骨骼受击区仍在，角色离开视距才卸下整个模型。

## 动作怎样交接

- **走跑与弧线跑**　共用循环相位。步态重新出现时定位一次，持续移动只更新方向、走跑比例、弧线和步频。避免每帧用 `Play` 重置相位。
- **[跑停](../Assets/Code/Animation/Locomotion/ForwardRunStop.cs)** 按剩余制动距离查片段时间。停稳后继续收势，再次输入时允许迈步接管。
- **[掉头](../Assets/Code/Animation/Locomotion/ForwardRunTurn.cs)** 等身体实际转动再定左右，按累计偏航采样。原方向残速决定制动表现，剩余角度和新方向实速决定何时交回步态。
- **[接步](../Assets/Code/Animation/Locomotion/GaitPhase.cs)** 只在交接时比较双脚承重、支撑变化和相对位置。用上次求值间隔计算支撑变化率。被打断的动作淡出时继续采样，低速贴墙时按实速缩小步幅。
- **全身接管**　从可见姿势过渡，先占用待机份额，再按比例淡出移动。同一次击倒从倒下到卧地不重播。释放骨骼的条件见[受击与死亡](Decisions.md#受击与死亡)。

## 当前控制器约定

[player.controller](../Assets/PrefabsAndData/Characters/player.controller) 的前五层使用覆盖混合，末层使用加法混合。仅基础层默认权重为 1。代码控制切换，控制器内不另设自动过渡。前五层按 [CharacterMotionLayers](../Assets/Code/Animation/CharacterMotion.cs) 绑定，局部受击单独登记，避免改变脚步轨迹的索引。

| 层 | 采样约定 |
| --- | --- |
| `Base Layer` | 待机、击倒、起身与死亡起势。`CrossFadeInFixedTime` 的时长和偏移用秒，`Play` 的入口用归一化相位 |
| `Gait` | `MoveX`、`MoveZ` 表示局部方向，`RunWeight` 表示走跑比例，`ArcWeight` 带转向符号，`GaitSpeed` 是步频倍率 |
| `Stop` | 左右脚跑停按 `RunStopTime` 归一化采样 |
| `Turn` | 左右掉头各有两种脚步入口，按 `RunTurnTime` 归一化采样 |
| `Upper Body` | 通过[上身遮罩](../Assets/Art/GaspFix/Characters/PlayerUpperBody.mask)叠加持枪姿势。[抬枪](../Assets/Code/Animation/UpperBody/RifleRaiseMotion.cs)按 `RifleRaiseTime` 采样，30 帧/秒下第 7 帧抵肩，片段延续至第 9 帧 |
| `Hit Reaction` | 通过[受击遮罩](../Assets/Art/GaspFix/Characters/PlayerHitReaction.mask)叠加双侧锁骨、两节颈椎和头部旋转。状态按原速播放一次，默认状态为 `HitFront`，层权重为 0 时不显示 |

**移动层权重按剩余份额计算。** 若掉头、跑停、步态最终占比为 40%、30%、30%，对应层权重依次为 40%、50%、100%。持枪和受击各自按遮罩混合，不参与这次分配。

## 局部受击

[HitReactionAnimation](../Assets/Code/Animation/HitReactionAnimation.cs) 只在站立阶段处理 [ReactionDemand](../Assets/Code/Behavior/BodyProgress.cs)。这里的站立包括走跑、转向、持枪和换弹。新增或修改动作见[制作局部受击片段](../Assets/Art/README.md#制作局部受击片段)。

| 命中位置 | 如何选片 |
| --- | --- |
| 胸部 | 在角色局部空间比较弹道的横向和纵向分量。横向绝对值更大时，正 X 选 `HitLeft`，负 X 选 `HitRight`。其余方向中，正 Z 选 `HitBack`，否则选 `HitFront` |
| 手臂、腿 | 按命中的左、右肢体选 `HitLeft` 或 `HitRight`。腿部命中只取 30% 的肩颈权重，腿和骨盆继续服从步态与贴地 IK |
| 腹部、头部 | 分别选 `HitAbdomen`、`HitHead`。若已击倒或致死，直接交给全身动作 |

**连续命中。** 每次只保留一个目标片段。当前片段前 25% 内再次选中同片，肩颈倍率相同且躯干目标角向量之差小于 3° 时，沿用进度并保留较强反应。其余命中从当前姿势过渡，时长取 40 毫秒与新片时长的 20% 中较小者。片尾权重归零，击倒或死亡立即清除局部反应。

**保护枪口。** [HitReactionAnimation.Apply](../Assets/Code/Animation/HitReactionAnimation.cs) 按受击相位采样躯干弯曲曲线，[CharacterAnimation.Apply](../Assets/Code/Animation/CharacterAnimation.cs) 将偏移乘以 `1 − 抵肩权重`，[CharacterRigPose.Apply](../Assets/Code/Animation/Rig/CharacterRigPose.cs) 转到脊柱局部坐标并写入约束。完全抵肩后，即使没开镜，躯干偏移也应归零。肩颈仍可回弹，双手 IK 继续跟随握点，锁骨不再叠加程序旋转。

**缺片排查。** 第六层可省略。缺少单个状态或片段时跳过对应反馈，不重置步态和抬枪。若本机也无法开火，另查前五层绑定、当前帧姿态提交和真实枪口。重名、遮罩越界等配置错误见[绑定检查](../Assets/PrefabsAndData/README.md#动画标定与绑定)。

## 受击复验

默认人偶和照小兔各测一遍。用[姿势录像](#用录像检查切换)对照骨骼、层权重和动作交接，实际位移查刚体，扣弹和命中查战斗状态与主机结算。

| 场景 | 观察点 |
| --- | --- |
| 导入六个 `.hitmotion`，逐个预览并叠加到持枪待机 | 片段首尾回到参考姿势，只写[指定的五根骨骼](../Assets/Art/README.md#制作局部受击片段)。标准步枪爆头会击倒或致死，单测 `HitHead` 时用独立配置，让头部扣血低于[击倒门槛](../Assets/Code/Behavior/README.md#受击与控制)且不致死 |
| 奔跑、掉头、抵肩前点射、连射或换弹时普通受击 | 与未受击时对照位移和双脚相位。点射应按原抵肩时点发一枪，连射节奏和换弹阶段保持连续。另查[贴墙时的枪口](Camera.md#复验场景) |
| 同侧腿和手臂接连中弹，再击倒或致死 | 让两次命中分属两轮行为判断，检查肩颈权重切换。倒地、起身和布娃娃不残留局部反应，重进视距不补播 |
| 联机目标在命中与结算之间转身 | 对照射手看到的命中侧、主机复核的部位与遮挡、各端动作。局部反应用命中时的朝向，击倒方向按[结算时的朝向](Decisions.md#受击与死亡)判断 |

## 用录像检查切换

1. 运行时打开 [Tools/SDC/动画流转研究](../Assets/Code/Animation/Editor/AnimationStudyWindow.cs)，选战场中生成的活动角色根节点和模型 Animator，点「开始录制」。复现问题后点「停止并保存」，在「录像目录」查找 `.poseclip`。默认位置是 `Application.persistentDataPath/AnimationStudies`。
2. 编辑模式打开录像，用「上一处切换」「下一处切换」定位，再用「上一帧」「下一帧」对照根节点、支撑脚和朝向。优先复查跑停再起步、掉头中瞄准和起步时被击倒。
3. [采集器](../Assets/Code/Animation/Editor/AnimationStudyCapture.cs)记录根节点世界位姿、IK 后的骨骼局部姿势和渲染绑定。逐帧比较场上的材质引用，重建录像布局时通过 `CharacterCameraFade.OriginalMaterial` 把渐隐副本还原为原材质的资源标识。[预览器](../Assets/Code/Animation/Editor/AnimationStudyPreview.cs)依赖原网格和材质，不能用姿势录像验证[战斗镜头的屏幕裁剪](Camera.md#沿画面定位)。
4. [时间轴](../Assets/Code/Animation/Editor/AnimationStudyTimeline.cs)只推断切换，状态时间可能不同于外部采样时间。输入时刻与同帧命令需另查。

录制绑定当前根节点和 Animator。模型卸载或 AI 休眠会结束该段，重进视距后需重选实例并分段录制。长录像用临时文件缓存骨骼帧，评估开销时分开测多角色动画、录制写盘和停录压缩。
