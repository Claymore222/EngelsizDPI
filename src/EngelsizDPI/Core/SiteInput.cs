namespace EngelsizDPI.Core;

/// <param name="Domains">Geçerli, tekrarsız alan adları.</param>
/// <param name="Invalid">Alan adına benzemeyen parçalar.</param>
public sealed record SiteInputResult(IReadOnlyList<string> Domains, IReadOnlyList<string> Invalid);

/// <summary>Kullanıcının yazdığı ya da yapıştırdığı site adreslerini ayıklar.</summary>
public static class SiteInput
{
    /// <summary>Birden fazla adres satır, boşluk, virgül ya da noktalı virgülle ayrılabilir.</summary>
    public static SiteInputResult Parse(string text)
    {
        List<string> domains = [], invalid = [];
        foreach (var part in text.Split([' ', '\t', '\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (Normalize(part) is not { } domain) invalid.Add(part);
            else if (!domains.Contains(domain)) domains.Add(domain);
        }
        return new(domains, invalid);
    }

    /// <summary>"https://www.Reddit.com/r/x" gibi girdileri "reddit.com" haline getirir.</summary>
    public static string? Normalize(string input)
    {
        var s = input.Trim().ToLowerInvariant();
        if (s.Length == 0) return null;
        if (!s.Contains("://")) s = "http://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri) || uri.HostNameType != UriHostNameType.Dns) return null;

        var host = uri.IdnHost;
        if (host.StartsWith("www.")) host = host[4..];
        return SitePacks.IsValidDomain(host) ? host : null;
    }
}
