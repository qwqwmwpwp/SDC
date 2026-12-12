using UnityEngine;

namespace RPG4.Combat
{
    // 在已确认的单发位置叠加枪焰、火星和烟雾，只在闪光或临时实例存活期间更新。
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ParticleSystem))]
    public sealed class MuzzleFlash : MonoBehaviour
    {
        [SerializeField] private ParticleSystem radialFlash;
        [SerializeField] private ParticleSystem mainFlame;
        [SerializeField] private ParticleSystem core;
        [SerializeField] private ParticleSystem sparks;
        [SerializeField, Min(0)] private int sparkCount = 5;
        [SerializeField] private ParticleSystem smoke;
        [SerializeField, Min(0)] private int smokeCount = 2;

        [SerializeField] private Light flashLight;
        [SerializeField, Min(0f)] private float lightDuration = 0.065f; // 秒

        private float peakIntensity;
        private float lightStart;
        private bool detached;

        // 保留预制体设定的亮度，待第一次射击再开始更新。
        private void Awake()
        {
            if (flashLight) peakIntensity = flashLight.intensity;
            enabled = false;
        }

        // 每发直接追加粒子，只有同步换装产生的独立副本需要等待所有粒子消散后回收。
        internal void EmitShot(bool detached)
        {
            this.detached = detached;
            radialFlash.Emit(1);
            mainFlame.Emit(1);
            core.Emit(1);
            if (sparkCount > 0) sparks.Emit(sparkCount);
            if (smokeCount > 0) smoke.Emit(smokeCount);

            lightStart = Time.time;
            if (flashLight && lightDuration > 0f)
            {
                flashLight.intensity = peakIntensity;
                flashLight.enabled = true;
            }
            enabled = detached || (flashLight && flashLight.enabled);
        }

        // 在射击当帧保持峰值，后续帧快速衰减，避免因低帧率跳过整次闪光。
        private void Update()
        {
            float elapsed = Time.time - lightStart;
            if (flashLight && elapsed < lightDuration)
            {
                float remaining = 1f - elapsed / lightDuration;
                flashLight.intensity = peakIntensity * remaining * remaining;
                return;
            }

            if (flashLight) flashLight.enabled = false;
            if (!detached) enabled = false;
            else if (!radialFlash.IsAlive(true)) Destroy(gameObject);
        }

        // 换装隐藏模型时立即关闭点光，并让可能随后克隆的副本读取原始峰值。
        private void OnDisable()
        {
            if (!flashLight) return;
            flashLight.enabled = false;
            flashLight.intensity = peakIntensity;
        }
    }
}
