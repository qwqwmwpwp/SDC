namespace RPG4.LoadoutTemplate
{
    // 主机按本次会话查出的真实端点与原始意图共同标识一次提交。
    internal readonly struct LoadoutOperationRequest
    {
        internal LoadoutOperationRequest(object source, object target, LoadoutDropIntent intent)
        {
            Source = source;
            Target = target;
            Intent = intent;
        }

        internal readonly object Source, Target;
        internal readonly LoadoutDropIntent Intent;
        internal int RequestId => Intent.RequestId;
    }
}
