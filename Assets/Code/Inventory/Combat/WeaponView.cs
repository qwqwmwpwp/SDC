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

    // 保存事务前的武器表现资源，使已扣弹的射击可在原模型被同步隐藏后播放。
    public readonly struct WeaponShotEffects
    {
        private readonly ParticleSystem muzzleFlash;
        private readonly ParticleSystem shellEffect;
        private readonly Pose shellPose;
        private readonly AudioSource audioSource;
        private readonly AudioClip audioClip;
        private readonly float audioVolume;

        // 保存枪焰、抛壳效果和枪声音量，随后可用固定的世界位置播放。
        internal WeaponShotEffects(ParticleSystem muzzleFlash, ParticleSystem shellEffect, Pose shellPose,
            AudioSource audioSource, AudioClip audioClip)
        {
            this.muzzleFlash = muzzleFlash;
            this.shellEffect = shellEffect;
            this.shellPose = shellPose;
            this.audioSource = audioSource;
            this.audioClip = audioClip;
            audioVolume = audioSource ? audioSource.volume : 0f;
        }

        // 每次预测、主机本地开火或远端事件只播放一次，换装后的枪声仍来自原枪口。
        public void Play(Pose muzzle)
        {
            PlayParticle(muzzleFlash, muzzle);
            PlayParticle(shellEffect, shellPose);
            if (!audioClip || audioVolume <= 0f)
                return;
            if (audioSource && audioSource.isActiveAndEnabled)
                audioSource.PlayOneShot(audioClip);
            else
                AudioSource.PlayClipAtPoint(audioClip, muzzle.position, audioVolume);
        }

        // 正常射击复用模型粒子；同步换装时用临时粒子完成旧武器的这一次播放。
        private static void PlayParticle(ParticleSystem effect, Pose pose)
        {
            if (!effect)
                return;

            bool detached = !effect.gameObject.activeInHierarchy;
            if (detached)
            {
                Vector3 worldScale = effect.transform.lossyScale;
                effect = Object.Instantiate(effect, pose.position, pose.rotation);
                effect.transform.localScale = worldScale;
                effect.gameObject.SetActive(true);
            }
            else
                effect.transform.SetPositionAndRotation(pose.position, pose.rotation);

            // 分层枪焰自行管理各层的模拟空间与寿命，保留上一发尚未散去的烟雾。
            if (effect.TryGetComponent(out MuzzleFlash flash))
            {
                flash.EmitShot(detached);
                return;
            }

            ParticleSystem.MainModule main = effect.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            effect.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            effect.Play(true);
            if (detached)
                Object.Destroy(effect.gameObject, main.duration + main.startLifetime.constantMax);
        }
    }
}
