using System;
using System.Collections.Generic;
using RPG4.LoadoutTemplate;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// 整备窗口的全屏子层。只有“应用改装”能够从草稿写回真实库存。
internal sealed class GunsmithView : MonoBehaviour
{
    [SerializeField] private RawImage viewport;
    [SerializeField] private GunsmithOrbit orbit;
    [SerializeField] private GunsmithStats stats;
    [SerializeField] private GunsmithSlots slots;
    [SerializeField] private GunsmithDialog dialog;
    [SerializeField] private GunsmithPlacement placement;
    [SerializeField] private TMP_InputField presetName;
    [SerializeField] private TMP_Text subtitle, status;
    [SerializeField] private GunsmithButton newPreset, openPreset, saveAs, switchGun, reset;
    [SerializeField] private GunsmithButton save, quickApply, apply, back;

    private LocalProfile profile;
    private GunsmithStage stage;
    private GunsmithSession session;
    private InventoryEntry displayed;
    private Action close;
    private Action<string> notify;
    private RectTransform canvas, layer;
    private bool comparing;
    private int editingFrame = -1;
    private bool Modal => dialog.Visible || placement.Visible;

    internal void Open(LocalProfile owner, string id, Action exit, Action<string> showMessage)
    {
        profile = owner;
        close = exit;
        notify = showMessage;
        canvas = (RectTransform)GetComponentInParent<Canvas>().rootCanvas.transform;
        layer = (RectTransform)transform;
        layer.sizeDelta = canvas.rect.size;
        presetName.onEndEdit.AddListener(_ => editingFrame = Time.frameCount);
        orbit.Dismiss = slots.ClosePopup;
        back.Click = Back;
        reset.Click = ResetDraft;
        switchGun.Click = ChooseGun;
        newPreset.Click = () => ReplaceDraft(() =>
        {
            presetName.text = "";
            Load(Array.Empty<GunsmithPart>());
        });
        openPreset.Click = OpenPreset;
        saveAs.Click = () => SavePreset(true);
        save.Click = () => SavePreset(false);
        apply.Click = quickApply.Click = Apply;
        foreach (var gun in GunsmithSession.Weapons(owner.Role, owner.Pages))
        {
            if (id != null && gun.Item.Id != id) continue;
            Select(gun.Item);
            return;
        }
        close();
        notify(id == null ? "随身和仓库中没有枪械。" : "枪械位置已改变，请重新选择。");
    }

    private void Select(InventoryEntry gun)
    {
        var next = new GunsmithSession(profile.Role, profile.Pages, gun.RuntimeItem.ItemId);
        var preview = new GunsmithStage(viewport, next.Original);
        stage?.Dispose();
        stage = orbit.Stage = preview;
        session = next;
        presetName.text = "";
        stats.Bind(profile.Role.ManifestCatalog, gun);
        slots.Bind(session, Present, RefreshDraft, notify);
        RefreshDraft();
    }

    private void RefreshDraft()
    {
        slots.Redraw();
        Present(session.Draft);
        string info = "";
        if (session.IsDirty)
        {
            // 只在点选后预检搬移和退件。悬停仅重算显示树，不扫描容器空位。
            if (!session.TryApply(out var error, preview: true)) info = error;
            else info = string.IsNullOrEmpty(session.ReturnSummary) ? "试装中　·　尚未应用" : session.ReturnSummary;
        }
        status.text = info;
    }

    private void Present(InventoryEntry entry)
    {
        // 关闭候选和刷新草稿可能指向同一快照。按住或松开 Tab 仍由 Tick 直接切换。
        if (comparing || displayed == entry) return;
        Show(entry);
    }

    private void Show(InventoryEntry entry)
    {
        stage.Show(entry.RuntimeItem);
        stats.Show(entry);
        displayed = entry;
        subtitle.text = entry.Definition.DisplayName + "　·　" + (comparing ? "原枪" : session.Source);
    }

    private void LateUpdate()
    {
        if (stage == null) return;
        if (layer.sizeDelta != canvas.rect.size) layer.sizeDelta = canvas.rect.size;
        try
        {
            bool redrawn = stage.Refresh();
            if (!comparing && (redrawn || slots.LayoutDirty))
                slots.Project(stage, viewport.rectTransform.rect);
        }
        catch (Exception error)
        {
            Debug.LogException(error, this);
            close();
            notify("无法显示武器模型，未应用的改动已取消。");
        }
    }

