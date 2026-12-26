using System;
using System.Text;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

// HUD 只外推显示读数。所有资格、批次和结果都来自本机权威战场或主机消息。
[Serializable]
internal sealed class RaidHud
{
    [SerializeField] private GameObject root, action;
    [SerializeField] private TMP_Text clock, routes, hint, marker;
    private readonly StringBuilder directions = new();
    private Battlefield map;
    private RaidStatus status;
    private double received, redraw;
    private bool visible;
    private TMP_Text[] labels;

    internal bool Configured => root && action && clock && routes && hint && marker;

    internal void Bind(Battlefield field)
    {
        map = field;
        marker.gameObject.SetActive(false);
        labels = new TMP_Text[map.exits.Length + map.loot.Length];
        for (int i = 0; i < labels.Length; i++)
        {
            bool extraction = i < map.exits.Length;
            string title = extraction ? map.exits[i].label : map.loot[i - map.exits.Length].label;
            labels[i] = Object.Instantiate(marker, marker.transform.parent, false);
            labels[i].text = extraction ? $"<mark=#0B213DE6>  <color=#71F4CB>撤离</color>  {title}  </mark>"
                : $"<mark=#101C2BDF>  <color=#FFC26C>物资</color>  {title}  </mark>";
        }
        Hide();
    }

    internal void Hide()
    {
        visible = false;
        Toggle(false);
    }

    private void Toggle(bool show)
    {
        if (root.activeSelf != show) root.SetActive(show);
        if (show) return;
        action.SetActive(false);
        if (labels != null)
            foreach (var label in labels)
                if (label && label.gameObject.activeSelf) label.gameObject.SetActive(false);
    }

    internal void Receive(RaidStatus update)
    {
        status = update;
        received = Time.timeAsDouble;
        redraw = 0;
        visible = true;
    }

    private ExitStatus Route(int i) => status.Exits != null && (uint)i < (uint)status.Exits.Length
        ? status.Exits[i] : new ExitStatus { Phase = ExitPhase.Ended };

    private bool OwnBatch(int index) => status.Point == index &&
        status.Place is ExitPlace.Extracting or ExitPlace.Standby or ExitPlace.LastStandby;

    private string RouteText(int index, float dt)
    {
        var state = Route(index);
        if (OwnBatch(index)) return status.Place == ExitPlace.Extracting ? "撤离中" : "候补";
        return state.Phase switch
        {
            ExitPhase.Ended => "已关闭",
            ExitPhase.Waiting => $"{Seconds(state.OpensIn, dt)}秒后",
            ExitPhase.Full => "满员候补",
            ExitPhase.PublicPass => "公共凭证",
            _ => state.Pass == PassPolicy.Personal ? "个人凭证" : state.Capacity > 0 ? "限额" : "常规"
        };
    }

    private static int Seconds(float remaining, float dt) => Mathf.Max(0, Mathf.CeilToInt(remaining - dt));

    // 班次是否有效只由主机计算。本批已入队者优先显示本人状态，不被下一班截止提示覆盖。
    private string Prompt(float dt)
    {
        var state = Route(status.Point);
        string name = $"<color=#FFB654>{map.exits[status.Point].label}</color>";
        if (!OwnBatch(status.Point))
        {
            if (state.Phase == ExitPhase.Ended) return name + "    本局无后续班次，请更换撤离点";
            if (state.Phase == ExitPhase.Waiting)
                return $"{name}    等待开放  ·  {Seconds(state.OpensIn, dt)} 秒";
        }
        string left = state.Capacity <= 0 ? "" : $"    余位 {state.Slots}/{state.Capacity}   候补 {state.Waiting}";
        string message = status.Place switch
        {
            ExitPlace.Extracting => $"正在撤离  ·  离开中断   <color=#71F4CB>{Mathf.Max(0, status.Countdown - dt):0.0}s</color>",
            ExitPlace.NeedPass => "需要个人撤离凭证",
            ExitPlace.CanPay => "[F] 提交公共凭证  ·  按入区顺序分配名额",
            ExitPlace.LastStandby => $"末班候补  ·  前方 {status.Ahead} 人",
            ExitPlace.Standby => $"正在候补  ·  前方 {status.Ahead} 人",
            _ => "等待任一玩家提交公共凭证"
        };
        return name + left + "    " + message;
    }

    internal void Draw()
    {
        if (!visible || !map) return;
        bool watching = status.Watching != 0;
        var actor = watching ? map.FindActive(status.Watching) : map.Local;
        var camera = map.ViewCamera;
        if (!actor || !camera || !watching && (actor.IsDead || actor.Input.HasOpenWindow))
        {
            if (root.activeSelf) Toggle(false);
            return;
        }
        Toggle(true);
        Vector3 feet = actor.Record.Authoritative ? actor.Record.Position : actor.InteractionPosition;
        for (int i = 0; i < labels.Length; i++)
        {
            bool exit = i < map.exits.Length;
            int loot = i - map.exits.Length;
            bool available = exit ? OwnBatch(i) || Route(i).Phase != ExitPhase.Ended
                : status.Loot != null && loot < status.Loot.Length && status.Loot[loot] != 0;
            Vector3 point = exit ? map.exits[i].position : map.loot[loot].position;
            float distance = (point - feet).sqrMagnitude;
            bool on = available && distance < (exit ? 10000f : 324f) && distance > 4f;
            var label = labels[i];
            if (on)
            {
                Vector3 screen = camera.WorldToScreenPoint(point + Vector3.up * (exit ? 2.3f : 1.1f));
                on = screen.z > 0 && screen.x > 0 && screen.x < Screen.width && screen.y > 0 && screen.y < Screen.height;
                if (on && RectTransformUtility.ScreenPointToWorldPointInRectangle(
                    (RectTransform)label.transform.parent, screen, null, out var world))
                    label.rectTransform.position = world;
            }
            if (label.gameObject.activeSelf != on) label.gameObject.SetActive(on);
        }
        double now = Time.timeAsDouble;
        if (now < redraw) return;
        redraw = now + .1;
        float dt = (float)(now - received);
        int seconds = Seconds(status.Remaining, dt);
        clock.text = $"<color=#FFB654>行动剩余</color>    {seconds / 60:00}:{seconds % 60:00}";
        var forward = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up);
        directions.Clear();
        for (int i = 0; i < map.exits.Length; i++)
        {
            var exit = map.exits[i];
            Vector3 delta = Vector3.ProjectOnPlane(exit.position - feet, Vector3.up);
            float angle = Vector3.SignedAngle(forward, delta, Vector3.up);
            string side = Mathf.Abs(angle) < 25f ? "前" : Mathf.Abs(angle) > 145f ? "后" : angle < 0 ? "左" : "右";
            if (i != 0) directions.Append('\n');
            directions.Append(exit.label).Append("   <color=#9FC4E3>").Append(RouteText(i, dt))
                .Append("</color>   ").Append(side).Append(' ').Append(Mathf.CeilToInt(delta.magnitude)).Append("m");
        }
        routes.SetText(directions);
        string text = null;
        if (watching) text = "观战  /  队友 " + status.Watching + "      [Tab] 切换队友      [Esc] 返回结算";
        else if ((uint)status.Point < (uint)map.exits.Length) text = Prompt(dt);
        else if (status.Searchable) text = "[Tab]  搜索附近物资";
        action.SetActive(text != null);
        if (text != null) hint.text = text;
    }
}
