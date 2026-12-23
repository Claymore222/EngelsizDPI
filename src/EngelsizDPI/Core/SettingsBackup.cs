using System.Text.Json;

namespace EngelsizDPI.Core;

/// <summary>
/// Ayar yedeği. Dosya başka bir bilgisayardan ya da internetten gelebileceği için içindeki her alan doğrulanır;
/// geçersiz dosya mevcut ayarları değiştirmez. Ağ kimlikleri bu bilgisayara özel olduğu için yedeğe girmez.
/// </summary>
public static class SettingsBackup
{
    public const string DefaultFileName = "EngelsizDPI-ayarlar.json";
    private const string Marker = "EngelsizDPI ayar yedeği";
    private const int MaxSize = 256 * 1024, MaxSites = 500;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // Türkçe karakterler okunur kalsın.
    };

    private sealed record Backup(
        string? Kind, string? Method, List<string>? EnabledPacks, List<string>? DisabledPacks, List<string>? Sites,
        bool SecureDns = true, bool AllSites = false, bool ConnectOnLaunch = true, bool AutoUpdate = true,
        bool Notifications = true, bool RememberNetworks = true, string? Theme = null,
        List<string>? ClosedSites = null);

    public static string Export(AppSettings s) => JsonSerializer.Serialize(
        new Backup(Marker, s.ProfileId, s.EnabledPacks, s.DisabledPacks ?? [], s.CustomDomains, s.DnsRedirect, s.AllSites,
            s.ConnectOnLaunch, s.AutoUpdate, s.Notifications, s.RememberNetworks, s.Theme, s.DisabledCustomDomains), JsonOptions);

    /// <summary>Yedeği okuyup <paramref name="target"/>'a uygular; geçersizse <see cref="FormatException"/> fırlatır ve hiçbir şeyi değiştirmez.</summary>
    public static void Import(string json, AppSettings target)
    {
        if (json.Length > MaxSize) throw new FormatException("Dosya bir ayar yedeği için çok büyük.");
        Backup? b;
        try { b = JsonSerializer.Deserialize<Backup>(json, JsonOptions); }
        catch (JsonException) { b = null; }
        if (b?.Kind != Marker) throw new FormatException("Bu dosya bir EngelsizDPI ayar yedeği değil.");

        var sites = (b.Sites ?? []).Select(d => (d ?? "").Trim().ToLowerInvariant()).Distinct().ToList();
        if (sites.Count > MaxSites || sites.Any(d => !SitePacks.IsValidDomain(d))) throw new FormatException("Yedekteki site listesi geçersiz.");

        // Bilinmeyen paket kimlikleri zararsızdır (daha yeni bir listeden olabilir); yalnızca boşlar atılır.
        static List<string> Ids(List<string>? ids) => (ids ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct().Take(500).ToList();
        target.EnabledPacks = Ids(b.EnabledPacks);
        target.DisabledPacks = Ids(b.DisabledPacks);
        target.CustomDomains = sites;
        target.DisabledCustomDomains = sites.Intersect(b.ClosedSites ?? []).ToList();
        target.ProfileId = Profiles.ById(b.Method).Id;
        target.DnsRedirect = b.SecureDns;
        target.AllSites = b.AllSites;
        target.ConnectOnLaunch = b.ConnectOnLaunch;
        target.AutoUpdate = b.AutoUpdate;
        target.Notifications = b.Notifications;
        target.RememberNetworks = b.RememberNetworks;
        target.Theme = AppTheme.Normalize(b.Theme);
        // Yöntem başka bir hattan gelmiş olabilir; ilk bağlantıda yeniden doğrulanır.
        target.ProfileConfirmed = false;
        target.NetworkMethods = [];
    }

    /// <summary>Yedek dosyasını okur; büyük dosya belleğe hiç alınmaz.</summary>
    public static string ReadFile(string path)
    {
        if (new FileInfo(path).Length > MaxSize) throw new FormatException("Dosya bir ayar yedeği için çok büyük.");
        return File.ReadAllText(path);
    }
}
