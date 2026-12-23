using EngelsizDPI.Core;

namespace EngelsizDPI.Tests;

/// <summary>Süreç ve sürücü olmadan motor taklidi.</summary>
internal sealed class FakeEngine : IBypassEngine
{
    public List<EngineOptions> Starts { get; } = [];
    public int Stops { get; private set; }
    public bool IsRunning { get; private set; }
    /// <summary>Doluysa başlatma bu hatayla biter.</summary>
    public ErrorHelp? StartError { get; set; }
    public List<string> Conflicts { get; } = [];

    public event EventHandler? UnexpectedExit;

    public Task StartAsync(EngineOptions options, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        IsRunning = false;
        if (StartError is { } help) throw new EngineException(help);
        Starts.Add(options);
        IsRunning = true;
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        Stops++;
        IsRunning = false;
        return Task.CompletedTask;
    }

    public void Crash()
    {
        IsRunning = false;
        UnexpectedExit?.Invoke(this, EventArgs.Empty);
    }

    public void Die() => IsRunning = false;

    public string? LastOutputLine() => null;
    public IReadOnlyList<string> DetectConflicts() => Conflicts;
    public Task RemoveConflictsAsync() { Conflicts.Clear(); return Task.CompletedTask; }
    public void Dispose() { }
}

/// <summary>Ağ olmadan site, DNS ve saat taklidi.</summary>
internal sealed class FakeServices : IConnectionServices
{
    /// <summary>Paketin sonucu; varsayılan hepsi açık.</summary>
    public Func<SitePack, SiteResult> Result { get; set; } = _ => SiteResult.Open;
    /// <summary>Doluysa testler bu görev bitene (ya da iptal edilene) kadar bekler.</summary>
    public TaskCompletionSource? HoldTests { get; set; }
    public Action? OnTest { get; set; }
    public int Tests { get; private set; }

    public List<DnsServer> WorkingDns { get; } = [.. SecureDns.Servers];
    public bool Online { get; set; } = true;
    public string? Network { get; set; }
    public int PinRemovals { get; private set; }
    public List<TimeSpan> Delays { get; } = [];
    public DateTime UtcNow { get; set; } = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    public async Task<Dictionary<SitePack, SiteResult>> TestAsync(IEnumerable<SitePack> packs, CancellationToken ct, Action<SitePack, SiteResult>? found = null)
    {
        Tests++;
        OnTest?.Invoke();
        if (HoldTests is { } hold) await hold.Task.WaitAsync(ct);
        var results = packs.ToDictionary(p => p, Result);
        foreach (var (pack, result) in results) found?.Invoke(pack, result);
        return results;
    }

    public Task<DnsServer?> FindDnsAsync(DnsServer? current, bool fresh, CancellationToken ct) =>
        SecureDns.FindAsync(SecureDns.Servers, current, s => Task.FromResult(WorkingDns.Contains(s)));
    public Task<bool> IsOnlineAsync(CancellationToken ct) => Task.FromResult(Online);
    public Task ApplyPinsAsync(IReadOnlyList<string> names, CancellationToken ct) => Task.CompletedTask;
    public void RemovePins() => PinRemovals++;
    public Task<string?> GetNetworkIdAsync() => Task.FromResult(Network);
    public Task DelayAsync(TimeSpan delay, CancellationToken ct) { Delays.Add(delay); return Task.CompletedTask; }
}