    internal void Tick()
    {
        var keys = Keyboard.current;
        bool editing = presetName.isFocused || editingFrame == Time.frameCount;
        bool compare = !editing && !Modal && keys?.tabKey.isPressed == true;
        if (compare != comparing)
        {
            comparing = compare;
            // 隐藏候选时 EventSystem 不保证补发退出事件，松开后始终回到已点选的草稿。
            Show(compare ? session.Original : session.Draft);
            slots.SetVisible(!compare);
        }
        if (keys == null || editing || comparing) return;
        if (keys.escapeKey.wasPressedThisFrame) Back();
        else if (!Modal && !slots.HasPopup && (keys.enterKey.wasPressedThisFrame || keys.numpadEnterKey.wasPressedThisFrame))
            Apply();
    }

    private void Back()
    {
        if (dialog.Visible) { dialog.Hide(); return; }
        if (placement.Visible) { placement.Hide(); return; }
        if (slots.HasPopup) { slots.ClosePopup(); return; }
        ReplaceDraft(close);
    }

    private void ReplaceDraft(Action action)
    {
        if (comparing) return;
        slots.ClosePopup();
        if (!session.IsDirty) action();
        else dialog.Ask("放弃本次试装？", "尚未应用的改动会被放弃，已保存的预设不受影响。", "放弃试装", action);
    }

    private void ResetDraft()
    {
        if (comparing) return;
        slots.ClosePopup();
        session.Reset();
        RefreshDraft();
    }

    private void Apply()
    {
        if (Modal || comparing) return;
        slots.ClosePopup();
        if (!session.IsDirty) { notify("当前装配与原枪一致。"); return; }
        Commit(null);
    }

    private void Commit(Vector2Int? destination)
    {
        if (!session.TryApply(out var error, relocate: destination.HasValue, preferredOrigin: destination))
        {
            if (!destination.HasValue && session.NeedsRelocation)
                placement.Open(session, point => Commit(point));
            else notify(error);
            return;
        }
        close();
        notify("已应用改装");
    }

    private void ChooseGun()
    {
        if (comparing) return;
        slots.ClosePopup();
        var weapons = new List<GunsmithChoice>(GunsmithSession.Weapons(profile.Role, profile.Pages));
        var labels = new List<string>();
        foreach (var gun in weapons)
        {
            var item = gun.Item;
            var mag = item.RuntimeItem.WeaponState.Magazine?.MagazineState;
            string rounds = mag == null ? "无弹匣" : $"{mag.RoundCount}/{mag.Capacity}";
            labels.Add($"{item.Definition.DisplayName}　·　{gun.Source}　·　{rounds}");
        }
        dialog.List("选择武器", labels, i =>
        {
            var item = weapons[i].Item;
            if (item.Id == session.Original.Id) return;
            ReplaceDraft(() =>
            {
                try { Select(item); }
                catch (InvalidOperationException e) { notify(e.Message); }
            });
        });
    }

    private void OpenPreset()
    {
        if (comparing) return;
        slots.ClosePopup();
        var choices = new List<LocalProfile.WeaponPreset>();
        var labels = new List<string>();
        foreach (var preset in profile.Presets)
        {
            if (preset?.weapon != session.Original.DefinitionId || preset.parts == null) continue;
            choices.Add(preset);
            labels.Add($"{preset.name}　·　{preset.parts.Length} 件");
        }
        if (choices.Count == 0) { notify("这款枪还没有预设。"); return; }
        dialog.List("打开预设　·　" + session.Original.Definition.DisplayName, labels,
            i => ReplaceDraft(() =>
            {
                if (Load(choices[i].parts)) presetName.text = choices[i].name;
            }));
    }

    private bool Load(GunsmithPart[] parts)
    {
        if (!session.TryLoad(parts, out var error)) { notify(error); return false; }
        RefreshDraft();
        return true;
    }

    private void SavePreset(bool asNew)
    {
        if (comparing) return;
        slots.ClosePopup();
        var name = presetName.text.Trim();
        var type = session.Original.DefinitionId;
        if (!LocalProfile.ValidName(name)) { Rename("请先输入预设名称，最多 16 字。"); return; }
        foreach (var preset in profile.Presets)
            if (preset?.weapon == type && preset.name == name)
            {
                if (asNew) Rename("名称已使用，请为副本输入新名称。");
                else dialog.Ask("覆盖预设？", "将覆盖「" + name + "」。", "确认覆盖", Write);
                return;
            }
        Write();

        void Write()
        {
            notify(profile.SavePreset(new LocalProfile.WeaponPreset
                { weapon = type, name = name, parts = session.Export() }));
        }
        void Rename(string message)
        {
            notify(message);
            presetName.Select();
            presetName.ActivateInputField();
        }
    }

    private void OnDisable()
    {
        if (EventSystem.current && EventSystem.current.currentSelectedGameObject == presetName.gameObject)
            EventSystem.current.SetSelectedGameObject(null);
        orbit.Stage = null;
        stage?.Dispose();
        stage = null;
    }
}
