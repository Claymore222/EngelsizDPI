using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace EngelsizDPI.Core;

/// <summary>
/// Bazı adlar bu hatlarda UDP DNS ile hiç çözülmüyor: ör. Roblox'un avatar/küçük resim adresi tr.rbxcdn.com,
/// Yandex dahil denenen bütün UDP sunucularında boş yanıt veriyor (TCP ve DoH ile çözülüyor). Studio ve site
/// bu adresten resim istediği için görseller gelmiyordu.
///
/// Paketlerdeki "pin" adları bağlanınca DNS-over-HTTPS (Cloudflare, olmazsa Google; IP ile, DNS'e gerek yok) ile
/// çözülür ve hosts dosyasında yalnızca bu uygulamanın işaretli bölümüne yazılır. Bölüm sağlık denetimlerinde
/// yenilenir, bağlantı kesilince silinir; hosts dosyasının geri kalanına dokunulmaz.
/// </summary>
public static partial class DnsPins
{
    public const string BeginMarker = "# >>> EngelsizDPI (otomatik eklenir, elle düzenlemeyin)";
    public const string EndMarker = "# <<< EngelsizDPI";

    private static readonly string[] DohUrls =
    [
        "https://1.1.1.1/dns-query?type=A&name=",
        "https://8.8.8.8/resolve?type=A&name=",
    ];

    private static readonly HttpClient Http = CreateClient();
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static string HostsFile => Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");

