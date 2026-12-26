using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations.Rigging;

// 检查已有装配，不在导入时重建骨骼。替换模型后引用仍可能有效，但父节点已经改变。
internal static class CharacterPrefabBindings
{
    private const string Pelvis = "root/pelvis";
    private const string Chest = Pelvis + "/spine_01/spine_02/spine_03/spine_04";
    internal const string Shoulders = Chest + "/spine_05";
    private const string LeftArm = Shoulders + "/clavicle_l/upperarm_l";
    private const string RightArm = Shoulders + "/clavicle_r/upperarm_r";

    // 当前 Generic 动画按相对 Animator 的路径驱动。受击区和布娃娃共享部位骨骼。
    private static readonly (string slot, string path, HitRegion region)[] Parts =
    {
        ("pelvis", Pelvis, HitRegion.Abdomen),
        ("chest", Chest, HitRegion.Chest),
        ("head", Shoulders + "/neck_01/neck_02/head", HitRegion.Head),
        ("leftUpperArm", LeftArm, HitRegion.LeftArm),
        ("leftForearm", LeftArm + "/lowerarm_l", HitRegion.LeftArm),
        ("rightUpperArm", RightArm, HitRegion.RightArm),
        ("rightForearm", RightArm + "/lowerarm_r", HitRegion.RightArm),
        ("leftThigh", Pelvis + "/thigh_l", HitRegion.LeftLeg),
        ("leftShin", Pelvis + "/thigh_l/calf_l", HitRegion.LeftLeg),
        ("rightThigh", Pelvis + "/thigh_r", HitRegion.RightLeg),
        ("rightShin", Pelvis + "/thigh_r/calf_r", HitRegion.RightLeg)
    };

    internal static (AnimatorController controller, CharacterAnimationSet settings) Check(ActorModel model)
    {
        using var data = new SerializedObject(model);
        var animator = data.FindProperty("modelAnimator").objectReferenceValue as Animator;
        var settings = data.FindProperty("gaitSettings").objectReferenceValue as CharacterAnimationSet;
        if (!animator || !animator.transform.IsChildOf(model.transform) ||
            !(animator.runtimeAnimatorController is AnimatorController controller))
            throw new InvalidOperationException("角色缺少本模型的 Animator 或动画控制器。");
        if (!settings) throw new InvalidOperationException("角色缺少步态标定资源。");
        if (model.GetComponentInChildren<Player>(true) || model.GetComponentInChildren<CharacterHealth>(true))
            throw new InvalidOperationException("表现不能包含角色逻辑或独立生命。");
        CheckRig(model, animator, data);
        // 肩颈可在抵肩时继续受击。枪托若误挂在这些骨骼下面，校正枪轴也消不掉平移。
        if (controller.layers.ElementAtOrDefault(HitReactionLayer.Index)?.name == HitReactionLayer.Name)
        {
            var bend = data.FindProperty("rigPose.torsoBend").objectReferenceValue as OverrideTransform;
            if (!bend || !bend.enabled || !bend.transform.IsChildOf(animator.transform) ||
                !bend.data.constrainedObject || bend.data.constrainedObject != animator.transform.Find(Pelvis + "/spine_01") ||
                bend.data.space != OverrideTransformData.Space.Pivot || bend.data.sourceObject || bend.data.positionWeight != 0f)
                throw new InvalidOperationException("局部受击应只在第一节脊柱上叠加 Pivot 旋转。");
            foreach (string path in HitMotionImporter.Paths)
            {
                var bone = animator.transform.Find(path);
                if (!bone || model.Mount.transform.IsChildOf(bone))
                    throw new InvalidOperationException($"检查局部受击骨骼 {path}，武器挂点不能随它转动。");
            }
        }
        CheckBody(model, animator.transform, data);
        BindAppearance(model, animator, data);
        return (controller, settings);
    }

