using System.Collections.Generic;
using Aqua.Core;
using NUnit.Framework;

namespace Aqua.Tests
{
    public sealed class S0PerfMathTests
    {
        [Test]
        public void EmptyInputProducesZeroStats()
        {
            var stats = S0PerfMath.ComputeFrameStats(new List<float>());
            Assert.That(stats.FrameCount, Is.EqualTo(0));
            Assert.That(stats.AverageFps, Is.EqualTo(0f));
            Assert.That(stats.OnePercentLowFps, Is.EqualTo(0f));
        }

        [Test]
        public void SteadySixtyFpsReportsSixtyAverageAndLow()
        {
            var frames = new List<float>();
            for (var i = 0; i < 600; i++)
                frames.Add(1f / 60f);

            var stats = S0PerfMath.ComputeFrameStats(frames);
            Assert.That(stats.FrameCount, Is.EqualTo(600));
            Assert.That(stats.AverageFps, Is.EqualTo(60f).Within(0.5f));
            Assert.That(stats.OnePercentLowFps, Is.EqualTo(60f).Within(0.5f));
            Assert.That(stats.MaxFrameMs, Is.EqualTo(1000f / 60f).Within(0.1f));
        }

        [Test]
        public void WorstFramesDriveOnePercentLowBelowAverage()
        {
            var frames = new List<float>();
            for (var i = 0; i < 99; i++)
                frames.Add(1f / 120f); // fast frames
            frames.Add(0.1f);           // one 100 ms spike

            var stats = S0PerfMath.ComputeFrameStats(frames);
            Assert.That(stats.OnePercentLowFps, Is.LessThan(stats.AverageFps));
            Assert.That(stats.OnePercentLowFps, Is.EqualTo(10f).Within(0.5f));
            Assert.That(stats.MaxFrameMs, Is.EqualTo(100f).Within(0.5f));
        }

        [Test]
        public void NonFiniteAndNonPositiveFramesAreIgnored()
        {
            var frames = new List<float>
            {
                1f / 60f,
                0f,
                -1f,
                float.NaN,
                float.PositiveInfinity,
                1f / 60f
            };

            var stats = S0PerfMath.ComputeFrameStats(frames);
            Assert.That(stats.FrameCount, Is.EqualTo(2));
            Assert.That(stats.AverageFps, Is.EqualTo(60f).Within(0.5f));
        }
    }
}
