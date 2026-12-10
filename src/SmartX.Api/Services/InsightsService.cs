using SmartX.Shared.Collections;
using SmartX.Shared.Models;

namespace SmartX.Api.Services;


// Brings together the suggestions and insights shown to the user.
// It looks at past patterns, upcoming sensor issues, and any faults
// that are currently active so that nothing important gets missed.
// A priority queue is used to rank the suggestions, and only the
// highest-priority ones are returned.

public class InsightsService
{
    private const int MaxSuggestions = 8;

    private readonly PatternEngine _patterns;
    private readonly AlertTracker _alerts;
    private readonly DeviceRegistry _devices;
    private readonly CommandService _commands;
    private readonly TimelineStore _timeline;

    public InsightsService(PatternEngine patterns, AlertTracker alerts, DeviceRegistry devices, CommandService commands, TimelineStore timeline)
    {
        _patterns = patterns;
        _alerts = alerts;
        _devices = devices;
        _commands = commands;
        _timeline = timeline;
    }

    public InsightsResponse Build(string? activeSearch = null)
    {
        // same suggestion can be found twice (e.g. forecast + fault), keep the best score
        var found = new Dictionary<string, Suggestion>();

        void Add(Suggestion s)
        {
            if (!found.TryGetValue(s.Id, out var existing) || s.Score > existing.Score) found[s.Id] = s;
        }

        var activeAlerts = _alerts.GetActive();

        // 1a. patterns triggered by faults that are active right now
        foreach (var alert in activeAlerts)
        {
            var token = PatternEngine.AlertToken(alert.MacAddress, alert.Kind);
            var because = $"{alert.Kind} on {alert.Location}";
            foreach (var match in _patterns.Predict(token))
            {
                var suggestion = FromMatch(match, because);
                if (suggestion is not null) Add(suggestion);
            }
        }

        // 1b. patterns triggered by what the operator is searching for right now
        var search = PatternEngine.NormalizeSearch(activeSearch);
        if (search is not null)
        {
            foreach (var match in _patterns.Predict(PatternEngine.SearchToken(search)))
            {
                var suggestion = FromMatch(match, $"After searching \"{search}\"");
                if (suggestion is not null) Add(suggestion);
            }
        }

        // 2. forecasts for devices that haven't breached yet
        foreach (var device in _devices.GetAll())
        {
            if (!device.Online) continue;

            var forecast = ForecastFor(device, out var kind, out var threshold, out var what);
            if (forecast is null) continue;

            var suggestion = new Suggestion
            {
                Id = $"forecast:{device.MacAddress}:{kind}",
                Kind = SuggestionKind.PredictedBreach,
                Title = $"{what} on {device.Location} may breach its limit in ~{forecast.SecondsToBreach:F0}s",
                Reason = $"Trend {forecast.SlopePerSecond:+0.00;-0.00} per second over the last {forecast.PointsUsed} readings (fit R² {forecast.RSquared:F2}), limit {threshold:F0}.",
                TargetMac = device.MacAddress,
                SearchTerm = device.MacAddress,
                Confidence = forecast.RSquared,
                Score = 0.5 + 0.4 * (1 - forecast.SecondsToBreach / TrendPredictor.Horizon)
            };

            // if the operator always reacts to this alert with a command, offer it NOW, before it fires
            var learned = _patterns.Predict(PatternEngine.AlertToken(device.MacAddress, kind))
                .Select(m => (match: m, ok: PatternEngine.TryParseCommandToken(m.Token, out var t, out var mac) && _commands.WouldChange(t, mac)))
                .FirstOrDefault(x => x.ok);

            if (learned.ok && PatternEngine.TryParseCommandToken(learned.match.Token, out var cmdType, out var cmdMac))
            {
                suggestion = new Suggestion
                {
                    Id = suggestion.Id,
                    Kind = suggestion.Kind,
                    Title = suggestion.Title,
                    Reason = suggestion.Reason + $" You usually respond with \"{CommandService.Label(cmdType)}\" ({learned.match.Count} of {learned.match.Occurrences} times), apply it early?",
                    TargetMac = suggestion.TargetMac,
                    SearchTerm = suggestion.SearchTerm,
                    Command = cmdType,
                    CommandMac = cmdMac,
                    Confidence = suggestion.Confidence,
                    Score = suggestion.Score + 0.1
                };
            }

            Add(suggestion);
        }

        // 3. every active fault gets at least a basic pointer
        foreach (var alert in activeAlerts)
        {
            var isDisconnect = alert.Kind == AlertKind.Disconnected;
            Add(new Suggestion
            {
                Id = $"fault:{alert.Key}",
                Kind = isDisconnect ? SuggestionKind.Connectivity : SuggestionKind.ActiveFault,
                Title = isDisconnect ? $"Check power / mesh link for {alert.Location}" : $"Investigate {alert.Location}",
                Reason = alert.Message,
                TargetMac = alert.MacAddress,
                SearchTerm = alert.MacAddress,
                Score = alert.Severity == AlertSeverity.Critical ? 0.6 : 0.4
            });
        }

        // rank with the priority queue (lowest number first, so negate the score)
        var ranking = new BinaryHeapPriorityQueue<Suggestion>();
        foreach (var s in found.Values)
        {
            ranking.Enqueue(s, -(int)Math.Round(s.Score * 1000));
        }

        var top = new List<Suggestion>();
        while (top.Count < MaxSuggestions && ranking.TryDequeue(out var next))
        {
            top.Add(next);
        }

        return new InsightsResponse(top, _patterns.LearnedPatternCount, _patterns.ObservedActionCount);
    }

