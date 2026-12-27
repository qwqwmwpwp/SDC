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

        private WeaponAttachmentView activeAttachmentView;
        public ItemId BoundItemId { get; private set; }
        public Transform BaseMuzzle => muzzle;
        public Transform Muzzle => activeAttachmentView != null && activeAttachmentView.MuzzleOverride != null
            ? activeAttachmentView.MuzzleOverride : muzzle;
        public Transform SupportHandGrip => supportHandGrip;
        public Transform ShellEjectionPoint => shellEjectionPoint;
        public Transform MagazineSocket => magazineSocket;

        // 手持和预览都显式交付最新物品，装配视图负责复用同结构的模型。
        public void Bind(RuntimeItem item)
        {
            if (item == null || item.WeaponState == null)
                throw new System.ArgumentException("WeaponView 需要绑定带武器状态的运行时物品。", nameof(item));

            BoundItemId = item.ItemId;
            activeAttachmentView = null;
            try
            {
                if (!assemblyModelView) assemblyModelView = GetComponent<ItemAssemblyModelView>();
                if (!assemblyModelView) return;
                assemblyModelView.Bind(item);
                var attachment = item.Assembly.GetChild(ItemAssemblySlots.Muzzle);
                var model = attachment != null ? assemblyModelView.GetModel(attachment.ItemId) : null;
                if (model) activeAttachmentView = model.GetComponentInChildren<WeaponAttachmentView>(true);
            }
            catch (System.Exception exception)
            {
                Debug.LogException(exception, this);
            }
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

        public void Unbind()
        {
            BoundItemId = ItemId.None;
            if (muzzleFlash != null) muzzleFlash.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (shellEjectionEffect != null) shellEjectionEffect.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (shotAudioSource != null) shotAudioSource.Stop();
            if (assemblyModelView != null) assemblyModelView.Clear();
            activeAttachmentView = null;
        }
    }
}
