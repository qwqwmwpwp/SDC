// 一条已选定的播放命令，淡化用秒，进入相位和外部采样时间均归一化。
internal readonly struct AnimationPlaybackRequest
{
    internal readonly CharacterMotion Motion;
    internal readonly float Fade, Entry, OffsetSeconds, Weight;
    internal readonly int? TimeParameter;
    internal readonly float Sample;
    internal readonly uint Sequence;

    // 进入相位仅在切换时使用，时间参数与图层权重则每帧提交。
    internal AnimationPlaybackRequest(CharacterMotion motion, float fade = 0f, float entry = 0f,
        float duration = 0f, int? timeParameter = null, float sample = 0f, float weight = 1f, uint sequence = 0)
    {
        Motion = motion;
        Fade = fade;
        Entry = entry;
        OffsetSeconds = duration * entry;
        TimeParameter = timeParameter;
        Sample = sample;
        Weight = weight;
        Sequence = sequence;
    }
}
