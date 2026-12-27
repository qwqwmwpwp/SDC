# 美术素材

按对象归档模型、材质与贴图，文件名标明对象和用途，如 `Hair.png`、`Hair.mat`。多个预制体共用同一素材时复用引用。装配与配置见[预制体与数据](../PrefabsAndData/README.md)。

| 素材 | 修改时检查 |
| --- | --- |
| [大厅图层](UI/Lobby/) | `station` 和 `focus` 是背景，`row` 和 `selectedRow` 是列表行。替换按钮时核对[主菜单各项的标签与高亮图](../PrefabsAndData/README.md#大厅与整备) |
| [武器构建](UI/Gunsmith/) | [Depot.png](UI/Gunsmith/Depot.png) 是背景，[GunsmithUI.png](UI/Gunsmith/GunsmithUI.png) 提供卡片、挂点和控件切片。槽位样式见[构建预制体](../PrefabsAndData/README.md#武器构建)，配件图取[物品图标](#背包素材) |
| [准星与命中反馈](UI/Reticle/) | `Aim` 和 `MuzzleBlocked` 用于准星与枪口受阻提示。`Hit`、`Headshot`、`Kill` 分别配用[音效](Audio/)目录下的 `Reticle_*.wav`。核对[镜头预制体](../PrefabsAndData/战斗镜头.prefab)与[显示条件](../../Docs/Camera.md#准星与命中反馈) |
| [界面](UI/) | [背包](#背包素材)、[健康面板](UI/HealthPanel/)和[武器 HUD](UI/WeaponHUD/) 分目录存放。另见[字体](Fonts/)和[音频](Audio/) |
| [照小兔](ZhaoXiaoTu/) | 换骨架时核对[附属运动](../Code/Models/ZhaoXiaoTu/ZhaoSecondaryMotion.cs)所需的发辫、裙摆和身体骨骼 |
| [武器](Weapons/) | 手持外观由[物品定义与清单](../PrefabsAndData/README.md#物品与手持模型)选择 |
| [工厂](../Maps/Factory/) | 建筑、贴图与配套材质在地图目录 |

## 背包素材

| 要替换的画面 | 来源与[界面绑定](../PrefabsAndData/README.md#背包界面) |
| --- | --- |
| 战斗背景 | [FieldStation.png](UI/Inventory/FieldStation.png) 为静态虚化图，左侧提亮角色，中右保持低对比。整备沿用大厅背景 |
| 容器本体 | [FieldContainers.png](UI/Inventory/FieldContainers.png) 按 `ChestRig`、`Pocket`、`Backpack`、`SafeBox` 切片，绑定到[对应物品定义](../PrefabsAndData/Inventory/Definitions/)的 `icon`。更换后核对穿戴和入库时的图标，弹挂与背包还要核对整包落地时的显示 |
| 物品图标 | 弹匣、弹药和配件用 [Inventory](UI/Inventory/) 下的 `Field_*.png`。更换定义的 `icon` 时，核对清单中的 `ImageFragment` 是否也要更新 |
| 标题与空槽 | `ContainerUI.headerIcons` 按 `ContainerKind` 取[容器符号](UI/Inventory/ContainerPictograms.png)和[背包图标](UI/Inventory/icon_backpack.png)。`LoadoutTemplateUI.emptySlots` 使用[装备剪影](UI/Inventory/EquipmentSilhouettes.png)和[主武器剪影](UI/WeaponHUD/Modules/Weapon-Silhouette.png) |

替换图集时保留 `.meta`、切片名称和子资源 ID，重切后复查引用。物品图使用透明底，名称、数量和描边由 UI 绘制。按实际格子大小检查轮廓，尤其是单格弹药的右下角数量和配件旋转后的顶部标签。

## GaspFix 动画导入

下列源文件用 `sourceGuid` 和 `sourceClipId` 定位原片段。替换 FBX 后，即使文件 GUID 没变，也要检查子片段编号。[导入工具](../Code/Animation/Editor/)生成片段，重裁后按新时间轴复核标定。

| 源文件 | 保留的数据 |
| --- | --- |
| `.gaitcycle` | [向前行走](GaspFix/GaitCycles/Walk_Loop_F.gaitcycle)定义公共相位，其余片段通过 `referenceGuid` 对齐循环姿势和双脚支撑 |
| `.supportclip` | 待机、跑停、掉头的双脚支撑。[跑停](GaspFix/GaitCycles/RunStopLeftFoot.supportclip)的 `remainingMeters` 按源帧率采样，剩余距离以米计，递减到零后留收势时间。[掉头](GaspFix/GaitCycles/RunTurnLeftLeftFoot.supportclip)的 `turnTiming.angleTimes` 记录转过 25%、50%、75% 总角度时的归一化时间 |
| `.bodymotion` | 击倒、起身与死亡的全身姿势。以[向后击倒](GaspFix/Injuries/KnockdownBack.bodymotion)为例，关键帧按秒记录，含骨盆位移和四肢动作 |
| `.riflepose` | [抬枪片段](GaspFix/RifleRaise.riflepose)的抵肩姿势、手臂与躯干轨迹 |
| `.hitmotion` | [局部受击](GaspFix/Injuries/HitLeft.hitmotion)的肩颈和头部旋转。使用持枪待机首帧作为加法参考姿势 |

## 制作局部受击片段

修改现有动作时，直接编辑 [Injuries](GaspFix/Injuries/) 下对应的 `.hitmotion`，保留配套 `.meta`。以 [HitLeft](GaspFix/Injuries/HitLeft.hitmotion) 为例，`frames` 为 14，按 60 帧/秒采样，时长约 0.233 秒。最短为 6 个帧间隔。

1. **定姿势。** `keys` 依次填写冲击、峰值、回收、回弹四组姿势，分别位于片长的 12.5%、25%、50%、75%。[导入器](../Code/Animation/Editor/HitMotionImporter.cs)自动补首尾的零偏移，参考当前[持枪待机](GaspFix/_FixedRifle/Idle/M_Neutral_Stand_Idle_Loop_Rifle.FBX)的 `InPlace` 片段。改变总时长即可调整节奏。
2. **调角度。** 单位为度。`left`、`right` 的 X 表示锁骨后缩，Y 表示上提，左右镜像由导入器处理。`neck`、`head` 的 XYZ 依次表示俯仰、转头、侧倾。两节颈椎按 60% 和 40% 分担 `neck`，`head` 再叠加头部动作。
3. **接控制器。** 文件主名、导入片段、[HitMotion 枚举](../Code/Animation/HitReactionAnimation.cs)与 [Hit Reaction 层](../../Docs/Animation.md#当前控制器约定)的状态同名。新增方向时同步修改选片规则，使用常速非循环片段，不连自动过渡。不要把局部动作加入步态枚举。
4. **查影响范围。** [受击遮罩](GaspFix/Characters/PlayerHitReaction.mask)只开启 `clavicle_l`、`clavicle_r`、`neck_01`、`neck_02` 和 `head`。片段只写这五根骨骼的局部旋转。脊柱弯曲由战斗 Rig 处理，根、骨盆、脚部支撑和武器挂点保持原有驱动。

对照自由移动和抵肩姿势，观察冲击峰值、回弹和收尾。选片与混合见[局部受击](../../Docs/Animation.md#局部受击)，连续命中与开火见[受击复验](../../Docs/Animation.md#受击复验)。
