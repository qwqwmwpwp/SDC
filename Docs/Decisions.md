# SDC 设计决策

这里记录会影响后续取舍的决定和失败经验。标为「已确认」的条目保留用户明确选择的方向，标为「当前实现」的条目说明代码如何满足这些目标，后续方案可以改变实现。具体入口、版本和验证范围见 [项目概览](Project.md)。

## 移动与转向

**已确认的手感目标**　自由移动有重量感，身体朝向参与发力限制。瞄准移动优先响应，使角色能保持视向并沿其他方向移动。弧线转向、快速转向和急转应体现同一套运动规则在不同输入下的连续变化。

**当前实现**　[MoveRules](../Assets/Code/Behavior/MoveRules.cs) 根据转向能力和速度差限制每步变化。自由移动大幅偏转时先削弱向前发力，定向移动可独立控制朝向与位移。即便运动规则连续，表现层仍可为 [跑停](../Assets/Code/Animation/Locomotion/ForwardRunStop.cs) 和 [掉头](../Assets/Code/Animation/Locomotion/ForwardRunTurn.cs) 选用专门片段。

**已回退的尝试 · 2026-12-12**　当时的一轮重写出现匀速跑动时动画相位停顿、跑步转向误播步行动作和交接不自然。修正采样后，原录像里的局部停顿得到改善，整体手感仍未获认可。该轮实现已回退到当时的 `036d23e`，此提交仅用于定位历史。之后的移动改动需要按各自版本评价。

**重试时如何判断**　先确定异常来自目标速度、物理实速、动作选择还是播放相位。局部录像能验证其中一个原因，完整手感还涉及连续转向、减速停步、瞄准切换和脚下接触。增加混合动作时同时评估多角色开销。

## 行为判断和切换

**已确认**　保留按顺序判断行为的方式，切换交给状态机。普通计划在帧末形成，下一次角色更新开始时交接。这样可以独立调整申请顺序和进入、续接、退出规则，候选行为也不会在判断时提前产生执行效果。

**当前实现**　[BehaviorPlanner](../Assets/Code/Behavior/BehaviorPlanner.cs) 在上下身槽位的副本上处理竞争，还会询问现有行为能否被打断。普通候选依次为击倒、硬直、攻击、瞄准，移动补齐空闲下身。[BehaviorStateMachine](../Assets/Code/Behavior/BehaviorStateMachine.cs) 负责交接时复核。顺序决定谁先申请，能否抢占还取决于当前行为。死亡另走优先路径。

## 伤害结算与受击反应

**已确认**　命中确认后立即结算生命和部位损伤，受伤动作与死亡行为可以稍后响应。角色可能还保持上一帧姿势，此时是否存活已经有确定结果。

**当前实现**　[CharacterHealth](../Assets/Code/Behavior/CharacterHealth.cs) 对每次有效伤害结算数值。两次行为判断之间只保留最强的待处理非致死冲击，较弱命中仍然扣血。首次致死会锁定方向并撤销普通受击。改动连发或散弹时，分开核对一发内多颗弹丸的合并和多次受击之间的反应选择，以免把只播一次反应误判成只结算一次伤害。

## 死亡行为、动画与物理

**已确认**　死亡行为与动画分离。生命状态决定角色何时死亡，起势片段的时长不决定死亡是否生效。缺少动画或角色已在倒地过程中，仍应能够交给物理系统。

**当前实现**　[DeathBehavior](../Assets/Code/Behavior/DeathBehavior.cs) 接管行为槽位。[DeathAnimation](../Assets/Code/Animation/FullBody/DeathAnimation.cs) 只在站立、有支撑且片段可用时播放起势。由 [Player](../Assets/Code/Player.cs) 协调姿势采样、骨骼释放和 [CharacterRagdoll](../Assets/Code/Physics/CharacterRagdoll.cs) 接管。排查尸体弹跳或穿插时，关注松开骨骼的时刻、继承的速度和碰撞体初始位置。

## 模型专属运动

**已确认**　照小兔使用独立预制体。模型自行处理附属骨骼，通用角色逻辑无需认识某一套发辫、裙摆或兔尾。这样替换外观时可以继续复用原有输入、武器和行为系统。

**当前实现与经验**　[ZhaoSecondaryMotion](../Assets/Code/Models/ZhaoXiaoTu/ZhaoSecondaryMotion.cs) 在模型层级内解析骨骼，位于独立程序集。早期反馈中，静止时辫尾垂度和移动时突然甩动是两个问题。调整静态形状后仍需观察连续动作，尤其是起步、急停和快速反向。

## 攻击申请与最终开火

**当前实现 · 2026-12-18**　[AttackBehavior](../Assets/Code/Behavior/AttackBehavior.cs) 保存获准的武器动作。[CharacterWeaponExecution](../Assets/Code/Behavior/CharacterWeaponExecution.cs) 在姿态和视线可用后，于帧末复核输入来源、装备实例与本帧许可，再交给 [CharacterEquipment](../Assets/Code/Inventory/CharacterEquipment.cs) 提交。这样在换装、撤销输入或角色死亡后，旧枪的操作不会直接落到新枪上。

修改射击时序时要能回答两个问题。扣弹和命中对应哪次操作？从获准到提交之间发生换装或死亡时，谁负责使旧操作失效？
