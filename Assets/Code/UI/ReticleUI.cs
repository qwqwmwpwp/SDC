using SDC.Events;
using UnityEngine;
using UnityEngine.UI;

// 本机镜头在帧末统一刷新。命中提示独立计时，松开瞄准或换枪不丢失已结算的回执。
[DisallowMultipleComponent, RequireComponent(typeof(Canvas), typeof(AudioSource))]
internal sealed class ReticleUI : MonoBehaviour
{
    [System.Serializable]
    private struct Cue
    {
        public Sprite sprite;
        public AudioClip sound;
        [Min(0.01f)] public float duration;
    }

    [SerializeField] private Image aim;
    [SerializeField] private Image blocked;
    [SerializeField] private Image marker;
    [SerializeField] private Cue hit, headshot, kill;
    [SerializeField, Min(1f)] private float startScale = 1.2f;
    [SerializeField, Min(0f)] private float shrinkTime = 0.05f;

    private Player player;
    private Canvas canvas;
    private AudioSource source;
    private EventSubscription confirmation;
    private double startedAt;
    private float duration;

    internal void Bind(Player owner)
    {
        enabled = false;
        player = owner;
        enabled = owner;
    }

    private void OnEnable()
    {
        canvas = GetComponent<Canvas>();
        source = GetComponent<AudioSource>();
        if (!player || !aim || !blocked || !marker)
        {
            if (player) Debug.LogError("准心缺少瞄准、受阻或命中图层。", this);
            enabled = false;
            return;
        }
        confirmation = EventBus.Global.Subscribe<ShotOutcome>(ShotFeedback.Channel, player, this, OnConfirmed);
    }

    private bool CanDisplay => player && player.isActiveAndEnabled && !player.IsDead && !player.Input.HasOpenWindow;

    private void OnConfirmed(ShotOutcome outcome)
    {
        if (!CanDisplay) return;
        var cue = outcome switch
        {
            ShotOutcome.Hit => hit,
            ShotOutcome.Headshot => headshot,
            ShotOutcome.Kill => kill,
            _ => default
        };
        if (!cue.sprite) return;
        marker.sprite = cue.sprite;
        startedAt = Time.unscaledTimeAsDouble;
        duration = cue.duration;
        if (cue.sound && source.isActiveAndEnabled) source.PlayOneShot(cue.sound);
    }

    internal void Refresh(bool aiming, bool obstructed)
    {
        if (!isActiveAndEnabled) return;
        if (!CanDisplay)
        {
            Hide();
            return;
        }

        float elapsed = (float)(Time.unscaledTimeAsDouble - startedAt);
        bool showingHit = duration > 0f && elapsed < duration;
        bool visible = aiming || obstructed || showingHit;
        if (canvas.enabled != visible) canvas.enabled = visible;
        if (!visible) return;

        aim.enabled = aiming && !obstructed;
        blocked.enabled = obstructed;
        marker.enabled = showingHit;
        if (!showingHit) return;

        // 先保持全亮并收拢，再以原尺寸淡出。复用同一图层，每次命中从头播放。
        float shrink = Mathf.Min(shrinkTime, duration);
        float scale = elapsed < shrink ? Mathf.Lerp(startScale, 1f, elapsed / shrink) : 1f;
        marker.rectTransform.localScale = Vector3.one * scale;
        marker.canvasRenderer.SetAlpha(1f - Mathf.InverseLerp(shrink, duration, elapsed));
    }

    private void Hide()
    {
        duration = 0f;
        if (canvas && canvas.enabled) canvas.enabled = false;
        if (source && source.isPlaying) source.Stop();
    }

    private void OnDisable()
    {
        confirmation.Dispose();
        Hide();
    }
}
