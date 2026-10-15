using Aqua.SceneFlow;
using NUnit.Framework;

namespace Aqua.Tests
{
    public sealed class S0TitleFlowTests
    {
        private sealed class StubTitleGameSource : ITitleGameSource
        {
            public string GameplaySceneId { get; set; } = "S1Gameplay";
            public bool HasValidSave { get; set; }
            public bool TryPrepareContinueCalled { get; private set; }
            public bool PrepareNewGameCalled { get; private set; }

            public bool TryPrepareContinue()
            {
                TryPrepareContinueCalled = true;
                return HasValidSave;
            }

            public void PrepareNewGame() => PrepareNewGameCalled = true;
        }

        [Test]
        public void MissingSourceFallsBackToCurrentGameplayAndBlocksContinue()
        {
            Assert.That(S0TitleFlowRules.ResolveGameplayScene(null), Is.EqualTo("S1Gameplay"));
            Assert.That(S0TitleFlowRules.CanContinue(null), Is.False);
        }

        [Test]
        public void StageSourceRoutesPrimaryFlowToItsOwnScene()
        {
            var source = new StubTitleGameSource();
            Assert.That(S0TitleFlowRules.ResolveGameplayScene(source), Is.EqualTo("S1Gameplay"));

            source.GameplaySceneId = "";
            Assert.That(S0TitleFlowRules.ResolveGameplayScene(source), Is.EqualTo("S1Gameplay"));
        }

        [Test]
        public void ContinueRequiresSourceWithValidSave()
        {
            var source = new StubTitleGameSource { HasValidSave = false };
            Assert.That(S0TitleFlowRules.CanContinue(source), Is.False);

            source.HasValidSave = true;
            Assert.That(S0TitleFlowRules.CanContinue(source), Is.True);
        }
    }
}
