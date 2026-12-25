namespace ServiceLib.Manager;

internal sealed class SwitchProtectionException(string message, Exception? inner = null)
    : InvalidOperationException(message, inner);

/// <summary>
/// The desktop reload semaphore serializes replacements. A block spans retries
/// and queued reloads, including the gap between TUN and a group runtime.
/// No timeout, failed start or cancellation is permission to reconnect directly.
/// </summary>
internal sealed class ConnectionSwitchGuard(Func<IDisposable> install)
{
    private volatile IDisposable? _block;
    public bool Blocked => _block != null;
    public bool ProxyPending { get; private set; }

    public void BeforeStop(bool hasCore, bool tun, ESysProxyType mode, bool standardUser = false)
    {
        ProxyPending = false;
        if (!hasCore || (!tun && mode is not (ESysProxyType.ForcedChange or ESysProxyType.Pac))) return;
        // A standard process keeps Windows pointed at the local proxy during replacement.
        // Still check the new listener and proxy, but never report a machine-wide block.
        if (standardUser && !tun && !Blocked)
        {
            ProxyPending = true;
            return;
        }
        try { _block ??= install(); }
        catch (Exception e) { throw new SwitchProtectionException($"Windows Filtering Platform: {e.Message}", e); }
    }

    public async Task<bool> CompleteAsync(Func<bool> superseded, Func<bool> alive,
        Func<CancellationToken, Task<bool>> listener, Func<bool> routes, Func<bool> proxy,
        TimeSpan timeout)
    {
        using var deadline = new CancellationTokenSource(timeout);
        var failure = "SOCKS5";
        var confirmed = false;
        while (!deadline.IsCancellationRequested)
        {
            if (superseded()) return false;
            if (!alive()) throw new SwitchProtectionException(ResUI.FailedToRunCore);
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
            attempt.CancelAfter(TimeSpan.FromMilliseconds(500));
            var ready = false;
            try
            {
                failure = "SOCKS5";
                if (await listener(attempt.Token))
                {
                    failure = "TUN";
                    if (routes())
                    {
                        failure = "Windows proxy";
                        if (proxy() && alive() && !deadline.IsCancellationRequested)
                        {
                            if (superseded()) return false;
                            // Recheck the process, listener and routing together after
                            // startup. A single success can precede a fatal core error.
                            if (confirmed)
                            {
                                Disconnect();
                                return true;
                            }
                            ready = true;
                        }
                    }
                }
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or NetworkInformationException)
            {
                // The listener or adapter may still be starting.
            }
            confirmed = ready;
            await Task.Delay(ready ? 250 : 100);
        }
        throw new SwitchProtectionException($"{failure} · {ResUI.OperationFailed}");
    }

    public void Disconnect()
    {
        ProxyPending = false;
        _block?.Dispose();
        _block = null;
    }
}
