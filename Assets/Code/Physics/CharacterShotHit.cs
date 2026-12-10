using RPG4.Backpack.Equipment;
using UnityEngine;

// 描述一颗弹丸与场景的真实接触，供受击逻辑读取本发伤害和碰撞信息。
public readonly struct CharacterShotHit
{
    // 将已提交的射击和本颗弹丸的最终命中固定为一条记录。
    internal CharacterShotHit(WeaponShot shot, Transform shooter, int pelletIndex, Vector3 direction,
        RaycastHit impact, bool blockedAtMuzzle)
    {
        Shot = shot;
        Shooter = shooter;
        PelletIndex = pelletIndex;
        Direction = direction;
        Collider = impact.collider;
        Point = impact.point;
        Normal = impact.normal;
        BlockedAtMuzzle = blockedAtMuzzle;
    }

    public WeaponShot Shot { get; }
    public Transform Shooter { get; }
    public int PelletIndex { get; } // 从 0 开始的弹丸序号。
    public Vector3 Direction { get; }
    public Collider Collider { get; }
    public Vector3 Point { get; }
    public Vector3 Normal { get; }
    public bool BlockedAtMuzzle { get; }
    public float Damage => Shot.Damage;

    // 把命中交给碰撞体或其上层的首个受击组件，并隔离受击回调中的异常。
    internal void NotifyReceiver()
    {
        if (!Collider)
            return;
        IWeaponHitReceiver receiver = Collider.GetComponentInParent<IWeaponHitReceiver>();
        if (receiver == null || receiver is Behaviour behaviour && !behaviour.isActiveAndEnabled)
            return;

        try
        {
            receiver.ReceiveWeaponHit(this);
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception, Collider);
        }
    }
}

// 允许物体接收命中的弹丸数据，由组件决定如何应用伤害、音效或其他受击表现。
public interface IWeaponHitReceiver
{
    // 处理一颗已经命中当前物体的弹丸。
    void ReceiveWeaponHit(in CharacterShotHit hit);
}
