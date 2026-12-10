namespace SmartX.Api.Services;


/// Tracks the "Signal Health Streak" gamification state that powers the
/// dynamic dashboard engagement feature.

public class EngagementService
{
    private int _cleanTicks;
    private int _anomalyEvents24h;
    private readonly object _gate = new();

    public void RecordTick(bool anySensorAnomalous)
    {
        lock (_gate)
        {
            if (anySensorAnomalous)
            {
                _cleanTicks = 0;
                _anomalyEvents24h++;
            }
            else
            {
                _cleanTicks++;
            }
        }
    }

    public (int ticks, string badge) GetStreak()
    {
        lock (_gate)
        {
            var badge = _cleanTicks switch
            {
                >= 120 => "Gold — Mesh Guardian",
                >= 60 => "Silver — Steady Signal",
                >= 20 => "Bronze — Warming Up",
                _ => "Unranked"
            };
            return (_cleanTicks, badge);
        }
    }

    public int AnomalyEvents24h
    {
        get { lock (_gate) { return _anomalyEvents24h; } }
    }
}
