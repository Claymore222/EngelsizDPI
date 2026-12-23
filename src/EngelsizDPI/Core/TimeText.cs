namespace EngelsizDPI.Core;

/// <summary>Süreleri günlük dille yazar.</summary>
public static class TimeText
{
    /// <summary>"3 gün 2 saat", "2 saat 14 dakika", "5 dakika"; bir dakikadan kısaysa null.</summary>
    public static string? Duration(TimeSpan t)
    {
        if (t < TimeSpan.FromMinutes(1)) return null;
        if (t.TotalDays >= 1) return Join((int)t.TotalDays, "gün", t.Hours, "saat");
        return t.TotalHours >= 1 ? Join(t.Hours, "saat", t.Minutes, "dakika") : $"{t.Minutes} dakika";
    }

    private static string Join(int a, string unitA, int b, string unitB) => b == 0 ? $"{a} {unitA}" : $"{a} {unitA} {b} {unitB}";

    /// <summary>"2 saat 14 dakikadır açık"</summary>
    public static string OpenFor(TimeSpan t) => Duration(t) switch
    {
        null => "Az önce bağlandı",
        var d when d.EndsWith("gün") => d + "dür açık",
        var d when d.EndsWith("saat") => d + "tir açık",
        var d => d + "dır açık",
    };

    public static string Ago(TimeSpan t) => Duration(t) is { } d ? d + " önce" : "az önce";

    /// <summary>"14 dakika sonra"; kalan süre yukarı yuvarlanır ki "0 dakika" görünmesin.</summary>
    public static string In(TimeSpan t) => Duration(TimeSpan.FromMinutes(Math.Max(1, Math.Ceiling(t.TotalMinutes)))) + " sonra";
}
