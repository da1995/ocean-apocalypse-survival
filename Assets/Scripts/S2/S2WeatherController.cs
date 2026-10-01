using UnityEngine;

namespace Aqua.S2
{
    public enum S2WeatherPhase { Clear, Warning, Rain }

    /// <summary>晴/预警/暴雨状态机；预警 >= 30s；时长区间随机（S2_NumericSpec §2）。</summary>
    public sealed class S2WeatherController
    {
        private readonly S2WeatherConfig cfg;
        private S2WeatherPhase phase = S2WeatherPhase.Clear;
        private float phaseRemaining;

        public S2WeatherPhase Phase => phase;
        public float PhaseRemaining => phaseRemaining;
        public bool IsRaining => phase == S2WeatherPhase.Rain;
        public bool IsWarning => phase == S2WeatherPhase.Warning;

        public S2WeatherController(S2WeatherConfig config, float firstClearSeconds)
        {
            cfg = config;
            phaseRemaining = Mathf.Max(0f, firstClearSeconds);
        }

        public void Tick(float dt)
        {
            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt)) return;
            phaseRemaining -= dt;
            while (phaseRemaining <= 0f)
            {
            var overflow = -phaseRemaining;
            switch (phase)
            {
                case S2WeatherPhase.Clear:
                    phase = S2WeatherPhase.Warning;
                    phaseRemaining = cfg.warnSeconds;
                    break;
                case S2WeatherPhase.Warning:
                    phase = S2WeatherPhase.Rain;
                    phaseRemaining = Random.Range(cfg.rainDurationMin, cfg.rainDurationMax);
                    break;
                case S2WeatherPhase.Rain:
                    phase = S2WeatherPhase.Clear;
                    phaseRemaining = Random.Range(cfg.clearDurationMin, cfg.clearDurationMax);
                    break;
            }
            phaseRemaining -= overflow;
            }
        }

        public void RestorePhase(S2WeatherPhase target, float remaining)
        {
            if (!System.Enum.IsDefined(typeof(S2WeatherPhase), target) || remaining < 0f || float.IsNaN(remaining) || float.IsInfinity(remaining))
                throw new System.ArgumentOutOfRangeException(nameof(remaining));
            phase = target;
            phaseRemaining = remaining;
        }

        public void ForcePhaseForTest(S2WeatherPhase target, float remaining)
        {
            RestorePhase(target, remaining);
        }
    }
}
