namespace ServiceLib.ViewModels;

public enum TunTestState { Untested, Testing, Passed, Failed }

internal readonly record struct TunTarget(long Generation, long Network, int Port, string? Profile);

// Owned by the desktop status bar. No background probe or per-profile result
// can confirm a tunnel. Even restarting the same profile changes its generation.
internal sealed class ManualTunTest
{
    private TunTarget? _target;
    private CancellationTokenSource? _pending;
    public TunTestState State { get; private set; }

    public TunTestState Observe(TunTarget? target)
    {
        if (_target == target) return State;
        var previous = _pending;
        _pending = null;
        _target = target;
        State = TunTestState.Untested;
        previous?.Cancel();
        return State;
    }

    public async Task<bool> RunAsync(Func<TunTarget?> current, Func<bool> pathsReady,
        Func<int, CancellationToken, Task<int>> latency, Action changed)
    {
        if (current() is not { } target || _pending != null) return false;
        using var request = new CancellationTokenSource();
        _pending = request;
        _target = target;
        State = TunTestState.Testing;
        var success = false;
        try
        {
            changed();
            success = pathsReady() && current() == target && !request.IsCancellationRequested
                && await latency(target.Port, request.Token) > 0 && !request.IsCancellationRequested && pathsReady();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) { Logging.SaveLog(nameof(ManualTunTest), ex); }
        finally
        {
            if (_pending == request) _pending = null;
        }
        if (request.IsCancellationRequested) return false;
        var latest = current();
        Observe(latest);
        if (latest == target) State = success ? TunTestState.Passed : TunTestState.Failed;
        changed();
        return latest == target;
    }
}
