using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;

namespace EngelsizDPI.Core;

/// <summary>Site testinin sonucu; açılmayan sitenin neden açılmadığı "Sorunu bul"da kullanılır.</summary>
public enum SiteResult
{
    Open,
    /// <summary>Bağlantı kesildi (RST): DPI engeli, başka bir yöntem açabilir.</summary>
    Reset,
    /// <summary>Hiç yanıt yok: çoğunlukla IP engeli, bu uygulama açamaz.</summary>
    Timeout,
    /// <summary>Alan adı çözülemedi.</summary>
    NameNotFound,
    /// <summary>Sertifika siteye ait değil: yanlış adrese gidildi (zehirli DNS) ya da bilgisayarın saati yanlış.</summary>
    BadCertificate,
    Failed,
}

public static class ConnectivityTester
{
    /// <summary>
    /// Adrese TLS bağlantısı kurulup HTTP yanıtı alınabiliyorsa true döner. Yanıtın durum kodu
    /// önemsizdir (403/429 da erişim var demektir); DPI engeli bağlantı sıfırlama, zaman aşımı veya
    /// sahte IP'ye bağlı sertifika hatası olarak görünür.
    /// </summary>
    public static async Task<bool> CanReachAsync(string url, CancellationToken ct = default) =>
        await ProbeAsync(url, ct) == SiteResult.Open;

    /// <inheritdoc cref="CanReachAsync"/>
    public static async Task<SiteResult> ProbeAsync(string url, CancellationToken ct = default)
    {
        // Her testte yeni handler: yöntemler arasında eski (engelsiz ya da engelli) bağlantı yeniden kullanılmasın.
        using var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.Zero,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(5),
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) EngelsizDPI/1.0");

        try
        {
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            return SiteResult.Open;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return Classify(e);
        }
    }

    /// <summary>Hatanın iç nedenlerine bakarak sitenin neden açılmadığını bulur.</summary>
    public static SiteResult Classify(Exception error)
    {
        var certificate = false;
        for (var e = error; e is not null; e = e.InnerException)
        {
            switch (e)
            {
                case SocketException { SocketErrorCode: SocketError.ConnectionReset or SocketError.ConnectionAborted }: return SiteResult.Reset;
                case SocketException { SocketErrorCode: SocketError.TimedOut }: return SiteResult.Timeout;
                case SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain }: return SiteResult.NameNotFound;
                case HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError }: return SiteResult.NameNotFound;
                case OperationCanceledException or TimeoutException: return SiteResult.Timeout;
                case AuthenticationException: certificate = true; break;
            }
        }
        return certificate ? SiteResult.BadCertificate : SiteResult.Failed;
    }

    /// <summary>Siteleri aynı anda dener.</summary>
    /// <param name="found">Her sitenin sonucu çıktıkça, çağıranın iş parçacığında çalışır.</param>
    public static async Task<Dictionary<SitePack, SiteResult>> TestPacksAsync(
        IEnumerable<SitePack> packs, Action<SitePack, SiteResult>? found = null, CancellationToken ct = default)
    {
        var list = packs.ToList();
        var results = await Task.WhenAll(list.Select(async pack =>
        {
            var result = await ProbeAsync(pack.TestUrl, ct);
            found?.Invoke(pack, result);
            return result;
        }));
        return list.Zip(results).ToDictionary(x => x.First, x => x.Second);
    }
}
