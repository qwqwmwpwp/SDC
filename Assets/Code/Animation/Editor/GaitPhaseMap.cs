using System;
using UnityEngine;

// 保存一个片段的四个源时间，分别对应左接地、右经过、右接地、左经过。
[Serializable]
internal struct GaitMarkers
{
    public float leftContact, rightPassing, rightContact, leftPassing;

    // 展开跨尾段并验证四个不同事件恰好构成一个周期。
    internal float[] Unwrap()
    {
        float[] marks = { leftContact, rightPassing, rightContact, leftPassing, leftContact + 1f };
        for (int i = 0; i < 4; i++)
        {
            float t = marks[i];
            if (!(t >= 0f && t < 1f))
                throw new ArgumentException("步态标记必须位于 [0, 1)。");
            if (i > 0 && t < marks[i - 1])
                marks[i] += 1f;
        }
        for (int i = 0; i < 4; i++)
            if (!(marks[i + 1] - marks[i] > 0.0001f))
                throw new ArgumentException("步态标记须依次为左接地、右经过、右接地、左经过。");
        return marks;
    }
}

// 将公共相位映射到源片段，在四个事件处精确对齐并连续改变播放速率。
internal sealed class GaitPhaseMap
{
    private readonly float[] common, source;
    private readonly float[] rate = new float[4];

    // 相邻段速率的调和平均提供单调且首尾相接的标记切线。
    internal GaitPhaseMap(GaitMarkers reference, GaitMarkers original)
    {
        common = reference.Unwrap();
        source = original.Unwrap();
        var slopes = new float[4];
        for (int i = 0; i < 4; i++)
            slopes[i] = (source[i + 1] - source[i]) / (common[i + 1] - common[i]);
        for (int i = 0; i < 4; i++)
        {
            float previous = slopes[(i + 3) % 4];
            rate[i] = 2f * previous * slopes[i] / (previous + slopes[i]);
        }
    }

    // 在当前步态段做三次 Hermite 插值，结果换回源动画的一圈时间。
    internal float SourcePhase(float phase)
    {
        float time = Mathf.Repeat(phase - common[0], 1f) + common[0];
        int i = 0;
        while (i < 3 && time >= common[i + 1])
            i++;
        float width = common[i + 1] - common[i];
        float u = (time - common[i]) / width;
        float v = 1f - u;
        float mapped = Mathf.Lerp(source[i], source[i + 1], u * u * (3f - 2f * u))
            + width * u * v * (v * rate[i] - u * rate[(i + 1) % 4]);
        return Mathf.Repeat(mapped, 1f);
    }
}
