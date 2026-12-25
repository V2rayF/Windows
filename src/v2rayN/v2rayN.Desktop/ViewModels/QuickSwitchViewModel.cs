using v2rayN.Desktop.Common;
using static v2rayN.Desktop.Common.QuickSwitchCountry;

namespace v2rayN.Desktop.ViewModels;

public sealed class QuickSwitchViewModel(IQuickSwitchHost host)
{
    private List<QuickServer> _servers = [];
    private readonly Dictionary<string, QuickServer> _results = [];
    private readonly Dictionary<string, int> _uses = [];
    private CancellationTokenSource? _test;
    private CancellationTokenSource? _probe;
    private DateTime _sampled;
    private DateTime _checked;
    private bool _tested;
    private bool _loading;
    private string? _error;

    public event Action? Changed;
    public string Country { get; private set; } = host.LastCountry;
    public IReadOnlyList<string> Pins { get; private set; } = host.PinnedCountries;
    public string? PinError { get; private set; }
    public QuickRoute Route { get; private set; } = host.Route;
    public bool Measuring => _test != null;
    public bool Switching { get; private set; }
    public bool Locked => Switching || _loading;
    public bool Download { get; private set; }
    public bool Checking => _probe != null;
    public int? ActiveDelay { get; private set; }
    public string? ActiveCountry => _servers.Find(p => p.Id == Route.Id)?.Country;
    public bool Fresh => _tested && DateTime.UtcNow - _sampled < TimeSpan.FromMinutes(3);
    public bool CanDownload => !Locked && (Measuring ? !Download : Fresh) && Ranked(false).Any();
    public bool HasServers => _servers.Count > 0;
    public string[] Countries { get; private set; } = [];
    public IReadOnlyList<QuickServer> Top
    {
        get
        {
            var rows = Ranked(Download).Take(3).ToList();
            if (!Measuring || rows.Count == 3) return rows;
            // Until responses arrive, leave the existing choices usable without
            // presenting a saved measurement as part of this test.
            var pending = Download
                ? Ranked(false).Take(3).Where(p => p.Speed <= 0)
                : Saved().Where(p => !_results.ContainsKey(p.Id)).Select(p => p with { Delay = 0 });
            rows.AddRange(pending.Take(3 - rows.Count));
            return rows;
        }
    }
    public static string Text(string en, string fa) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? fa : en;

    private IEnumerable<QuickServer> Candidates => _servers.Where(p => Country == All || p.Country == Country);
    private IEnumerable<QuickServer> Saved() => Candidates.OrderBy(p => p.Delay <= 0 ? int.MaxValue : p.Delay);
    private IEnumerable<QuickServer> Ranked(bool speed)
    {
        if (!_tested) return Saved();
        var valid = _results.Values.Where(p => p.Delay > 0);
        return speed ? valid.Where(p => p.Speed > 0).OrderByDescending(p => p.Speed).ThenBy(p => p.Delay)
            : valid.OrderBy(p => p.Delay).ThenBy(p => p.Name);
    }

    public string Summary
    {
        get
        {
            if (_error != null) return _error;
            if (_loading) return Text("Loading…", "در حال بارگذاری…");
            if (Switching) return Text("Switching…", "در حال تغییر…");
            if (!HasServers) return ShellStrings.NoServers;
            if (Measuring) return Download ? Text("Testing download…", "تست دانلود…")
                : Text($"Testing · {_results.Count} of {Candidates.Count()}", $"تست  \u200e{_results.Count}/{Candidates.Count()}");
            if (!Fresh) return Text("Saved · Retest", "ذخیره‌شده · تست مجدد");
            if (Download) return Text("Top picks · MB/s", "برترین‌ها · MB/s");
            var good = _results.Values.Count(r => r.Delay > 0);
            return Text($"{good} of {Candidates.Count()} responded", $"پاسخ‌ها  \u200e{good}/{Candidates.Count()}");
        }
    }

    public async Task LoadAsync()
    {
        Poll();
        if (Locked || Measuring) return;
        _loading = true;
        _error = null;
        Changed?.Invoke();
        try
        {
            var next = await host.LoadAsync();
            if (!_servers.Select(p => (p.Id, p.Name, p.Country)).SequenceEqual(next.Select(p => (p.Id, p.Name, p.Country))))
                ResetResults();
            _servers = next;
            IndexCountries();
        }
        catch (Exception ex) { Fail(ex); }
        finally { _loading = false; Changed?.Invoke(); }
    }

