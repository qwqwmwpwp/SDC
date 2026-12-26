using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 房间变化只刷新当前页的展示，不影响焦点或重新绑定按钮。
[DisallowMultipleComponent]
internal sealed class RoomView : MonoBehaviour
{
    [Serializable]
    private struct Row
    {
        public Image bar;
        public TMP_Text player, model, role, status;
        public LobbyButton kick;
    }

    [SerializeField] private Row[] rows;
    [SerializeField] private Sprite selectedRow;
    [SerializeField] private TMP_Text roomInfo, policy, prompt;
    [SerializeField] private LobbyButton settings, equipment, ready, disband, leave, confirm, back;
    [SerializeField] private GameObject pagination;
    [SerializeField] private LobbyButton previous, next;
    private MatchSession session;
    private LobbyAssets assets;
    private Guid roomId;
    private int page;

    internal void Show(MatchSession session, LobbyAssets assets, Action configure, Action prepare,
        Action onReady, Action onLeave, Action<RoomMember> kick)
    {
        this.session = session;
        this.assets = assets;
        if (roomId != session.Room.Id) page = 0;
        roomId = session.Room.Id;
        bool host = session.Server != null;
        settings.gameObject.SetActive(host);
        disband.gameObject.SetActive(host);
        leave.gameObject.SetActive(!host);
        settings.Click = configure;
        equipment.Click = prepare;
        ready.Click = confirm.Click = onReady;
        disband.Click = leave.Click = back.Click = onLeave;
        previous.Click = () => Turn(-1);
        next.Click = () => Turn(1);
        for (int i = 0; i < rows.Length; i++)
        {
            int line = i;
            // 确认框拿到点击当时的成员快照，名单重排也不会移出别的玩家。
            rows[i].kick.Click = host ? () => kick(session.Room.Members[page * rows.Length + line]) : null;
        }
        Refresh();
    }

    private void OnDisable()
    {
        settings.Click = equipment.Click = ready.Click = disband.Click = leave.Click = null;
        confirm.Click = back.Click = previous.Click = next.Click = null;
        foreach (var row in rows) row.kick.Click = null;
    }

    internal void Refresh()
    {
        var room = session.Room;
        bool waiting = session.Server is { CanLaunch: false };
        string action = session.Server != null ? (waiting ? "等待准备" : "开始游戏")
            : room.Running ? "进入对局" : room.Prepared ? "取消准备" : "准备";
        ready.SetPrimary(!waiting);
        ready.SetText(action);
        prompt.text = action;
        roomInfo.text = $"{session.Map}     /     {MatchPanel.ModeName(room.Mode)}     /     {room.Members.Length} / {room.Limit} 人";
        policy.text = $"UDP {session.Port}   ·   角色视距 {room.ViewDistance} m   ·   " +
            (room.AllowLate ? "允许中途加入" : "开局后仅限重连");
        Turn(0);
    }

    internal void Turn(int step)
    {
        var room = session.Room;
        int pages = Mathf.Max(1, (room.Members.Length + rows.Length - 1) / rows.Length);
        page = (Mathf.Min(page, pages - 1) + pages + step) % pages;
        pagination.SetActive(pages > 1);
        for (int i = 0; i < rows.Length; i++)
        {
            int index = page * rows.Length + i;
            var row = rows[i];
            bool visible = index < room.Members.Length;
            row.bar.gameObject.SetActive(visible);
            if (!visible) continue;
            var member = room.Members[index];
            bool own = room.Self == member.Id;
            row.bar.overrideSprite = own ? selectedRow : null;
            row.kick.gameObject.SetActive(session.Server != null && !own);
            row.player.text = own ? member.Name + "   · 我" : member.Name;
            row.model.text = assets.ModelName(member.Model);
            row.role.text = index == 0 ? "房主" : "玩家";
            row.status.text = member.Status switch
            {
                MemberStatus.Ready => "已准备",
                MemberStatus.Loading => "载入中",
                MemberStatus.Playing => "游戏中",
                MemberStatus.Settled => "已结算",
                MemberStatus.Watching => "观战中",
                _ => "未准备"
            };
            row.status.color = member.Status is MemberStatus.Waiting or MemberStatus.Settled
                ? LobbyCanvas.Muted : LobbyCanvas.Gold;
        }
    }
}
