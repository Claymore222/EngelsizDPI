namespace EngelsizDPI.Core;

/// <summary>
/// Bağlantı akışının dış dünyaya (ağ, hosts dosyası) dokunduğu yerler. Ayrı durur ki bağlanma, durdurma ve sağlık
/// denetimi gerçek ağ ve sürücü olmadan test edilebilsin.
/// </summary>
public interface IConnectionServices
{
    /// <param name="found">Her sitenin sonucu çıktıkça çağrılır.</param>
    Task<Dictionary<SitePack, SiteResult>> TestAsync(IEnumerable<SitePack> packs, CancellationToken ct, Action<SitePack, SiteResult>? found = null);
    Task<DnsServer?> FindDnsAsync(DnsServer? current, bool fresh, CancellationToken ct);
    Task<bool> IsOnlineAsync(CancellationToken ct);
    Task ApplyPinsAsync(IReadOnlyList<string> names, CancellationToken ct);
    void RemovePins();
    Task<string?> GetNetworkIdAsync();

    /// <summary>Verilen süre kadar bekler (testlerde hemen döner).</summary>
    Task DelayAsync(TimeSpan delay, CancellationToken ct);
    DateTime UtcNow { get; }
}

public sealed class ConnectionServices : IConnectionServices
{
    public Task<Dictionary<SitePack, SiteResult>> TestAsync(IEnumerable<SitePack> packs, CancellationToken ct, Action<SitePack, SiteResult>? found = null) =>
        ConnectivityTester.TestPacksAsync(packs, found, ct);
    public Task<DnsServer?> FindDnsAsync(DnsServer? current, bool fresh, CancellationToken ct) => SecureDns.FindAsync(current, fresh, ct);
    public Task<bool> IsOnlineAsync(CancellationToken ct) => SecureDns.IsOnlineAsync(ct);
    public Task ApplyPinsAsync(IReadOnlyList<string> names, CancellationToken ct) => DnsPins.ApplyAsync(names, ct);
    public void RemovePins() => DnsPins.Remove();
    public Task<string?> GetNetworkIdAsync() => Task.Run(NetworkIdentity.Current);
    public Task DelayAsync(TimeSpan delay, CancellationToken ct) => Task.Delay(delay, ct);
    public DateTime UtcNow => DateTime.UtcNow;
}
