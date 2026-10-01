using Aqua.S1;
using NUnit.Framework;
using UnityEngine;

namespace Aqua.Tests.S1
{
    public sealed class S1VisionRepairTests
    {
        [Test]
        public void DistantTargetVisibleByDayIsHiddenAtNight()
        {
            var config = new S1ConfigData();
            var target = new Vector3(12f, 0f, 0f);
            Assert.That(S1VisionController.SampleOcclusion(target, Vector3.zero, Vector3.zero, false, false, config), Is.Zero);
            Assert.That(S1VisionController.SampleOcclusion(target, Vector3.zero, Vector3.zero, true, false, config), Is.EqualTo(1f));
        }

        [Test]
        public void BaseLightRevealsNearbyWorldButNotTheEntireMap()
        {
            var config = new S1ConfigData();
            var player = new Vector3(-10f, 0f, 0f);
            var litTarget = new Vector3(5f, 0f, 0f);
            Assert.That(S1VisionController.SampleOcclusion(litTarget, player, Vector3.zero, true, false, config), Is.EqualTo(1f));
            Assert.That(S1VisionController.SampleOcclusion(litTarget, player, Vector3.zero, true, true, config), Is.Zero);
            Assert.That(S1VisionController.SampleOcclusion(new Vector3(18f, 0f, 0f), player, Vector3.zero, true, true, config), Is.EqualTo(1f));
        }

        [Test]
        public void VisibilityUsesConfiguredRadiusAndGroundDistance()
        {
            var config = new S1ConfigData { nightVisionRadius = 6f };
            Assert.That(S1VisionController.SampleOcclusion(new Vector3(7f, 0f, 0f), Vector3.zero, Vector3.zero, true, false, config), Is.EqualTo(1f));
            Assert.That(S1VisionController.SampleOcclusion(new Vector3(0f, 80f, 0f), Vector3.zero, Vector3.zero, true, false, config), Is.Zero);
        }
    }
}
