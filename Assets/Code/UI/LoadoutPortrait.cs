using System;
using System.Collections.Generic;
using RPG4.Backpack.Items;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// 展示台实例化纯外观和武器，保留模型原有的附属运动及其参数。
internal sealed class LoadoutPortrait : IDisposable
{
    private readonly GameObject stage;
    private readonly Camera camera;
    private readonly Transform orbit;
    private readonly Vector3 cameraHome, wristOffset;
    private readonly Quaternion orbitHome, weaponHome;
    private readonly CharacterAppearance appearance;
    private readonly Transform mount, left, right, chest;
    private readonly Arm leftArm, rightArm;
    private readonly bool canHoldWeapon;
    private Quaternion rest;
    private double nextFrame;
    private bool frameWeapon;
    private PlayableGraph animation;
    private WeaponGrips equipped, source;
    private WeaponHandPose.Binding leftFingers, rightFingers;
    internal RenderTexture Texture { get; }

    internal LoadoutPortrait(Scene scene, LoadoutPortraitStage prefab, CharacterAppearance appearance, AnimationClip idle, float aspect)
    {
        this.appearance = appearance;
        var rig = Object.Instantiate(prefab);
        stage = rig.gameObject;
        if (stage.scene != scene) SceneManager.MoveGameObjectToScene(stage, scene);
        camera = rig.portraitCamera;
        orbit = rig.orbit;
        orbitHome = orbit.localRotation;
        mount = rig.mount;
        left = rig.left;
        right = rig.right;
        // 先记录预制体基准，换枪时不使用上一把枪已校正过的握点和朝向。
        weaponHome = mount.rotation;
        wristOffset = mount.localPosition + Vector3.forward * appearance.WeaponForward;
        var anchor = rig.modelAnchor;
        var actor = Object.Instantiate(appearance.gameObject, anchor.position, anchor.rotation, anchor);
        Prepare(actor);
        // 关键骨骼缺失或重名时仍可展示待机，避免把枪误绑到同名的装饰骨上。
        var bones = new Dictionary<string, Transform>();
        foreach (var t in actor.GetComponentsInChildren<Transform>(true))
            if (!bones.TryAdd(t.name, t)) bones[t.name] = null;
        bones.TryGetValue("spine_05", out chest);
        leftArm = new Arm(bones, "_l");
        rightArm = new Arm(bones, "_r");
        canHoldWeapon = chest && leftArm.IsValid && rightArm.IsValid;
        if (!canHoldWeapon) Debug.LogError($"{appearance.DisplayName} 的胸部或双臂骨骼缺失或重名，已停用背包持枪展示。", appearance);
        var animator = actor.GetComponent<Animator>();
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animation = PlayableGraph.Create("整备待机");
        var loop = AnimationClipPlayable.Create(animation, idle);
        AnimationPlayableOutput.Create(animation, "角色", animator).SetSourcePlayable(loop);
        animation.Play();
        animation.Evaluate(0);

        // 按预制体的显示比例建立纹理，修改框宽时不会将角色横向拉伸。
        const int height = 1192;
        Texture = new RenderTexture(Mathf.RoundToInt(height * aspect), height, 24, RenderTextureFormat.ARGB32) { name = "背包人物" };
        Texture.Create();
        camera.orthographicSize = appearance.PortraitSize;
        camera.targetTexture = Texture;
        camera.aspect = (float)Texture.width / Texture.height;
        // 相机相对于外观的取景中心布置，旋转与基础偏移直接沿用预制体。
        cameraHome = camera.transform.localPosition + Vector3.up * appearance.PortraitCenterHeight;
        camera.transform.localPosition = cameraHome;
    }

    // 镜头和灯环绕展示台，人物、武器握点与发辫物理的世界坐标不随拖动改变。
    internal void Rotate(float degrees)
    {
        orbit.Rotate(Vector3.up, degrees);
        frameWeapon = true;
        nextFrame = 0;
    }

