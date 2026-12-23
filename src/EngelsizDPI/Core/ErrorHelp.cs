using System.ComponentModel;

namespace EngelsizDPI.Core;

/// <summary>Kullanıcıya gösterilen hata: kısa başlık ve "Ne yapmalıyım?" deyince açılan adımlar.</summary>
/// <param name="Title">Ne oldu; tek kısa cümle, teknik terim yok.</param>
/// <param name="Steps">Sırayla yapılacaklar.</param>
/// <param name="Detail">Sorun bildirirken işe yarayan teknik ayrıntı (hata kodu, son çıktı).</param>
public sealed record ErrorHelp(string Title, IReadOnlyList<string> Steps, string? Detail = null)
{
    /// <summary>WFP: "nesne kullanımda" (FWP_E_IN_USE, 0x8032000A).</summary>
    internal const int FilterInUse = unchecked((int)0x8032000A);

    private const string Restart = "Açık işlerinizi kaydedip bilgisayarı yeniden başlatın.";
    private const string StillFailing = "Düzelmezse Ayarlar > Yardım'daki \"Sorun bildir\" ile bize yazın.";

    private static readonly string Exclude = $"Antivirüs kullanıyorsanız şu klasörü istisnalarına ekleyin:\n{AppPaths.EngineDir}";

    public string StepsText => string.Join("\n", Steps.Select((s, i) => $"{i + 1}. {s}"));

    public override string ToString() => Detail is null ? Title : $"{Title} ({Detail})";

    /// <summary>WinDivert sürücüsü ya da ağ filtresi açılamadı (Windows hata kodu).</summary>
    public static ErrorHelp ForDriver(int code)
    {
        var (title, steps) = Describe(code);
        return new(title, [.. steps, StillFailing], $"hata kodu {FormatCode(code)}");
    }

    private static (string, string[]) Describe(int code) => code switch
    {
        2 or 3 => ("Bağlantı için gereken bir dosya eksik.",
        [
            "Antivirüs programınızın karantinasına bakın; WinDivert ya da goodbyedpi varsa geri yükleyin.",
            Exclude,
            "Tekrar bağlanın.",
        ]),
        5 => ("Yönetici izni yok.", ["Uygulamadan çıkıp yeniden açın.", "Windows izin isterse Evet deyin."]),
        577 or 1275 => ("Bir güvenlik programı bağlantıyı engelledi.",
        [
            "GoodbyeDPI, zapret ya da benzeri başka bir araç açıksa kapatın.",
            Exclude,
            Restart,
        ]),
        654 => ("Önceki bağlantı tam kapanmamış.", [Restart, "Açılınca tekrar bağlanın."]),
        1058 or 1060 or 1072 => ("Önceki bağlantı hâlâ kapanıyor.", ["10 saniye bekleyip tekrar bağlanın.", "Yine olmazsa bilgisayarı yeniden başlatın."]),
        FilterInUse => ("Windows ağ filtresi açılamadı.",
            [Restart, "Açılınca tekrar bağlanın. Uygulamayı kapatıp açmak çoğunlukla yetmez."]),
        1753 => ("Windows'un ağ filtreleme servisi kapalı.",
        [
            "Başlat menüsüne \"Hizmetler\" yazıp açın.",
            "\"Temel Filtreleme Altyapısı\"nı bulun; başlangıç türünü Otomatik yapıp Başlat deyin.",
            "Tekrar bağlanın.",
        ]),
        _ => ($"Ağ sürücüsü açılamadı: {new Win32Exception(code).Message}", ["Tekrar bağlanmayı deneyin.", Restart]),
    };

    public static ErrorHelp FilterMissing { get; } =
        new("Windows ağ filtresi açılamadı.", ["Tekrar bağlanmayı deneyin.", Restart, StillFailing]);

    public static ErrorHelp EngineExited(string? output) =>
        new("Bağlantı motoru kapandı.",
        [
            "Tekrar bağlanmayı deneyin.",
            "Ayarlar > Yardım'da \"Sorunu bul\"a basın; çakışan bir program varsa gösterir.",
            Exclude,
            StillFailing,
        ], output);

    public static ErrorHelp Unexpected(Exception e) =>
        new("Beklenmeyen bir hata oldu.", ["Tekrar bağlanmayı deneyin.", Restart, StillFailing], e.Message);

    /// <summary>Bağlantı var ama bazı siteler açılmıyor.</summary>
    /// <param name="ipBlocked">Hiç yanıt vermeyen siteler; büyük ihtimalle adresinden (IP) engelli.</param>
    public static ErrorHelp SitesClosed(IReadOnlyList<string> closed, IReadOnlyList<string> ipBlocked)
    {
        var steps = new List<string>
        {
            "\"Çözüm bul\"a basın; bütün yöntemleri dener ve sizde çalışanı seçer.",
            "Siteyi tarayıcıda da deneyin. Discord uygulaması için Discord'u tepsiden de kapatıp yeniden açın.",
        };
        if (ipBlocked.Count > 0)
            steps.Add($"{string.Join(", ", ipBlocked)} hiç yanıt vermiyor. Adresinden engellenmiş olabilir; öyleyse yalnızca VPN açar.");
        steps.Add(StillFailing);
        return new($"{string.Join(", ", closed)} açılmadı.", steps);
    }

    /// <summary>Hata kodunu Windows belgelerinde arandığı biçimde yazar: küçük kodlar onluk, HRESULT'lar onaltılık.</summary>
    public static string FormatCode(int code) => code < 0 ? $"0x{code:X8}" : code.ToString();
}
