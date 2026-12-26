using System;
using UnityEngine;
using UnityEngine.InputSystem;

// 常驻大厅负责个人档案和结果页。个人结束可以早于地图卸载，不结束整个会话。
public sealed partial class MatchSession
{
    private Guid roundId;
    private uint localId;
    private RaidResult result;
    private bool canWatch, watching, closedByHost, restored;
    internal bool HasResult => result.Outcome != RaidOutcome.None;
    internal bool CanWatch => canWatch && battle && online != null && !returning;
    internal bool CanReturn => !returning && (online?.IsServer == false || !battle && online == null);
    internal string ResultTitle => result.Outcome switch
    {
        RaidOutcome.Extracted => "撤离成功",
        RaidOutcome.Dead => "战斗阵亡",
        RaidOutcome.Timeout => "撤离超时",
        _ => "放弃行动"
    };

    internal string ResultDetail
    {
        get
        {
            string cargo = result.Outcome == RaidOutcome.Extracted
                ? "已带出全部随身装备与物资" : "仅保留保险箱及箱内物品";
            if (!restored) cargo = "战果未写回，已执行异常恢复";
            string action = online?.IsServer == true ? "    ·    房主正在托管" :
                online != null ? "    ·    Esc 离房" : "";
            return $"{MatchCatalog.MapName(resultMap)}    /    {result.Elapsed / 60:00}:{result.Elapsed % 60:00}    ·    {cargo}{action}";
        }
    }
    private string resultMap;

    internal void CycleMap()
    {
        var maps = MatchCatalog.Maps;
        defaultMap = maps[(Array.FindIndex(maps, m => m.Scene == defaultMap) + 1) % maps.Length].Scene;
    }

    private void ConnectRaid()
    {
        online.StatusReceived += ShowStatus;
        online.ResultReceived += CompleteLocal;
        online.RoundClosed += () => closedByHost = true;
    }

    private void BindRaid()
    {
        roundId = online?.Room.Id ?? Guid.NewGuid();
        localId = online?.Room.Self ?? 1;
        battle.battleUI.StartRaid(battle);
        // 客机没有 BattleWorld，但也需要战场物理与动作提交后的运动采样。
        if (online != null) battle.FramePublished += online.Sample;
        if (battle.World == null) return;
        var rules = battle.World.Round;
        rules.Configure(roundId);
        rules.Settled += Deliver;
        if (online != null) rules.RosterChanged += () => Server.SyncRoom();
        rules.Status += (id, status) =>
        {
            if (id == localId) ShowStatus(status);
            else online?.PublishRaid(id, status);
        };
        rules.Excluded += (id, data) =>
        {
            if (id == localId) Profile.ExcludeRaid(roundId, id, data);
            else online?.SendExclusion(id, data);
        };
    }

    // 战局已封存结果。原连接释放失败不能阻止接收本人战果，补发仍读取同一份记录。
    private void Deliver(RaidParticipant member)
    {
        try { online?.FinishActor(member.Id); }
        catch (Exception error) { Debug.LogException(error, this); }
        if (member.Id == localId)
        {
            if (online != null) battle.World.Round.SetViewer(localId, true);
            CompleteLocal(member.Result);
        }
        else online?.SendResult(member.Id);
    }

    // 客机可能在重连大厅直接收到结果，此时不创建地图或本人副本。
    private void CompleteLocal(RaidResult value)
    {
        if (HasResult) return;
        restored = Profile.ApplyRaid(value.Round, value.Actor, value.Kit);
        if (!restored && !Profile.RaidPending) return;
        resultMap = MapScene;
        result = value;
        result.Kit = null;
        if (restored)
        {
            try
            {
                if (online?.IsServer == false) online.ConfirmResult(value.Actor);
                else battle.World.Round.Confirm(value.Actor);
            }
            catch (Exception error) { Debug.LogException(error, this); }
        }
        else Profile.AbortRaid();

        if (battle)
        {
            battle.Client?.Close();
            battle.battleUI.HideRaid();
        }
        lobbyCamera.SetActive(true);
        panel.Report();
        if (!restored || Profile.Notice != null) Notify(Profile.Notice ?? "结算异常，已保留原整备。");
    }

    private void ShowStatus(RaidStatus status)
    {
        if (!battle) return;
        if (!HasResult)
        {
            battle.battleUI.UpdateRaid(status);
            return;
        }

        if (canWatch != status.CanWatch)
        {
            canWatch = status.CanWatch;
            panel.RefreshReport();
        }
        if (!watching) return;
        if (!canWatch) { StopWatch(); return; }
        if (status.Watching == 0) return;
        // 等服务端批准后才隐藏结算页。等待期间若已进入整备，不夺走整备页的输入。
        if (panel.Visible && !panel.EnterObservation())
        {
            watching = false;
            SendAction(RaidAction.StopWatching);
            return;
        }
        if (lobbyCamera.activeSelf) lobbyCamera.SetActive(false);
        battle.Client.Watch(status.Watching);
        battle.battleUI.UpdateRaid(status);
    }

    internal void Watch()
    {
        if (!CanWatch) return;
        watching = true;
        SendAction(RaidAction.WatchNext);
    }

    private void StopWatch()
    {
        watching = false;
        SendAction(RaidAction.StopWatching);
        if (battle)
        {
            battle.Client.Close();
            battle.battleUI.HideRaid();
        }
        lobbyCamera.SetActive(true);
        panel.Report();
    }

    internal void SendAction(RaidAction action)
    {
        if (online?.IsServer == false) online.RequestRaid(action);
        else if (battle) battle.World?.Round.Request(localId, action);
    }

    // 观战只提供切人和返回操作。菜单或背包占用输入时不能误付凭证。
    private void RaidInput()
    {
        var keys = Keyboard.current;
        if (!battle || panel.Visible || keys == null) return;
        if (watching)
        {
            if (keys.tabKey.wasPressedThisFrame) SendAction(RaidAction.WatchNext);
        }
        else if (!HasResult && Local && !Local.Input.HasOpenWindow && keys.fKey.wasPressedThisFrame)
            SendAction(RaidAction.SubmitPass);
    }

    internal bool EndObservation()
    {
        if (!watching) return false;
        StopWatch();
        return true;
    }

    // 正常关房须等结果消息离开发送队列。保留正在查看的结算页或整备草稿。
    private bool EndRoundIfReady()
    {
        if (!closedByHost)
        {
            if (!battle || battle.World?.Round.Finished != true) return false;
            if (online != null && !online.CanClose) return false;
        }
        Exit(null);
        return true;
    }

    internal void DismissResult()
    {
        if (!CanReturn) return;
        result = default;
        if (online != null) Exit(null);
        else panel.Home();
    }
}
