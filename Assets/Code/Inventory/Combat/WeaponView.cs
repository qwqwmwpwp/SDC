using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.Combat
{
    /// <summary>同步运行时物品的装配模型，并提供当前枪口和射击表现。</summary>
    [DisallowMultipleComponent]
    public sealed class WeaponView : MonoBehaviour
    {
        [Header("Weapon mount points")]
        [SerializeField] private Transform muzzle;
        [SerializeField] private Transform supportHandGrip;
        [SerializeField] private Transform shellEjectionPoint;
        [SerializeField] private Transform magazineSocket;

        [Header("Optional shot effects")]
        [SerializeField] private ParticleSystem muzzleFlash;
        [SerializeField] private ParticleSystem shellEjectionEffect;
        [SerializeField] private AudioSource shotAudioSource;
        [SerializeField] private AudioClip shotAudioClip;

        [Header("Installed item models")]
        [SerializeField] private ItemAssemblyModelView assemblyModelView;

        private RuntimeItem boundItem;
        private WeaponAttachmentView activeAttachmentView;
        public ItemId BoundItemId => boundItem?.ItemId ?? ItemId.None;
        public Transform BaseMuzzle => muzzle;
        public Transform Muzzle => activeAttachmentView != null && activeAttachmentView.MuzzleOverride != null
            ? activeAttachmentView.MuzzleOverride : muzzle;
        public Transform SupportHandGrip => supportHandGrip;
        public Transform ShellEjectionPoint => shellEjectionPoint;
        public Transform MagazineSocket => magazineSocket;

        /// <summary>切换此模型监听的物品，同时初始化该物品的装配外观。</summary>
        public void Bind(RuntimeItem item)
        {
            if (item == null || item.WeaponState == null)
                throw new System.ArgumentException("WeaponView 需要绑定带武器状态的运行时物品。", nameof(item));

            if (boundItem != null) boundItem.Changed -= OnItemChanged;
            if (assemblyModelView == null) assemblyModelView = GetComponent<ItemAssemblyModelView>();
            assemblyModelView?.Clear();
            activeAttachmentView = null;
            boundItem = item;
            boundItem.Changed += OnItemChanged;
            ApplyItemState(item);
        }

        /// <summary>仅结构身份变化时重建弹匣或配件模型。</summary>
        public void ApplyItemState(RuntimeItem item)
        {
            if (item == null || item.WeaponState == null) return;
            if (boundItem == null || boundItem.ItemId != item.ItemId)
            {
                Bind(item);
                return;
            }

            if (!object.ReferenceEquals(boundItem, item))
            {
                boundItem.Changed -= OnItemChanged;
                boundItem = item;
                boundItem.Changed += OnItemChanged;
            }

            try
            {
                ApplyItemStateModels(item);
            }
            catch (System.Exception exception)
            {
                Debug.LogException(exception, this);
            }
        }

        // 更新装配模型后定位当前可用的枪口配件标记。
        private void ApplyItemStateModels(RuntimeItem item)
        {
            if (assemblyModelView == null) assemblyModelView = GetComponent<ItemAssemblyModelView>();
            assemblyModelView?.Bind(item);
            RuntimeItem muzzleAttachment = item.Assembly.GetChild(ItemAssemblySlots.Muzzle);
            GameObject model = muzzleAttachment != null ? assemblyModelView?.GetModel(muzzleAttachment.ItemId) : null;
            activeAttachmentView = model != null ? model.GetComponentInChildren<WeaponAttachmentView>(true) : null;
        }

        // 在物品事务派发通知前固定本发使用的特效、枪声和抛壳位置。
        public WeaponShotEffects CaptureShotEffects()
        {
            Transform shellPoint = shellEjectionPoint;
            if (!shellPoint && shellEjectionEffect)
                shellPoint = shellEjectionEffect.transform;
            Pose shellPose = shellPoint ? new Pose(shellPoint.position, shellPoint.rotation) : default;
            return new WeaponShotEffects(muzzleFlash, shellEjectionEffect, shellPose, shotAudioSource, shotAudioClip);
        }

        // 停止旧武器的表现并解除其物品和装配监听。
        public void Unbind()
        {
            if (boundItem != null) boundItem.Changed -= OnItemChanged;
            boundItem = null;
            if (muzzleFlash != null) muzzleFlash.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (shellEjectionEffect != null) shellEjectionEffect.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (shotAudioSource != null) shotAudioSource.Stop();
            if (assemblyModelView != null) assemblyModelView.Clear();
            activeAttachmentView = null;
        }

        // 同步通知可能在卸装后仍调用旧订阅，此时忽略已经解除绑定的物品。
        private void OnItemChanged(RuntimeItem item)
        {
            if (ReferenceEquals(item, boundItem)) ApplyItemState(item);
        }

        // 销毁模型时解除其物品监听。
        private void OnDestroy()
        {
            if (boundItem != null) boundItem.Changed -= OnItemChanged;
        }
    }
}
