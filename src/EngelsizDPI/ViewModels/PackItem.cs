using CommunityToolkit.Mvvm.ComponentModel;
using EngelsizDPI.Core;

namespace EngelsizDPI.ViewModels;

public enum PackStatus { None, Testing, Open, Blocked }

public sealed partial class PackItem(SitePack pack, bool enabled, bool isCustom = false) : ObservableObject
{
    public SitePack Pack { get; } = pack;
    public bool IsCustom { get; } = isCustom;
    public string Name => Pack.Name;
    public string Initial => Pack.Name[..1].ToUpperInvariant();
    public string Subtitle => IsCustom ? "Eklediğiniz site" : Pack.Category;

    /// <summary>Günlükteki adı: kullanıcının eklediği siteler yazılmaz, günlük sorun bildirimine eklenebilir.</summary>
    public string LogName => IsCustom ? "özel site" : Pack.Name;

    [ObservableProperty] private bool _enabled = enabled;

    /// <summary>Az önce eklendi; satırı bir kez parlar.</summary>
    [ObservableProperty] private bool _isNew;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsTesting), nameof(IsBlocked))]
    private PackStatus _status;

    /// <summary>Son testin ayrıntısı (neden açılmadığı).</summary>
    public SiteResult LastResult { get; private set; } = SiteResult.Failed;

    public bool IsOpen => Status == PackStatus.Open;
    public bool IsTesting => Status == PackStatus.Testing;
    public bool IsBlocked => Status == PackStatus.Blocked;

    public void SetResult(SiteResult result)
    {
        LastResult = result;
        Status = result == SiteResult.Open ? PackStatus.Open : PackStatus.Blocked;
    }

    /// <summary>Liste yeniden kurulunca eski satırın test durumunu alır.</summary>
    public void CopyStatus(PackItem old) => (LastResult, Status) = (old.LastResult, old.Status);

    public bool Matches(string query) =>
        query.Length == 0 ||
        Pack.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        Pack.Category.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        Pack.Domains.Any(d => d.Contains(query, StringComparison.OrdinalIgnoreCase));

    public static PackItem Custom(string domain, bool enabled = true) =>
        new(new SitePack("custom:" + domain, domain, "Özel", $"https://{domain}/", [domain]), enabled, isCustom: true);
}

public sealed partial class ScanSuggestion(string domain) : ObservableObject
{
    public string Domain { get; } = domain;
    [ObservableProperty] private bool _selected = true;
}

/// <summary>Otomatik bul sürerken bir yöntemin durumu.</summary>
public sealed partial class MethodStep(string name) : ObservableObject
{
    public string Name { get; } = name;
    [ObservableProperty] private bool _trying;
    [ObservableProperty] private bool _tried;
}

/// <summary>Otomatik bul tablosunun bir satırı.</summary>
/// <param name="Sites">"Açılan: Discord · Açılmayan: Roblox"</param>
public sealed partial class MethodAttempt(string id, string name, string score, string sites) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Score { get; } = score;
    public string Sites { get; } = sites;
    [ObservableProperty] private bool _chosen;
}
