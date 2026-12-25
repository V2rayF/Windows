namespace ServiceLib.Services;

public interface ISwitchGroupProbes
{
    Task<int> ProbeAsync(string id, string url, CancellationToken ct);
    Task<double> MeasureMbpsAsync(string id, string url, CancellationToken ct);
    Task SelectAsync(string id, CancellationToken ct);
}

internal enum SwitchReason { Recovery, Speed }
internal sealed record SwitchMeasurement(string Id, int Delay, double? Mbps = null);
internal sealed record SwitchRound(TimeSpan NextCheck, bool AllFailed, SwitchReason? Reason, List<SwitchMeasurement> Measurements);

/// <summary>One sequential decision loop per loaded group. Only measurements from this network epoch count.</summary>
internal sealed class SwitchGroupMonitor(ISwitchGroupProbes core, IReadOnlyList<string> members, string initialId)
{
    internal string ActiveId { get; private set; } = initialId;
    private int _rotation;
    private int _failedChecks;
    private int _outageRounds;
    private string? _previousWinner;
    private TimeSpan _lastSwitch = TimeSpan.MinValue;
    private TimeSpan _nextSpeedCheck;
    private readonly Queue<TimeSpan> _switchTimes = new();

    internal void ResetNetworkEvidence()
    {
        _failedChecks = _outageRounds = 0;
        _previousWinner = null;
        _nextSpeedCheck = TimeSpan.Zero;
    }

    internal async Task<SwitchRound> CheckAsync(SwitchGroupOptions settings, string healthUrl,
        string confirmUrl, string speedUrl, TimeSpan now, CancellationToken ct)
    {
        var activeDelay = await core.ProbeAsync(ActiveId, healthUrl, ct);
        var others = members.Where(id => id != ActiveId).ToArray();
        // Expand the search after failure. Normally only two rotating standbys are probed.
        var count = activeDelay > 0 ? Math.Min(2, others.Length) : others.Length;
        var candidates = Enumerable.Range(0, count).Select(i => others[(_rotation + i) % others.Length]).ToArray();
        if (others.Length > 0) _rotation = (_rotation + count) % others.Length;
        var delays = new int[count];
        await Parallel.ForEachAsync(Enumerable.Range(0, count), new ParallelOptions
        {
            MaxDegreeOfParallelism = 4, CancellationToken = ct
        }, async (i, token) => delays[i] = await core.ProbeAsync(candidates[i], healthUrl, token));

        var measurements = new List<SwitchMeasurement> { new(ActiveId, activeDelay) };
        measurements.AddRange(candidates.Select((id, i) => new SwitchMeasurement(id, delays[i])));
        var speedDue = activeDelay > 0 && settings.CompareDownloadSpeed && now >= _nextSpeedCheck;
        if (speedDue && _previousWinner != null && !candidates.Contains(_previousWinner))
        {
            var delay = await core.ProbeAsync(_previousWinner, healthUrl, ct);
            measurements.Add(new(_previousWinner, delay));
        }
        var healthy = measurements.Skip(1).Where(m => m.Delay > 0).OrderBy(m => m.Delay).ToArray();
        _failedChecks = activeDelay > 0 ? 0 : Math.Min(2, _failedChecks + 1);
        if (_failedChecks >= 2 && await core.ProbeAsync(ActiveId, confirmUrl, ct) > 0)
        {
            _failedChecks = 0;
        }

        bool allFailed = _failedChecks >= 2 && healthy.Length == 0;
        _outageRounds = allFailed ? Math.Min(_outageRounds + 1, 6) : 0;
        while (_switchTimes.TryPeek(out var oldest) && now - oldest >= TimeSpan.FromMinutes(10))
        {
            _switchTimes.Dequeue();
        }
        bool maySwitch = _switchTimes.Count < 3;
        var sinceSwitch = _lastSwitch == TimeSpan.MinValue ? TimeSpan.MaxValue : now - _lastSwitch;
        string? next = null;
        SwitchReason? reason = null;
        if (activeDelay <= 0)
        {
            _previousWinner = null;
            if (_failedChecks >= 2 && maySwitch && sinceSwitch >= TimeSpan.FromSeconds(15))
            {
                next = healthy.FirstOrDefault()?.Id;
                if (next != null) reason = SwitchReason.Recovery;
            }
        }
        else if (speedDue)
        {
            _nextSpeedCheck = now + TimeSpan.FromMinutes(settings.SpeedIntervalMinutes);
            if (healthy.Length > 0 && maySwitch && sinceSwitch >= TimeSpan.FromMinutes(settings.MinimumStayMinutes))
            {
                // Compare the same healthy challenger again next time, even for a large rotating group.
                var challengers = healthy.Take(2).Select(m => m.Id).ToList();
                if (_previousWinner != null && !challengers.Contains(_previousWinner) && healthy.Any(m => m.Id == _previousWinner))
                {
                    challengers[^1] = _previousWinner;
                }
                var activeSpeed = await core.MeasureMbpsAsync(ActiveId, speedUrl, ct);
                if (activeSpeed > 0) measurements[0] = measurements[0] with { Mbps = activeSpeed };
                string? winner = null;
                var best = activeSpeed;
                foreach (var id in challengers.Distinct())
                {
                    if (activeSpeed <= 0) break;
                    var speed = await core.MeasureMbpsAsync(id, speedUrl, ct);
                    var i = measurements.FindIndex(m => m.Id == id);
                    if (i >= 0 && speed > 0) measurements[i] = measurements[i] with { Mbps = speed };
                    if (speed > best && speed - activeSpeed >= 2 && speed >= activeSpeed * (1 + settings.MinimumGainPercent / 100d))
                    {
                        best = speed;
                        winner = id;
                    }
                }
                if (winner != null && winner == _previousWinner)
                {
                    next = winner;
                    reason = SwitchReason.Speed;
                }
                _previousWinner = winner;
            }
            else _previousWinner = null;
        }
        if (!settings.CompareDownloadSpeed) _previousWinner = null;

        ct.ThrowIfCancellationRequested();
        if (next != null)
        {
            await core.SelectAsync(next, ct);
            ActiveId = next;
            _lastSwitch = now;
            _switchTimes.Enqueue(now);
            _failedChecks = 0;
            _previousWinner = null;
        }
        var seconds = settings.HealthIntervalSeconds;
        if (allFailed) seconds = Math.Min(Math.Max(300, seconds), seconds * (1 << _outageRounds));
        return new(TimeSpan.FromSeconds(seconds), allFailed, reason, measurements);
    }
}
