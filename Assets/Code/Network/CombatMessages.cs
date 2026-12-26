using System.IO;
using Mirror;
using UnityEngine;

// 请求号由操作者递增，物品弹序只随成功扣弹推进。换枪、打断和重新申请不会复用请求号。
internal struct CombatOrder
{
    public uint Actor, Control;
    public ulong Weapon, Request;
    public double Time;
}

internal struct CombatShotRequest : NetworkMessage
{
    public CombatOrder Order;
    public MotionState Motion;
    public ulong Sequence;
    public Vector3 Shoulder, Muzzle, Sight, Forward;
    public float ViewDelay;
    public CombatContact[] Pellets;
}

internal struct CombatContact
{
    public uint Target, MotionEpoch, First, Last;
    public float Fraction;
    public byte Region;
    public Vector3 Point;
}

// 在分配数组前应用弹药定义的上限。未命中只占一个空目标编号，数组下标就是弹丸编号。
internal static class CombatContactCodec
{
    public static void WriteContacts(this NetworkWriter writer, CombatContact[] pellets)
    {
        writer.WriteByte((byte)pellets.Length);
        foreach (var hit in pellets)
        {
            writer.WriteUInt(hit.Target);
            if (hit.Target == 0) continue;
            writer.WriteByte(hit.Region);
            writer.WriteVector3(hit.Point);
            writer.WriteUInt(hit.MotionEpoch);
            writer.WriteUInt(hit.First);
            writer.WriteUInt(hit.Last);
            writer.WriteFloat(hit.Fraction);
        }
    }

    public static CombatContact[] ReadContacts(this NetworkReader reader)
    {
        int count = reader.ReadByte();
        if (count < 1 || count > 32) throw new InvalidDataException("射击弹丸数量超出定义范围。");
        var pellets = new CombatContact[count];
        for (int i = 0; i < count; i++)
        {
            pellets[i].Target = reader.ReadUInt();
            if (pellets[i].Target == 0) continue;
            pellets[i].Region = reader.ReadByte();
            pellets[i].Point = reader.ReadVector3();
            pellets[i].MotionEpoch = reader.ReadUInt();
            pellets[i].First = reader.ReadUInt();
            pellets[i].Last = reader.ReadUInt();
            pellets[i].Fraction = reader.ReadFloat();
        }
        return pellets;
    }
}

// 成功由私有弹药增量确认。失败先纠正库存，再撤掉依赖被拒射击的预测。
internal struct CombatShotRejected : NetworkMessage
{
    public uint Actor;
    public ulong Weapon, Request;
}

// 仅向射手确认实际扣血的整发结果，不携带目标身份和伤害数值。
internal struct CombatHitConfirmed : NetworkMessage
{
    public uint Actor;
    public ulong Request;
    public ShotOutcome Outcome;
}

// 只通知旁观者播放一次。其他角色无需收到命中明细和武器剩余弹量。
internal struct CombatShotPlayed : NetworkMessage
{
    public uint Actor;
    public ulong Weapon;
}

internal struct CombatReloadRequest : NetworkMessage
{
    public CombatOrder Order;
    public bool Cancel;
}

internal struct CombatReloadResult : NetworkMessage
{
    public uint Actor;
    public ulong Weapon, Request;
    public bool Completed;
}
