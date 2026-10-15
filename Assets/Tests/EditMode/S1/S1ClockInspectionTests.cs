using System;
using Aqua.S1;
using NUnit.Framework;
using UnityEngine;

namespace Aqua.Tests.S1
{
    public sealed class S1ClockInspectionTests
    {
        private static S1ConfigData Config() => new S1ConfigData { gameDaySeconds = 1440f, daySeconds = 840f };

        [TestCase(0f, 800d, false)]
        [TestCase(1f, 802d, false)]
        [TestCase(5f, 810d, false)]
        [TestCase(20f, 840d, true)]
        public void InspectionClockAdvancesAtSelectedRateWithoutChangingGlobalTime(float rate, double expected, bool night)
        {
            var originalTimeScale = Time.timeScale;
            var clock = new S1ClockRuntime(Config());
            clock.Restore(800d);
            clock.SetInspectionRate(rate);
            clock.Tick(2f);
            Assert.That(clock.GameSeconds, Is.EqualTo(expected));
            Assert.That(clock.IsNight, Is.EqualTo(night));
            Assert.That(Time.timeScale, Is.EqualTo(originalTimeScale));
        }

        [Test]
        public void RestoreAndNewClockUseNormalRate()
        {
            var clock = new S1ClockRuntime(Config());
            Assert.That(clock.InspectionRate, Is.EqualTo(1f));
            clock.SetInspectionRate(20f);
            clock.Restore(50d);
            clock.Tick(2f);
            Assert.That(clock.GameSeconds, Is.EqualTo(52d));
            Assert.That(clock.InspectionRate, Is.EqualTo(1f));
        }

        [TestCase(-1f)]
        [TestCase(2f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void InvalidInspectionRateDoesNotCorruptClock(float rate)
        {
            var clock = new S1ClockRuntime(Config());
            Assert.Throws<ArgumentOutOfRangeException>(() => clock.SetInspectionRate(rate));
            clock.Tick(2f);
            Assert.That(clock.GameSeconds, Is.EqualTo(2d));
        }

        [Test]
        public void InvalidElapsedTimeDoesNotAdvanceInspectionClock()
        {
            var clock = new S1ClockRuntime(Config());
            clock.SetInspectionRate(20f);
            foreach (var invalid in new[] { -1f, 0f, float.NaN, float.PositiveInfinity }) clock.Tick(invalid);
            Assert.That(clock.GameSeconds, Is.Zero);
        }
    }
}