    // 从嵌套实例取最近的外观变体。追到原始 FBX 会丢失展示参数和附属运动。
    private static void BindAppearance(ActorModel model, Animator animator, SerializedObject data)
    {
        bool asset = EditorUtility.IsPersistent(model);
        string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(animator);
        var source = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
        // 构建期间场景可能已经解除预制体关联，仍须检查保存的资源。
        var appearance = source ? source.GetComponent<CharacterAppearance>() : null;
        if (!asset && !source) appearance = model.Appearance;
        if (!animator.TryGetComponent<CharacterAppearance>(out _) || !appearance || !appearance.IsValid ||
            !EditorUtility.IsPersistent(appearance) || appearance.GetComponent<Animator>().runtimeAnimatorController ||
            appearance.GetComponentInChildren<RigBuilder>(true) || appearance.GetComponentInChildren<Collider>(true) ||
            appearance.GetComponentInChildren<Rigidbody>(true) || appearance.GetComponentInChildren<Player>(true) ||
            appearance.GetComponentInChildren<CharacterWeaponMount>(true))
            throw new InvalidOperationException($"无效的纯外观资源 {path}。请检查名称、展示参数及战斗组件。");
        if (model.Appearance == appearance) return;
        if (!asset) throw new InvalidOperationException("场景的战斗模型与外观资源不一致，请在角色预制体上更换外观。");
        data.FindProperty("appearance").objectReferenceValue = appearance;
        if (!data.ApplyModifiedPropertiesWithoutUndo()) return;
        PrefabUtility.SavePrefabAsset(model.gameObject, out bool saved);
        if (!saved) throw new InvalidOperationException("外观引用保存失败。");
    }

    private static void CheckRig(ActorModel model, Animator animator, SerializedObject data)
    {
        var root = animator.transform;
        if (!animator.GetComponent<FootSupportChannels>() || !animator.TryGetComponent<RigBuilder>(out var builder) ||
            builder.layers.Count != 4 || builder.layers.Any(l => !l.rig || !l.active || !l.rig.transform.IsChildOf(root)))
            throw new InvalidOperationException("检查 Animator 上的双脚支撑通道及四组战斗 Rig。");
        var foot = data.FindProperty("rigPose.grounding").objectReferenceValue as FootGroundingConstraint;
        if (!foot || !foot.data.ValidBones || foot.data.pelvis != root.Find(Pelvis))
            throw new InvalidOperationException("检查骨盆、双腿与鞋底标定，胶囊仅在运行时由角色绑定。");
        var mount = model.Mount;
        var shoulders = root.Find(Shoulders);
        if (!mount || !shoulders || !mount.transform.IsChildOf(shoulders) || !mount.HasHandTargets)
            throw new InvalidOperationException("检查胸部骨骼下的武器挂点和双手目标。");
        using var weapon = new SerializedObject(mount);
        var aim = weapon.FindProperty("aim").objectReferenceValue as WeaponAimConstraint;
        if (!aim || !aim.enabled || !aim.IsValid() || aim.data.mount != mount.transform || !aim.transform.IsChildOf(root))
            throw new InvalidOperationException("武器挂点的瞄准约束或枪轴无效。");
        CheckLimb(weapon.FindProperty("leftArm").objectReferenceValue as TwoBoneIKConstraint, LeftArm + "/lowerarm_l/hand_l");
        CheckLimb(weapon.FindProperty("rightArm").objectReferenceValue as TwoBoneIKConstraint, RightArm + "/lowerarm_r/hand_r");
        CheckLimb(foot.data.left.leg, Pelvis + "/thigh_l/calf_l/foot_l");
        CheckLimb(foot.data.right.leg, Pelvis + "/thigh_r/calf_r/foot_r");

        void CheckLimb(TwoBoneIKConstraint chain, string path)
        {
            if (!chain || !chain.IsValid() || !chain.transform.IsChildOf(root) || chain.data.tip != root.Find(path))
                throw new InvalidOperationException($"IK 骨骼或目标失效：{path}。");
        }
    }

    private static void CheckBody(ActorModel model, Transform root, SerializedObject data)
    {
        var hits = model.GetComponentsInChildren<CharacterHurtbox>(true);
        if (hits.Length != Parts.Length) throw new InvalidOperationException("检查角色受击区数量。");
        int hurtLayer = LayerMask.NameToLayer("CharacterHurtbox");
        int ragdollLayer = LayerMask.NameToLayer("CharacterRagdoll");
        foreach (var (slot, path, region) in Parts)
        {
            var bone = root.Find(path);
            var shape = data.FindProperty("ragdoll." + slot).objectReferenceValue as Collider;
            if (!bone || bone.GetComponent<Rigidbody>() || !shape || shape.transform.parent != bone ||
                shape.isTrigger || shape.gameObject.layer != ragdollLayer)
                throw new InvalidOperationException($"布娃娃 {slot} 应直接挂在 {path} 下，请检查碰撞体及层。");
            if (!hits.Any(h => h.transform.parent == bone && h.Region == region &&
                h.enabled && h.gameObject.activeSelf && h.gameObject.layer == hurtLayer &&
                h.TryGetComponent<Collider>(out var box) && box.enabled && box.isTrigger))
                throw new InvalidOperationException($"检查 {path} 下的受击区、部位和触发器配置。");
        }
    }
}