    // turns a row of the transition table into something the UI can show
    private Suggestion? FromMatch(PatternMatch match, string because)
    {
        var strength = 0.55 + 0.45 * match.Confidence * Math.Min(1.0, match.Count / 4.0);
        var evidence = $"{because}: followed by this in {match.Count} of {match.Occurrences} cases ({match.Confidence:P0}).";

        // a command the operator usually runs
        if (PatternEngine.TryParseCommandToken(match.Token, out var type, out var mac))
        {
            if (!_commands.WouldChange(type, mac)) return null;

            var device = mac is null ? null : _devices.Get(mac);
            return new Suggestion
            {
                Id = $"cmd:{type}:{mac}",
                Kind = SuggestionKind.LearnedPattern,
                Title = device is null ? CommandService.Label(type) : $"{CommandService.Label(type)} - {device.Location}",
                Reason = evidence + " You usually run this next.",
                TargetMac = mac,
                Command = type,
                CommandMac = mac,
                Confidence = match.Confidence,
                Score = strength
            };
        }

        // another device that usually faults right after
        if (PatternEngine.TryParseAlertToken(match.Token, out var otherMac, out var otherKind))
        {
            if (_alerts.IsActive(otherMac, otherKind)) return null;

            var other = _devices.Get(otherMac);
            if (other is null) return null;

            return new Suggestion
            {
                Id = $"watch:{otherMac}:{otherKind}",
                Kind = SuggestionKind.LearnedPattern,
                Title = $"Watch {other.Location}",
                Reason = evidence + $" {otherKind} usually follows.",
                TargetMac = other.MacAddress,
                SearchTerm = other.MacAddress,
                Confidence = match.Confidence,
                Score = strength * 0.9
            };
        }

        // something the operator usually searches for next
        if (match.Token.StartsWith("search:"))
        {
            var term = match.Token["search:".Length..];
            return new Suggestion
            {
                Id = $"search:{term}",
                Kind = SuggestionKind.LearnedPattern,
                Title = $"Look at devices matching \"{term}\"",
                Reason = evidence + " You usually search for this next.",
                SearchTerm = term,
                Confidence = match.Confidence,
                Score = strength * 0.85
            };
        }

        return null;
    }

    private TrendForecast? ForecastFor(DeviceState device, out AlertKind kind, out double threshold, out string what)
    {
        kind = default;
        threshold = 0;
        what = "";

        switch (device.Category)
        {
            case SensorCategory.Environmental:
                kind = AlertKind.MoistureCritical;
                threshold = AlertRules.CriticalMoisturePercent;
                what = "Moisture";
                if (_alerts.IsActive(device.MacAddress, kind)) return null;
                return TrendPredictor.Forecast(_timeline.Get(device.SensorId, TrendPredictor.Window), threshold, falling: true);

            case SensorCategory.PowerConsumption:
                kind = AlertKind.PowerSpike;
                threshold = AlertRules.PowerSpikeWatts;
                what = "Power draw";
                if (_alerts.IsActive(device.MacAddress, kind)) return null;
                return TrendPredictor.Forecast(_timeline.Get(device.SensorId, TrendPredictor.Window), threshold, falling: false);

            default:
                return null;
        }
    }
}
