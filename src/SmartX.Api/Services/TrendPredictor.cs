using SmartX.Shared.Models;

namespace SmartX.Api.Services;

public record TrendForecast(double SlopePerSecond, double RSquared, double SecondsToBreach, int PointsUsed);

// Fits a least-squares line through recent readings to predict when
// a value will breach a threshold ahead of time.
public static class TrendPredictor
{
    public const int Window = 12;
    private const int MinPoints = 6;
    private const double MinSpanSeconds = 5;
    private const double MaxHorizonSeconds = 90;

    // Minimum R² fit required; ignores noisy data to prevent false alarms
    private const double MinRSquared = 0.7;

    public static double Horizon => MaxHorizonSeconds;

    // falling = true  -> heading down to the threshold
    // falling = false -> heading up to the threshold
    public static TrendForecast? Forecast(IReadOnlyList<TimelinePoint> points, double threshold, bool falling)
    {
        if (points.Count < MinPoints) return null;

        var start = points[0].Timestamp;
        var xs = points.Select(p => (p.Timestamp - start).TotalSeconds).ToArray();
        var ys = points.Select(p => p.Value).ToArray();

        if (xs[^1] - xs[0] < MinSpanSeconds) return null;

        var meanX = xs.Average();
        var meanY = ys.Average();

        double sxx = 0, sxy = 0, syy = 0;
        for (var i = 0; i < xs.Length; i++)
        {
            var dx = xs[i] - meanX;
            var dy = ys[i] - meanY;
            sxx += dx * dx;
            sxy += dx * dy;
            syy += dy * dy;
        }

        if (sxx <= 0 || syy <= 1e-9) return null;

        var slope = sxy / sxx;
        var rSquared = sxy * sxy / (sxx * syy);
        if (rSquared < MinRSquared) return null;

        var latest = ys[^1];
        double secondsToBreach;

        if (falling)
        {
            if (slope >= 0 || latest <= threshold) return null;
            secondsToBreach = (latest - threshold) / -slope;
        }
        else
        {
            if (slope <= 0 || latest >= threshold) return null;
            secondsToBreach = (threshold - latest) / slope;
        }

        if (secondsToBreach > MaxHorizonSeconds) return null;
        return new TrendForecast(slope, rSquared, secondsToBreach, points.Count);
    }
}