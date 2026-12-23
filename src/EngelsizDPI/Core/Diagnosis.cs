namespace EngelsizDPI.Core;

public enum DiagnosisLevel { Ok, Warning, Problem }

public sealed record DiagnosisItem(string Title, string Text, DiagnosisLevel Level)
{
    public bool IsOk => Level == DiagnosisLevel.Ok;
    public bool IsProblem => Level == DiagnosisLevel.Problem;
}

/// <param name="Connected">Uygulama bağlı mı (motor çalışıyor mu)?</param>
/// <param name="DnsServer">Yanıt veren güvenli DNS sunucusunun adı.</param>
public sealed record DiagnosisInput(
    bool Online, bool DnsEnabled, string? DnsServer, bool Connected, string? EngineError, string? Conflicts,
    IReadOnlyList<(string Name, SiteResult Result)> Sites);

/// <summary>"Sorunu bul": ölçümleri sade dille açıklar (yan etkisiz).</summary>
public static class Diagnosis
{
    public static IReadOnlyList<DiagnosisItem> Explain(DiagnosisInput x)
    {
        if (!x.Online)
            return
            [
                new("İnternet", "İnternet bağlantınız yok. Modemi ve Wi-Fi'ı kontrol edin; internet gelince uygulama kendiliğinden düzelir.",
                    DiagnosisLevel.Problem),
            ];

        var items = new List<DiagnosisItem> { new("İnternet", "Çalışıyor.", DiagnosisLevel.Ok) };

        items.Add(!x.DnsEnabled
            ? new("DNS", "Güvenli DNS kapalı. Siteler açılmıyorsa Ayarlar > Bağlantı'dan açın.", DiagnosisLevel.Warning)
            : x.DnsServer is { } dns
                ? new("DNS", $"Güvenli DNS çalışıyor ({dns}).", DiagnosisLevel.Ok)
                : new("DNS", "Güvenli DNS sunucularına ulaşılamıyor; normal DNS kullanılıyor. Engelli siteler açılmayabilir, sunucu düzelince geri geçilir.",
                    DiagnosisLevel.Warning));

        items.Add(x.EngineError is { } error
            ? new("Bağlantı motoru", error, DiagnosisLevel.Problem)
            : x.Connected
                ? new("Bağlantı motoru", "Çalışıyor.", DiagnosisLevel.Ok)
                : new("Bağlantı motoru", "Şu an kapalı. Engelli siteler ancak bağlanınca açılır.", DiagnosisLevel.Warning));

        if (x.Conflicts is { } conflicts)
            items.Add(new("Çakışan program", conflicts + " Ana ekrandaki \"Düzelt\" düğmesi kaldırır.", DiagnosisLevel.Problem));

        items.AddRange(x.Sites.Select(s => new DiagnosisItem(s.Name, ExplainSite(s.Result, x.Connected),
            s.Result == SiteResult.Open ? DiagnosisLevel.Ok : x.Connected ? DiagnosisLevel.Problem : DiagnosisLevel.Warning)));
        return items;
    }

    private static string ExplainSite(SiteResult result, bool connected) => result switch
    {
        SiteResult.Open => "Açılıyor.",
        SiteResult.Reset => connected
            ? "Operatör hâlâ engelliyor. \"Otomatik bul\" ile başka bir yöntem deneyin."
            : "Operatör engelliyor. Bağlanınca açılması gerekir.",
        SiteResult.Timeout => "Hiç yanıt vermiyor. Adresinden (IP) engellenmiş olabilir; öyleyse yalnızca VPN açar.",
        SiteResult.NameNotFound => "Adresi bulunamadı. Yazımını ve Güvenli DNS ayarını kontrol edin.",
        SiteResult.BadCertificate => "Güvenlik sertifikası uymuyor. Bilgisayarın saatini kontrol edin; Güvenli DNS kapalıysa açın.",
        _ => "Bağlanılamadı. Birazdan yeniden deneyin.",
    };

    /// <summary>Listenin üstündeki tek cümlelik sonuç.</summary>
    public static string Summary(IReadOnlyList<DiagnosisItem> items) =>
        items.FirstOrDefault(i => i.IsProblem) is { } problem ? $"Sorun bulundu: {problem.Title}"
        : items.Any(i => !i.IsOk) ? "Dikkat edilecek bir şey var"
        : "Her şey yolunda görünüyor";
}
