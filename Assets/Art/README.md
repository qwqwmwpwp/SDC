# 美术素材

按对象归档模型、材质与贴图，文件名标明对象和用途，如 `Hair.png`、`Hair.mat`。多个预制体共用同一素材时复用引用。装配与配置见[预制体与数据](../PrefabsAndData/README.md)。

| 素材 | 修改时检查 |
| --- | --- |
| [大厅图层](UI/Lobby/) | `station` 和 `focus` 是背景，`row` 和 `selectedRow` 是列表行。替换按钮时核对[主菜单各项的标签与高亮图](../PrefabsAndData/README.md#大厅与整备) |
| [武器构建](UI/Gunsmith/) | [Depot.png](UI/Gunsmith/Depot.png) 是背景，[GunsmithUI.png](UI/Gunsmith/GunsmithUI.png) 提供卡片、挂点和控件切片。槽位样式见[构建预制体](../PrefabsAndData/README.md#武器构建)，配件图取[物品图标](#背包素材) |
| [界面](UI/) | [背包](#背包素材)、[健康面板](UI/HealthPanel/)和[武器 HUD](UI/WeaponHUD/) 分目录存放。另见[字体](Fonts/)和[音频](Audio/) |
| [照小兔](ZhaoXiaoTu/) | 换骨架时核对[附属运动](../Code/Models/ZhaoXiaoTu/ZhaoSecondaryMotion.cs)所需的发辫、裙摆和身体骨骼 |
| [武器](Weapons/) | 手持外观由[物品定义与清单](../PrefabsAndData/README.md#物品与手持模型)选择 |
| [工厂](../Maps/Factory/) | 建筑、贴图与配套材质在地图目录 |

## 背包素材

| 要替换的画面 | 来源与[界面绑定](../PrefabsAndData/README.md#背包界面) |
| --- | --- |
| 战斗背景 | [FieldStation.png](UI/Inventory/FieldStation.png) 为静态虚化图，左侧提亮角色，中右保持低对比。整备沿用大厅背景 |
| 容器本体 | [FieldContainers.png](UI/Inventory/FieldContainers.png) 按 `ChestRig`、`Pocket`、`Backpack`、`SafeBox` 切片。优先取容器物品定义的 `icon`，未配定义时用 `containerIcon` |
| 物品图标 | 弹匣、弹药和配件用 [Inventory](UI/Inventory/) 下的 `Field_*.png`。更换定义的 `icon` 时，核对清单中的 `ImageFragment` 是否也要更新 |
| 标题与空槽 | `ContainerUI.headerIcons` 按 `ContainerKind` 取[容器符号](UI/Inventory/ContainerPictograms.png)和[背包图标](UI/Inventory/icon_backpack.png)。`LoadoutTemplateUI.emptySlots` 使用[装备剪影](UI/Inventory/EquipmentSilhouettes.png)和[主武器剪影](UI/WeaponHUD/Modules/Weapon-Silhouette.png) |

替换图集时保留 `.meta`、切片名称和子资源 ID，重切后复查引用。物品图使用透明底，名称、数量和描边由 UI 绘制。按实际格子大小检查轮廓，尤其是单格弹药的右下角数量和配件旋转后的顶部标签。

## GaspFix 动画导入

四类源文件用 `sourceGuid` 和 `sourceClipId` 定位原片段。替换 FBX 后，即使文件 GUID 没变，也要检查子片段编号。[导入工具](../Code/Animation/Editor/)生成片段，重裁后按新时间轴复核标定。

| 源文件 | 保留的数据 |
| --- | --- |
| `.gaitcycle` | [向前行走](GaspFix/GaitCycles/Walk_Loop_F.gaitcycle)定义公共相位，其余片段通过 `referenceGuid` 对齐循环姿势和双脚支撑 |
| `.supportclip` | 待机、跑停、掉头的双脚支撑。[跑停](GaspFix/GaitCycles/RunStopLeftFoot.supportclip)的 `remainingMeters` 按源帧率采样，剩余距离以米计，递减到零后留收势时间。[掉头](GaspFix/GaitCycles/RunTurnLeftLeftFoot.supportclip)的 `turnTiming.angleTimes` 记录转过 25%、50%、75% 总角度时的归一化时间 |
| `.bodymotion` | [受击动作](GaspFix/Injuries/)中的击倒、起身与死亡关键姿势 |
| `.riflepose` | [抬枪片段](GaspFix/RifleRaise.riflepose)的抵肩姿势、手臂与躯干轨迹 |
