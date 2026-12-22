using System;
using UnityEngine;

// 每个模型独立绑定碰撞外形。各碰撞体的直接父级就是受物理驱动的骨骼。
[Serializable]
internal sealed class CharacterRagdoll
{
    [SerializeField] private BoxCollider pelvis, chest;
    [SerializeField] private SphereCollider head;
    [SerializeField] private CapsuleCollider leftUpperArm, leftForearm, rightUpperArm, rightForearm;
    [SerializeField] private CapsuleCollider leftThigh, leftShin, rightThigh, rightShin;

    private sealed class Part
    {
        internal readonly Collider Shape;
        internal readonly Rigidbody Body;
        internal Pose Pose;
        internal Vector3 Velocity, Spin;

        // 在模型初始姿势下建刚体和关节，存活期间仅由动画驱动。
        internal Part(Collider shape, float mass)
        {
            Shape = shape;
            Shape.enabled = false;
            Body = shape.transform.parent.gameObject.AddComponent<Rigidbody>();
            Body.isKinematic = true;
            Body.useGravity = false;
            Body.mass = mass;
            Body.angularDrag = 0.5f;
            Body.maxDepenetrationVelocity = 2f;
            Body.solverIterations = 12;
            Body.solverVelocityIterations = 4;
        }

        // 轴线从角色坐标系换算到各模型的骨骼局部空间。屈伸轴为 twist，次轴为 swing。
        internal void Connect(Part parent, Vector3 axis, Vector3 swing, float low, float high, float side, float turn)
        {
            Transform bone = Body.transform;
            var joint = bone.gameObject.AddComponent<CharacterJoint>();
            joint.axis = bone.InverseTransformDirection(axis);
            joint.swingAxis = bone.InverseTransformDirection(swing);
            joint.lowTwistLimit = new SoftJointLimit { limit = low };
            joint.highTwistLimit = new SoftJointLimit { limit = high };
            joint.swing1Limit = new SoftJointLimit { limit = side };
            joint.swing2Limit = new SoftJointLimit { limit = turn };
            joint.enableProjection = true;
            joint.projectionDistance = 0.04f;
            joint.projectionAngle = 12f;
            joint.enablePreprocessing = false;
            joint.enableCollision = false;
            joint.autoConfigureConnectedAnchor = false;
            joint.connectedBody = parent.Body;
            joint.connectedAnchor = parent.Body.transform.InverseTransformPoint(bone.position);
        }
    }

    private Part[] parts;
    private Vector3 previousRoot;
    private double previousTime;
    private int previousFrame = -1;
    internal bool Ready => parts != null;
    internal Vector3 Position => pelvis.transform.parent.position;

    // 先整体验证，避免只给半边身体添加刚体。关节零位取预制体绑定姿势。
    internal void Bind(Transform root)
    {
        var shapes = new Collider[] { pelvis, chest, head, leftUpperArm, leftForearm, rightUpperArm,
            rightForearm, leftThigh, leftShin, rightThigh, rightShin };
        int layer = LayerMask.NameToLayer("CharacterRagdoll");
        for (int i = 0; i < shapes.Length; i++)
        {
            var shape = shapes[i];
            Transform bone = shape ? shape.transform.parent : null;
            if (!bone || bone == root || !bone.IsChildOf(root) || bone.TryGetComponent<Rigidbody>(out _) ||
                shape.isTrigger || shape.gameObject.layer != layer)
            {
                Debug.LogError($"布娃娃第 {i + 1} 个碰撞体缺失、层或骨骼绑定无效。", root);
                return;
            }
            for (int j = 0; j < i; j++)
                if (shapes[j].transform.parent == bone)
                {
                    Debug.LogError($"布娃娃骨骼重复绑定：{bone.name}", root);
                    return;
                }
        }

        var hips = new Part(pelvis, 15f);
        var torso = new Part(chest, 20f);
        var skull = new Part(head, 5f);
        parts = new Part[shapes.Length];
        parts[0] = hips;
        parts[1] = torso;
        parts[2] = skull;
        torso.Connect(hips, root.right, root.forward, -30f, 45f, 25f, 35f);
        skull.Connect(torso, root.right, root.forward, -40f, 40f, 35f, 55f);
        BindArm(3, torso, leftUpperArm, leftForearm, root.up, root.forward);
        BindArm(5, torso, rightUpperArm, rightForearm, -root.up, -root.forward);
        BindLeg(7, hips, leftThigh, leftShin, root);
        BindLeg(9, hips, rightThigh, rightShin, root);
    }

