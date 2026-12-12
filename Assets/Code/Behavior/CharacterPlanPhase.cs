using UnityEngine;

// 在所有 Player 的帧末提交之后、背包和 HUD 刷新之前，驱动同一角色的下一轮判断。
[DefaultExecutionOrder(1), DisallowMultipleComponent]
public sealed class CharacterPlanPhase : MonoBehaviour
{
    private Player owner;

    // 只绑定本角色，不维护全局角色列表。
    internal void Bind(Player player) => owner = player;

    // 已停用、未完成本轮提交或已休眠的角色不交付新计划。
    private void LateUpdate()
    {
        if (owner && owner.isActiveAndEnabled) owner.FinishFrame();
    }
}