    /// <summary>Adları çözer ve hosts bölümünü günceller. Çözülemeyen ad için eski kayıt korunur; iptal dışında hata fırlatmaz.</summary>
    public static async Task ApplyAsync(IReadOnlyList<string> names, CancellationToken ct = default)
    {
        // ConfigureAwait(false): kapanışta Remove() bu kilidi arayüz iş parçacığında bekleyebilir.
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var previous = ParseBlock(ReadHosts());
            var entries = new List<(string Ip, string Name)>();
            foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var old = previous.Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Ip).ToList();
                var ips = ChooseIps(old, await ResolveAsync(name, ct).ConfigureAwait(false));
                if (ips.Count == 0) Log.Write($"DNS onarımı: {name} çözülemedi");
                entries.AddRange(ips.Select(ip => (ip, name)));
            }
            ct.ThrowIfCancellationRequested();
            Write(entries);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            Log.Write("DNS onarımı uygulanamadı: " + e.Message);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// Yazılı adresler hâlâ geçerliyse onlar kalır. CDN'ler adresleri her yanıtta karışık sırayla verir; ilk ikisi
    /// alınsaydı hosts dosyası her denetimde boşuna yeniden yazılırdı.
    /// </summary>
    public static List<string> ChooseIps(IReadOnlyList<string> old, IReadOnlyList<string> resolved)
    {
        if (resolved.Count == 0 || (old.Count > 0 && old.All(resolved.Contains))) return old.ToList();
        return resolved.Take(2).ToList();
    }

    /// <summary>
    /// Uygulamanın hosts bölümünü kaldırır. Hata fırlatmaz. Kapanışta çağrıldığı için sınırsız beklemez; silinemezse
    /// bölüm bir sonraki açılışta temizlenir.
    /// </summary>
    public static void Remove()
    {
        if (!Gate.Wait(TimeSpan.FromSeconds(3))) return;
        try { Write([]); }
        catch (Exception e) { Log.Write("DNS onarımı kaldırılamadı: " + e.Message); }
        finally { Gate.Release(); }
    }

    private static void Write(IReadOnlyList<(string Ip, string Name)> entries)
    {
        var original = ReadHosts();
        var updated = ReplaceBlock(original, entries);
        if (updated == original) return;
        File.WriteAllText(HostsFile, updated, HostsEncoding);
        try { DnsFlushResolverCache(); } catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        Log.Write(entries.Count == 0 ? "DNS onarımı kaldırıldı" :
            "DNS onarımı: " + string.Join(", ", entries.Select(e => $"{e.Name}={e.Ip}")));
    }

    /// <summary>
    /// Latin1 her baytı bir karaktere eşler: dosya hangi kodlamada olursa olsun kullanıcının satırları bayt bayt aynı
    /// kalır. UTF-8 ile okunsaydı ANSI kaydedilmiş dosyadaki Türkçe karakterler bozulurdu.
    /// </summary>
    private static readonly Encoding HostsEncoding = Encoding.Latin1;

    /// <summary>İşaret satırı dosyada UTF-8 olarak durur (önceki sürümler de böyle yazdı ve böyle arar).</summary>
    private static readonly string BeginLine = HostsEncoding.GetString(Encoding.UTF8.GetBytes(BeginMarker));

    // Türkçe karaktersiz ön ekle aranır; metin hangi kodlamayla okunmuş olursa olsun bulunur.
    private static bool IsBegin(string line) => line.Trim().StartsWith("# >>> EngelsizDPI", StringComparison.Ordinal);
    private static bool IsEnd(string line) => line.Trim().StartsWith(EndMarker, StringComparison.Ordinal);

    private static string ReadHosts() => File.Exists(HostsFile) ? File.ReadAllText(HostsFile, HostsEncoding) : "";

    /// <summary>Metindeki uygulama bölümünü verilen kayıtlarla değiştirir (kayıt yoksa bölümü siler).</summary>
    public static string ReplaceBlock(string hosts, IReadOnlyList<(string Ip, string Name)> entries)
    {
        var newline = hosts.Contains("\r\n") || hosts.Length == 0 ? "\r\n" : "\n";
        var lines = hosts.Replace("\r\n", "\n").Split('\n').ToList();
        var found = false;
        for (var start = lines.FindIndex(IsBegin); start >= 0; start = lines.FindIndex(IsBegin))
        {
            found = true;
            var next = start + 1;
            while (next < lines.Count && TryParseEntry(lines[next], out _)) next++;
            // Bitiş işareti elle silinmişse yalnızca bizim biçimimizdeki satırlar gider, kullanıcının satırları kalır.
            if (next < lines.Count && IsEnd(lines[next])) next++;
            lines.RemoveRange(start, next - start);
            // Bölümden önce bizim eklediğimiz boş satır.
            if (start > 0 && lines[start - 1].Trim() == "") lines.RemoveAt(start - 1);
        }
        if (entries.Count == 0 && !found) return hosts;
        while (lines.Count > 0 && lines[^1].Trim() == "") lines.RemoveAt(lines.Count - 1);

        if (entries.Count > 0)
        {
            if (lines.Count > 0) lines.Add("");
            lines.Add(BeginLine);
            lines.AddRange(entries.Select(e => $"{e.Ip} {e.Name}"));
            lines.Add(EndMarker);
        }
        return lines.Count == 0 ? "" : string.Join(newline, lines) + newline;
    }

    private static bool TryParseEntry(string line, out (string Ip, string Name) entry)
    {
        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var ok = parts.Length == 2 && IPAddress.TryParse(parts[0], out _) && SitePacks.IsValidDomain(parts[1]);
        entry = ok ? (parts[0], parts[1]) : default;
        return ok;
    }

    /// <summary>Uygulama bölümündeki kayıtlar.</summary>
    public static List<(string Ip, string Name)> ParseBlock(string hosts) =>
        hosts.Replace("\r\n", "\n").Split('\n')
            .SkipWhile(l => !IsBegin(l)).Skip(1)
            .TakeWhile(l => TryParseEntry(l, out _))
            .Select(l => { TryParseEntry(l, out var e); return e; })
            .ToList();

    private static async Task<List<string>> ResolveAsync(string name, CancellationToken ct)
    {
        foreach (var url in DohUrls)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var json = await Http.GetStringAsync(url + Uri.EscapeDataString(name), timeout.Token).ConfigureAwait(false);
                var ips = ParseDohAnswer(json);
                if (ips.Count > 0) return ips;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException && !ct.IsCancellationRequested)
            {
                // Sonraki sağlayıcı denenir.
            }
        }
        return [];
    }

    /// <summary>DoH JSON yanıtındaki A kayıtları.</summary>
    public static List<string> ParseDohAnswer(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var ips = new List<string>();
        if (!doc.RootElement.TryGetProperty("Status", out var status) || status.GetInt32() != 0) return ips;
        if (!doc.RootElement.TryGetProperty("Answer", out var answers) || answers.ValueKind != JsonValueKind.Array) return ips;
        foreach (var a in answers.EnumerateArray())
        {
            if (a.TryGetProperty("type", out var type) && type.GetInt32() == 1 &&
                a.TryGetProperty("data", out var data) && IPAddress.TryParse(data.GetString(), out var ip) &&
                ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            {
                ips.Add(ip.ToString());
            }
        }
        return ips;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dns-json"));
        return client;
    }

    [LibraryImport("dnsapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DnsFlushResolverCache();
}
