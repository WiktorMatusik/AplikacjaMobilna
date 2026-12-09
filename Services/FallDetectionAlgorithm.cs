namespace AplikacjaMobilna.Services;

public sealed class FallDetectionAlgorithm
{
    private static readonly TimeSpan MinimumFreeFallDuration = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan MaximumImpactDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PostImpactSettleDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan PostImpactObservationPeriod = TimeSpan.FromMilliseconds(2500);

    private const double FreeFallThresholdG = 0.55;
    private const double ImpactThresholdG = 2.5;
    private const double StillnessRangeG = 0.65;
    private const int MinimumPostImpactSamples = 10;

    private readonly List<double> _postImpactSamples = new();
    private DateTime? _freeFallStartedAtUtc;
    private DateTime? _impactAtUtc;

    public bool AddReading(double x, double y, double z, DateTime timestampUtc)
    {
        double magnitude = Math.Sqrt((x * x) + (y * y) + (z * z));
        if (!double.IsFinite(magnitude))
            return false;

        if (_impactAtUtc.HasValue)
        {
            TimeSpan elapsedSinceImpact = timestampUtc - _impactAtUtc.Value;

            // Ignoruj pierwsze 500 ms po uderzeniu (czas na odbicie od podłogi)
            if (elapsedSinceImpact < PostImpactSettleDelay)
                return false;

            _postImpactSamples.Add(magnitude);

            if (elapsedSinceImpact < PostImpactObservationPeriod)
                return false;

            bool remainedStill = _postImpactSamples.Count >= MinimumPostImpactSamples &&
                                 _postImpactSamples.Max() - _postImpactSamples.Min() <= StillnessRangeG;
            Reset();
            return remainedStill;
        }

        if (magnitude < FreeFallThresholdG)
        {
            _freeFallStartedAtUtc ??= timestampUtc;
            return false;
        }

        if (magnitude >= ImpactThresholdG && _freeFallStartedAtUtc.HasValue)
        {
            TimeSpan freeFallDuration = timestampUtc - _freeFallStartedAtUtc.Value;
            if (freeFallDuration >= MinimumFreeFallDuration && freeFallDuration <= MaximumImpactDelay)
            {
                _impactAtUtc = timestampUtc;
                _postImpactSamples.Clear();
                return false;
            }
        }

        if (_freeFallStartedAtUtc.HasValue && timestampUtc - _freeFallStartedAtUtc.Value > MaximumImpactDelay)
            _freeFallStartedAtUtc = null;

        return false;
    }

    public void Reset()
    {
        _freeFallStartedAtUtc = null;
        _impactAtUtc = null;
        _postImpactSamples.Clear();
    }
}