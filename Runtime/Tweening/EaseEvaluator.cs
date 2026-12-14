using System;
using UnityEngine;

namespace ZeffStudio.Framework.Tweening
{
    public enum Ease
    {
        Linear = 0,
        InQuad = 1,
        OutQuad = 2,
        InOutQuad = 3,
        InCubic = 4,
        OutCubic = 5,
        InOutCubic = 6,
        SmoothStep = 7,
        OutBack = 8
    }

    public static class EaseEvaluator
    {
        public static float Evaluate(Ease ease, float t01)
        {
            if (t01 <= 0f)
            {
                return 0f;
            }

            if (t01 >= 1f)
            {
                return 1f;
            }

            switch (ease)
            {
                case Ease.InQuad:
                    return t01 * t01;
                case Ease.OutQuad:
                    return 1f - (1f - t01) * (1f - t01);
                case Ease.InOutQuad:
                    return t01 < 0.5f
                        ? 2f * t01 * t01
                        : 1f - ((-2f * t01 + 2f) * (-2f * t01 + 2f)) * 0.5f;
                case Ease.InCubic:
                    return t01 * t01 * t01;
                case Ease.OutCubic:
                    float inv = 1f - t01;
                    return 1f - inv * inv * inv;
                case Ease.InOutCubic:
                    return t01 < 0.5f
                        ? 4f * t01 * t01 * t01
                        : 1f - ((-2f * t01 + 2f) * (-2f * t01 + 2f) * (-2f * t01 + 2f)) * 0.5f;
                case Ease.SmoothStep:
                    return t01 * t01 * (3f - 2f * t01);
                case Ease.OutBack:
                    const float c1 = 1.70158f;
                    const float c3 = c1 + 1f;
                    float shifted = t01 - 1f;
                    return 1f + c3 * shifted * shifted * shifted + c1 * shifted * shifted;
                default:
                    return t01;
            }
        }
    }
}
