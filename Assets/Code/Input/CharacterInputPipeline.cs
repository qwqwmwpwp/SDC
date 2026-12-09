using UnityEngine;

// 汇集各管线登记的本帧输入，方向采用世界空间，移动向量长度表示输入强度。
public struct CharacterInputFrame
{
    public Vector3 MoveDirection;
    public Vector3 ViewForward; // 观察方向在水平面上的单位向量，用于角色转身。
    public bool WantsWalk;
    public bool WantsAim;
}

// 将一种外部输入转换为角色黑板接受的输入项。
public abstract class CharacterInputPipeline : MonoBehaviour
{
    // 只登记本管线负责的字段，保留其他管线已经写入的结果。
    public abstract void Collect(Vector3 characterForward, ref CharacterInputFrame frame);

    // 行为生效后每帧更新观察结果；需要瞄准点时，负责该目标的管线可以写入或撤回世界坐标。
    public virtual void AfterBehaviorUpdate(Transform character, bool isAiming, bool needsAimPoint, ref Vector3? point) { }
}
