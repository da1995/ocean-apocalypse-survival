using Aqua.S4;
using NUnit.Framework;

namespace Aqua.Tests.S4
{
    /// <summary>
    /// S5-005 scout crew widens map awareness by keeping surveyed POIs flagged. The scout
    /// gate lives in S4RegionExpeditionController (skipping the on-exit SetMarked(false));
    /// these cases lock the underlying S4MapDiscoveryState invariants that gate relies on:
    /// a discovered POI can be marked, the mark persists until explicitly cleared, and
    /// marking an undiscovered POI is still refused (no gate skipping).
    /// </summary>
    public sealed class S4ScoutMapMarkingTests
    {
        [Test]
        public void DiscoveredPoiStaysMarkedUntilExplicitlyCleared()
        {
            var map = new S4MapDiscoveryState();
            Assert.That(map.Discover(S4PoiIds.ShallowsSalvage).Succeeded, Is.True);
            Assert.That(map.SetMarked(S4PoiIds.ShallowsSalvage, true).Succeeded, Is.True);

            // Switching away from the active region (what region exit does) must not by itself
            // drop the mark; only an explicit SetMarked(false) clears it, which the scout gate skips.
            Assert.That(map.TrySetActiveRegion(null, out _), Is.True);
            Assert.That(map.GetState(S4PoiIds.ShallowsSalvage).Marked, Is.True);

            Assert.That(map.SetMarked(S4PoiIds.ShallowsSalvage, false).Succeeded, Is.True);
            Assert.That(map.GetState(S4PoiIds.ShallowsSalvage).Marked, Is.False);
        }

        [Test]
        public void MarkingAnUndiscoveredPoiIsRefused()
        {
            var map = new S4MapDiscoveryState();
            var result = map.SetMarked(S4PoiIds.MangroveCamp, true);
            Assert.That(result.Succeeded, Is.False);
            Assert.That(map.GetState(S4PoiIds.MangroveCamp).Marked, Is.False);
        }
    }
}