    private void BindArm(int index, Part torso, Collider arm, Collider forearm, Vector3 bend, Vector3 swing)
    {
        var upper = parts[index] = new Part(arm, 2f);
        var lower = parts[index + 1] = new Part(forearm, 1.5f);
        upper.Connect(torso, bend, swing, -65f, 105f, 100f, 80f);
        lower.Connect(upper, bend, swing, -5f, 135f, 0f, 15f);
    }

    private void BindLeg(int index, Part hips, Collider thigh, Collider shin, Transform root)
    {
        var upper = parts[index] = new Part(thigh, 8f);
        var lower = parts[index + 1] = new Part(shin, 3.5f);
        upper.Connect(hips, root.right, root.forward, -115f, 35f, 45f, 35f);
        lower.Connect(upper, root.right, root.forward, -5f, 135f, 0f, 0f);
    }

    // 网络交接造成的转向不属于骨骼运动，不能把瞬间校正换算成释放时的角速度。
    internal void DiscardPreviousPose() => previousFrame = -1;

    // 普通帧记录姿势。交接帧求速度，先扣除根节点的渲染位移，再叠加真实物理速度。
    internal void Sample(Rigidbody root, bool releasing)
    {
        if (!Ready) return;
        Vector3 position = root.transform.position;
        float dt = (float)(Time.timeAsDouble - previousTime);
        bool continuous = previousFrame == Time.frameCount - 1 && dt > 0.0001f && dt <= 0.1f;
        Vector3 delta = position - previousRoot;
        foreach (var part in parts)
        {
            Transform bone = part.Body.transform;
            var current = new Pose(bone.position, bone.rotation);
            if (releasing)
            {
                part.Velocity = continuous ? root.velocity : root.GetPointVelocity(current.position);
                part.Spin = root.angularVelocity;
                if (continuous)
                {
                    Vector3 relative = (current.position - part.Pose.position - delta) / dt;
                    part.Velocity += Vector3.ClampMagnitude(relative, 8f);
                    var rotation = current.rotation * Quaternion.Inverse(part.Pose.rotation);
                    rotation.ToAngleAxis(out float angle, out Vector3 axis);
                    if (angle > 180f) angle -= 360f;
                    part.Spin = Mathf.Abs(angle) < 0.001f ? Vector3.zero :
                        axis * Mathf.Clamp(angle * Mathf.Deg2Rad / dt, -12f, 12f);
                }
            }
            part.Pose = current;
        }
        previousRoot = position;
        previousFrame = Time.frameCount;
        previousTime = Time.timeAsDouble;
    }

    // 先按父子次序恢复最终世界姿势，再一起放开刚体，防止关闭动画图后姿势被重置。
    internal void Activate()
    {
        if (!Ready) return;
        foreach (var part in parts)
        {
            part.Body.transform.SetPositionAndRotation(part.Pose.position, part.Pose.rotation);
            part.Body.position = part.Pose.position;
            part.Body.rotation = part.Pose.rotation;
            part.Shape.enabled = true;
        }
        foreach (var part in parts)
        {
            var body = part.Body;
            body.ResetCenterOfMass();
            body.ResetInertiaTensor();
            body.isKinematic = false;
            body.useGravity = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.maxAngularVelocity = 12f;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.velocity = part.Velocity + Vector3.Cross(part.Spin, body.worldCenterOfMass - part.Pose.position);
            body.angularVelocity = part.Spin;
        }
    }
}
