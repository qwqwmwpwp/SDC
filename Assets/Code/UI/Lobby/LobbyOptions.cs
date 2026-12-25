using System;
using TMPro;
using UnityEngine;

internal sealed class LobbyOptions : MonoBehaviour
{
    [SerializeField] private TMP_InputField nickname;
    [SerializeField] private LobbySelector quality, displayMode, volume, sensitivity;
    [SerializeField] private LobbyFormActions actions;

    internal Action Show(MatchSession session, LobbyCanvas ui, Action back)
    {
        // 每次从档案重新读取，只在确认时提交本次编辑。
        var profile = session.Profile;
        nickname.SetTextWithoutNotify(profile.Name);
        int level = profile.Quality;
        int loudness = Mathf.RoundToInt(profile.Volume * 10);
        int speed = Mathf.RoundToInt(profile.Sensitivity * 10);
        bool fullscreen = Screen.fullScreen;
        var choices = QualitySettings.names;
        quality.Bind(() => choices[level], d => level = (level + choices.Length + d) % choices.Length);
        displayMode.Bind(() => fullscreen ? "全屏" : "窗口", _ => fullscreen = !fullscreen);
        volume.Bind(() => loudness * 10 + "%", d => loudness = Mathf.Clamp(loudness + d, 0, 10));
        sensitivity.Bind(() => $"{speed * .1f:0.0} ×", d => speed = Mathf.Clamp(speed + d, 2, 30));

        return actions.Bind(() =>
        {
            string value = nickname.text.Trim();
            if (!LocalProfile.ValidName(value)) { ui.Notify("请填写 1 到 16 个字符的昵称"); return; }
            profile.Configure(value, level, loudness * .1f, speed * .1f);
            if (fullscreen != Screen.fullScreen) Screen.fullScreen = fullscreen;
            back();
        }, back);
    }

    private void OnDisable()
    {
        quality.Clear();
        displayMode.Clear();
        volume.Clear();
        sensitivity.Clear();
        actions.Clear();
    }
}

// 游戏和房间设置共用一组左右箭头。联动刷新与手动切换读取同一份待提交值。
[Serializable]
internal sealed class LobbySelector
{
    [SerializeField] private LobbyButton previous, next;
    [SerializeField] private TMP_Text label;

    internal Action Bind(Func<string> value, Action<int> change)
    {
        void Refresh() => label.text = value();
        void Step(int delta) { change(delta); Refresh(); }
        previous.Click = () => Step(-1);
        next.Click = () => Step(1);
        Refresh();
        return Refresh;
    }

    internal void Clear() => previous.Click = next.Click = null;
}

[Serializable]
internal sealed class LobbyFormActions
{
    [SerializeField] private LobbyButton apply, cancel, enterKey, escapeKey;
    [SerializeField] private TMP_Text prompt;

    internal Action Bind(Action submit, Action back, string caption = null)
    {
        if (caption != null)
        {
            apply.SetText(caption);
            prompt.text = caption;
        }
        apply.Click = enterKey.Click = submit;
        cancel.Click = escapeKey.Click = back;
        return submit;
    }

    internal void Clear() => apply.Click = cancel.Click = enterKey.Click = escapeKey.Click = null;
}
