using RPG4.Backpack.Items;
using UnityEngine;

// 战场可在角色激活前绑定同步端。角色只关心控制范围、动作与运动结果。
internal interface ICharacterSync
{
    bool Replica { get; }
    IFirearmRequests Requests { get; }
    Vector3 InteractionPosition { get; }
    Vector3 VisualOffset { get; }
    Pose? DisplayPose { get; }
    Vector3 ObservedAim { get; }
    float ObservedPhase { get; }

    // 本机控制与远端副本共用原本的物理对象和伤情。
    void Initialize(CharacterPhysics motor, CharacterHealth health);

    // 主机在正式提交后通知其他观察者。本人已经本地预测，不重播。
    void ShotCommitted(ItemId weapon);

    // 行为生效后发布受击和控制结果。
    void AfterActions(ReactionDemand? reaction, in ControlState previous);

    // 同一次采样同时摆放运动副本并给出用于动画的实速和目标。
    MotionSnapshot Sample(out MotionTarget goal);
}