    private void Prepare(GameObject model)
    {
        int layer = stage.layer;
        foreach (var t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            renderer.shadowCastingMode = ShadowCastingMode.Off;
    }

    internal void Equip(WeaponGrips prefab, RuntimeItem item)
    {
        frameWeapon = true;
        nextFrame = 0;
        if (source == prefab && equipped)
        {
            if (equipped.ShotView && item?.WeaponState != null) equipped.ShotView.Bind(item);
            return;
        }
        if (equipped)
        {
            equipped.gameObject.SetActive(false);
            Object.Destroy(equipped.gameObject);
        }
        source = prefab;
        equipped = null;
        camera.orthographicSize = appearance.PortraitSize;
        camera.transform.localPosition = cameraHome;
        leftFingers = rightFingers = default;
        if (!canHoldWeapon || !prefab || !prefab.HasBothGrips()) return;
        equipped = Object.Instantiate(prefab, mount, false);
        equipped.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        Prepare(equipped.gameObject);
        equipped.Bind(mount);
        var axis = equipped.AimAxis;
        var correction = axis ? Quaternion.Inverse(axis.rotation) * mount.rotation : Quaternion.identity;
        rest = weaponHome * correction;
        equipped.ApplyTargets(left, right, null);
        if (equipped.ShotView && item?.WeaponState != null) equipped.ShotView.Bind(item);
        if (equipped.HandPose)
        {
            leftFingers = new WeaponHandPose.Binding(equipped.HandPose, leftArm.wrist, true);
            rightFingers = new WeaponHandPose.Binding(equipped.HandPose, rightArm.wrist, false);
        }
    }

    // 从待机动画取肩、胸的呼吸运动。枪随上身，左右腕分别受真实握点约束。
    internal void Pose()
    {
        // 预览独立限帧；隐藏时停用整个展示台，保留纹理供下一次开窗复用。
        double now = Time.unscaledTimeAsDouble;
        camera.enabled = now >= nextFrame;
        if (camera.enabled) nextFrame = now + 1.0 / 30 - .001;
        if (!equipped)
        {
            if (frameWeapon) FramePreview(0);
            frameWeapon = false;
            return;
        }
        Vector3 shoulder = (leftArm.Shoulder + rightArm.Shoulder) * .5f;
        mount.rotation = rest;
        var center = Vector3.Lerp(chest.position, shoulder, .7f);
        var anchor = center + wristOffset;
        mount.position += anchor - right.position;
        // 转动或换装后按实际枪口留出余量，保持脚底靠近阴影。待机呼吸不重复调整镜头。
        if (frameWeapon)
        {
            frameWeapon = false;
            var muzzle = equipped.ShotView ? equipped.ShotView.Muzzle : null;
            float reach = muzzle ? Mathf.Abs(camera.transform.InverseTransformPoint(muzzle.position).x) : 0;
            FramePreview(reach);
        }
        leftArm.Reach(left, -1);
        rightArm.Reach(right, 1);
        leftFingers.Apply(1);
        rightFingers.Apply(1);
    }

    // 按侧身角度增加外观留白，同时保证枪口入画。镜头沿脚底方向补偿缩放。
    private void FramePreview(float muzzleReach)
    {
        float portraitSize = appearance.PortraitSize;
        float margin = appearance.SideMargin * Mathf.Abs(orbit.forward.x);
        camera.orthographicSize = Mathf.Max(portraitSize + margin, (muzzleReach + .065f) / camera.aspect);
        camera.transform.localPosition = cameraHome + Vector3.up * ((camera.orthographicSize - portraitSize) * .82f);
    }

    // 展示模型没有战斗 RigBuilder。按同一套握点求两段骨骼旋转，保留骨长并让肘朝外下方。
    private readonly struct Arm
    {
        private readonly Transform upper, lower;
        internal readonly Transform wrist;
        internal bool IsValid => upper && lower && wrist;
        internal Vector3 Shoulder => upper.position;
        internal Arm(Dictionary<string, Transform> bones, string suffix)
        {
            bones.TryGetValue("upperarm" + suffix, out upper);
            bones.TryGetValue("lowerarm" + suffix, out lower);
            bones.TryGetValue("hand" + suffix, out wrist);
        }

        internal void Reach(Transform target, int side)
        {
            Vector3 delta = target.position - upper.position;
            float a = Vector3.Distance(upper.position, lower.position);
            float b = Vector3.Distance(lower.position, wrist.position);
            float d = Mathf.Clamp(delta.magnitude, Mathf.Abs(a - b) + .0001f, a + b - .0001f);
            Vector3 dir = delta.normalized;
            Vector3 bend = Vector3.ProjectOnPlane(new Vector3(.55f * side, -1, -.32f), dir).normalized;
            float along = (a * a - b * b + d * d) / (2 * d);
            Vector3 elbow = dir * along + bend * Mathf.Sqrt(Mathf.Max(0, a * a - along * along));
            upper.rotation = Quaternion.FromToRotation(lower.position - upper.position, elbow) * upper.rotation;
            lower.rotation = Quaternion.FromToRotation(wrist.position - lower.position, target.position - lower.position) * lower.rotation;
            wrist.rotation = target.rotation;
        }
    }

    internal void Show(bool visible)
    {
        if (!stage) return;
        if (!visible)
        {
            animation.Stop();
            if (equipped && equipped.ShotView) equipped.ShotView.Unbind();
        }
        nextFrame = 0;
        stage.SetActive(visible);
        if (visible)
        {
            orbit.localRotation = orbitHome;
            animation.Play();
        }
    }

    public void Dispose()
    {
        if (stage && stage.activeSelf) Show(false);
        if (animation.IsValid()) animation.Destroy();
        if (camera) camera.targetTexture = null;
        if (stage) Object.Destroy(stage);
        if (Texture) { Texture.Release(); Object.Destroy(Texture); }
    }
}