    private void IndexCountries()
    {
        Countries = _servers.GroupBy(p => p.Country).OrderBy(g => g.Key == Unknown)
            .ThenByDescending(g => _uses.GetValueOrDefault(g.Key))
            .ThenByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key).ToArray();
        if (!Countries.Contains(Country)) Country = All;
    }

    public bool CanPin(string code) => Pins.Contains(code) ||
        Pins.Count < ShortcutLimit && IsCountry(code) && Countries.Contains(code);

    public void TogglePin(string code)
    {
        if (!CanPin(code)) return;
        var next = Pins.Contains(code) ? Pins.Where(c => c != code).ToArray() : Pins.Append(code).ToArray();
        try
        {
            host.PinnedCountries = next;
            Pins = next;
            PinError = null;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(TogglePin), ex);
            PinError = Text("Could not save pins", "سنجاق‌ها ذخیره نشدند");
        }
        Changed?.Invoke();
    }

    public string[] Shortcuts(IEnumerable<string> visible)
    {
        // Missing countries keep their saved pin but lend the space to an available shortcut.
        var fixedCodes = Pins.Where(Countries.Contains).ToList();
        var automatic = visible.Where(Countries.Contains).Concat(Countries).Except(fixedCodes)
            .Take(ShortcutLimit - fixedCodes.Count).ToList();
        if (Country != All && !fixedCodes.Contains(Country) && !automatic.Contains(Country) && automatic.Count > 0)
        {
            var replace = automatic.MaxBy(code => Array.IndexOf(Countries, code))!;
            automatic[automatic.IndexOf(replace)] = Country;
        }
        return fixedCodes.Concat(automatic).ToArray();
    }

    private void CorrectCountry(string id, string code)
    {
        var index = _servers.FindIndex(p => p.Id == id);
        if (index < 0 || _servers[index].Country == code) return;
        _servers[index] = _servers[index] with { Country = code };
        var selected = Country;
        if (_results.TryGetValue(id, out var measured))
        {
            if (selected == All || selected == code) _results[id] = measured with { Country = code };
            else _results.Remove(id);
        }
        IndexCountries();
        if (Country != selected) _test?.Cancel();
        Changed?.Invoke();
    }

    private void ResetResults()
    {
        _tested = false;
        _results.Clear();
        Download = false;
    }

    private void Fail(Exception ex)
    {
        Logging.SaveLog(nameof(QuickSwitchViewModel), ex);
        _error = Text("Action failed", "عملیات ناموفق بود");
    }

    public void Poll()
    {
        var next = host.Route;
        var networkChanged = Route.Network != next.Network;
        var changed = next != Route;
        if (networkChanged)
        {
            _test?.Cancel();
            ResetResults();
            _error = Text("Network changed", "شبکه تغییر کرد");
        }
        if (networkChanged || next.Id != Route.Id || !next.Running || !next.Ready ||
            DateTime.UtcNow - _checked >= TimeSpan.FromMinutes(3) && ActiveDelay.HasValue)
        {
            changed |= ActiveDelay.HasValue;
            ActiveDelay = null;
            _probe?.Cancel();
        }
        Route = next;
        if (_tested && !Measuring && !Fresh && _sampled != default)
        {
            _sampled = default;
            changed = true;
        }
        if (changed) Changed?.Invoke();
    }

    public async Task SelectAsync(string code)
    {
        if (Locked || (code != All && !Countries.Contains(code))) return;
        host.LastCountry = Country = code;
        if (code != All)
        {
            _uses[code] = _uses.GetValueOrDefault(code) + 1;
            IndexCountries();
        }
        await TestAsync();
    }

    public void Cancel()
    {
        _test?.Cancel();
        _probe?.Cancel();
    }

    private async Task CheckActiveAsync()
    {
        Poll();
        if (!Route.Running || !Route.Ready) return;
        _probe?.Cancel();
        using var cts = new CancellationTokenSource();
        _probe = cts;
        ActiveDelay = null;
        Changed?.Invoke();
        try
        {
            var delay = await host.ProbeAsync(cts.Token);
            Poll();
            if (!cts.IsCancellationRequested)
            {
                _checked = DateTime.UtcNow;
                ActiveDelay = delay;
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex) { Logging.SaveLog(nameof(CheckActiveAsync), ex); }
        finally
        {
            if (_probe == cts) _probe = null;
            Changed?.Invoke();
        }
    }

    public async Task TestAsync(bool download = false)
    {
        Poll();
        if (Locked || download && !CanDownload) return;
        // Retire the old batch before cancellation, even if cancellation runs
        // its continuation synchronously. Only the new batch owns the display.
        var previous = _test;
        _test = null;
        previous?.Cancel();
        _error = null;
        if (!download)
        {
            ResetResults();
            _sampled = default;
        }
        else if (_sampled == default) _sampled = DateTime.UtcNow;
        var pool = (download ? Ranked(false).Take(3) : Candidates).ToDictionary(p => p.Id);
        if (pool.Count == 0) { await CheckActiveAsync(); return; }

        using var cts = new CancellationTokenSource();
        _test = cts;
        Download = download;
        _tested = true;
        var network = Route.Network;
        if (!download) _ = CheckActiveAsync();
        else
        {
            foreach (var p in pool.Values) _results[p.Id] = p with { Speed = 0 };
        }
        Changed?.Invoke();
        try
        {
            await host.MeasureAsync(pool.Keys.ToArray(), download, result =>
            {
                if (_test != cts || cts.IsCancellationRequested || result.NetworkVersion != network ||
                    result.IndexId == null || !pool.TryGetValue(result.IndexId, out var item)) return;
                if (!string.IsNullOrEmpty(result.IpInfo))
                {
                    var code = Detect(result.IpInfo, null);
                    if (code != Unknown && code != item.Country)
                    {
                        pool[item.Id] = item with { Country = code };
                        CorrectCountry(item.Id, code);
                    }
                    return;
                }
                if (Country != All && Country != item.Country) return;
                // UI progress strings and previous runs are never eligible for a new ranking.
                if (int.TryParse(result.Delay, out var delay))
                    _results[item.Id] = item with { Delay = delay, Speed = 0 };
                else if (download && decimal.TryParse(result.Speed, out var speed) && speed > 0)
                    _results[item.Id] = _results[item.Id] with { Speed = speed };
                else return;
                Changed?.Invoke();
            }, cts.Token);
            if (_test != cts) return;
            Poll();
            if (!download) _sampled = DateTime.UtcNow;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_test == cts) { ResetResults(); Fail(ex); }
        }
        finally
        {
            if (_test == cts)
            {
                if (cts.IsCancellationRequested)
                {
                    if (_results.Values.Any(p => p.Delay > 0))
                    {
                        Download = false;
                        if (_sampled == default) _sampled = DateTime.UtcNow;
                    }
                    else ResetResults();
                    _error ??= Text("Test cancelled", "تست لغو شد");
                }
                _test = null;
                Changed?.Invoke();
            }
        }
    }

    public void ShowLatency()
    {
        if (Locked) return;
        if (Download && Measuring)
        {
            var running = _test;
            _test = null;
            running?.Cancel();
        }
        Download = false;
        Changed?.Invoke();
    }

    public void SetProxy(ESysProxyType mode)
    {
        try { host.SetProxy(mode); Poll(); }
        catch (Exception ex) { Fail(ex); Changed?.Invoke(); }
    }

    public async Task SwitchAsync(string id)
    {
        Poll();
        if (Locked || !Route.Ready || !Top.Any(p => p.Id == id)) return;
        Switching = true;
        _probe?.Cancel();
        ActiveDelay = null;
        _error = null;
        Changed?.Invoke();
        try
        {
            await host.SwitchAsync(id);
            // SetDefaultServer queues a reload. Only the running core confirms the change.
            for (var i = 0; i < 150; i++)
            {
                Poll();
                if (Route.Ready && Route.Running && Route.Id == id)
                {
                    _ = CheckActiveAsync();
                    return;
                }
                await Task.Delay(100);
            }
            _error = Text("Switch unconfirmed", "تغییر تأیید نشد");
        }
        catch (Exception ex) { Fail(ex); }
        finally { Switching = false; Changed?.Invoke(); }
    }
}
