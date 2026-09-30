using System.Collections.Generic;
using UnityEngine;

namespace Aqua.Core
{
    public readonly struct S0FrameStats
    {
        public readonly int FrameCount;
        public readonly float AverageFps;
        public readonly float OnePercentLowFps;
        public readonly float MaxFrameMs;

        public S0FrameStats(int frameCount, float averageFps, float onePercentLowFps, float maxFrameMs)
        {
            FrameCount = frameCount;
            AverageFps = averageFps;
            OnePercentLowFps = onePercentLowFps;
            MaxFrameMs = maxFrameMs;
        }
    }

    /// <summary>
    /// Pure frame-timing statistics. Kept free of Unity runtime state so it can be
    /// unit-tested in EditMode; the sampler feeds it per-frame unscaled delta times.
    /// </summary>
    public static class S0PerfMath
    {
        // 1% low follows the common definition: average of the worst (longest) 1% of
        // frame times in the window, then inverted to FPS. Callers pass seconds-per-frame.
        public static S0FrameStats ComputeFrameStats(IReadOnlyList<float> frameSeconds)
        {
            if (frameSeconds == null || frameSeconds.Count == 0)
                return new S0FrameStats(0, 0f, 0f, 0f);

            var valid = new List<float>(frameSeconds.Count);
            double total = 0d;
            float maxFrame = 0f;
            for (var i = 0; i < frameSeconds.Count; i++)
            {
                var f = frameSeconds[i];
                if (f <= 0f || float.IsNaN(f) || float.IsInfinity(f))
                    continue;
                valid.Add(f);
                total += f;
                if (f > maxFrame)
                    maxFrame = f;
            }

            if (valid.Count == 0 || total <= 0d)
                return new S0FrameStats(0, 0f, 0f, 0f);

            valid.Sort(); // ascending: worst (longest) frame times sit at the tail.
            var averageFps = (float)(valid.Count / total);

            var worstCount = Mathf.Max(1, Mathf.CeilToInt(valid.Count * 0.01f));
            double worstSum = 0d;
            for (var i = valid.Count - worstCount; i < valid.Count; i++)
                worstSum += valid[i];
            var onePercentLowFps = worstSum > 0d ? (float)(worstCount / worstSum) : 0f;

            return new S0FrameStats(valid.Count, averageFps, onePercentLowFps, maxFrame * 1000f);
        }
    }
}
