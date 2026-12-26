using System;
using UnityEngine;

// 结算只发给本人。行动请求不携带角色、库存或目标，统一由当前席位解析。
internal enum RaidOutcome : byte { None, Extracted, Dead, Timeout, Abandoned }
internal enum RaidAction : byte { SubmitPass, WatchNext, StopWatching, Abandon }

internal struct RaidResult
{
    public Guid Round;
    public uint Actor;
    public RaidOutcome Outcome;
    public byte[] Kit;
    public int Elapsed;
}

// 公共状态按“此时刚到站”计算。个人已在本批占位或候补的资格单独保留。
internal enum ExitPhase : byte { Open, Waiting, PublicPass, Full, Ended }
internal enum ExitPlace : byte { None, NeedPass, CanPay, Standby, LastStandby, Extracting }

internal struct ExitStatus
{
    public ExitPhase Phase;
    public PassPolicy Pass;
    public int Capacity, Slots, Waiting;
    public float OpensIn;
}

// 主机定向发送的显示读数，倒计时由客户端短时外推，不能用于结算。
internal struct RaidStatus
{
    public float Remaining, Countdown;
    public int Point, Ahead;
    public ExitPlace Place;
    public ExitStatus[] Exits;
    public byte[] Loot;
    public uint Watching;
    public bool CanWatch, Searchable;
}

internal enum PassPolicy { None, Personal, Public }

// 地图只提供静态配置。位置是脚下坐标，楼上楼下不能共用同一圆柱。
[Serializable]
internal sealed class ExtractionPoint
{
    public string label;
    public Vector3 position;
    [Min(.5f)] public float radius = 3f;
    [Min(0)] public float opensAfter;
    [Min(.5f)] public float wait = 5f;
    public PassPolicy pass;
    [Min(0), Tooltip("公共凭证生效后仍可赶上本批的时间")] public float boarding = 5f;
    [Min(0), Tooltip("每批名额，0 为不限人数")] public int capacity;
    [Min(0), Tooltip("发车后至下一批可以开始的间隔")] public float interval;

    internal bool Contains(Vector3 feet)
    {
        Vector3 offset = feet - position;
        return Mathf.Abs(offset.y) < 1.8f && offset.x * offset.x + offset.z * offset.z <= radius * radius;
    }
}
