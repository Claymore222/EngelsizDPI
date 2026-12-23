using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EngelsizDPI.Core;

namespace EngelsizDPI.ViewModels;

/// <summary>Site listesi: hazır paketler, kullanıcının ekledikleri, arama, ekleme ve geri alma.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Hem arama hem ekleme kutusu; birden fazla adres yapıştırılabilir.</summary>
    [ObservableProperty] private string _siteQuery = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasAddMessage))] private string? _addMessage;
    [ObservableProperty] private bool _addFailed;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasLastAdded))] private string? _lastAddedDomain;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanUndo))] private string? _undoText;

    private string? _removedDomain;
    /// <summary>Son eklenen sitenin taramada bulunan adresleri ("Herkese öner" yalnızca bunları yazar).</summary>
    private readonly List<string> _relatedDomains = [];

    /// <summary>Bütün paketler ve özel siteler.</summary>
    public ObservableCollection<PackItem> Packs { get; } = [];

    /// <summary>Ana sayfadaki liste: açık siteler.</summary>
    public ObservableCollection<PackItem> VisiblePacks { get; } = [];

    /// <summary>Siteler sekmesi: aramaya uyan açık siteler ve açılabilecek hazır paketler.</summary>
    public ObservableCollection<PackItem> OpenSites { get; } = [];
    public ObservableCollection<PackItem> ReadySites { get; } = [];

    /// <summary>İlk açılış ekranındaki liste.</summary>
    public ObservableCollection<PackItem> CatalogPacks { get; } = [];

    public ObservableCollection<ScanSuggestion> ScanResults { get; } = [];

    public bool HasScanResults => ScanResults.Count > 0;
    public bool HasSites => VisiblePacks.Count > 0;
    public bool HasOpenSites => OpenSites.Count > 0;
    public bool HasReadySites => ReadySites.Count > 0;
    public bool NoSiteMatches => SiteQuery.Trim().Length > 0 && !HasOpenSites && !HasReadySites;
    public bool HasAddMessage => AddMessage is not null;
    public bool HasLastAdded => LastAddedDomain is not null;
    public bool CanUndo => UndoText is not null;

    internal void RebuildPacks()
    {
        // Durumlar korunur: liste arka planda yenilenince ekrandaki "Açık" yazıları kaybolmasın.
        var previous = Packs.ToDictionary(p => p.Pack.Id);
        foreach (var item in Packs) item.PropertyChanged -= OnPackChanged;
        Packs.Clear();
        foreach (var pack in SitePacks.All) Packs.Add(new PackItem(pack, _settings.IsPackEnabled(pack)));
        foreach (var domain in _settings.CustomDomains) Packs.Add(PackItem.Custom(domain));
        foreach (var item in Packs)
        {
            if (item.Enabled && previous.TryGetValue(item.Pack.Id, out var old)) item.CopyStatus(old);
            item.PropertyChanged += OnPackChanged;
        }
        Fill(CatalogPacks, Packs.Where(p => !p.IsCustom));
        RefreshLists();
    }

    private void OnCatalogChanged()
    {
        var before = HostsOf(Packs);
        RebuildPacks();
        if (WantsConnection && !before.SetEquals(HostsOf(Packs))) SaveAndReconnect();
    }

    private static HashSet<string> HostsOf(IEnumerable<PackItem> packs) => packs.Where(p => p.Enabled).SelectMany(p => p.Pack.Domains).ToHashSet();

    partial void OnSiteQueryChanged(string value)
    {
        if (AddFailed) (AddMessage, AddFailed) = (null, false);
        RefreshLists();
    }

    private void RefreshLists()
    {
        var query = SiteQuery.Trim();
        Fill(VisiblePacks, Packs.Where(p => p.Enabled));
        Fill(OpenSites, Packs.Where(p => p.Enabled && p.Matches(query)));
        Fill(ReadySites, Packs.Where(p => !p.Enabled && p.Matches(query)));
        OnPropertyChanged(nameof(HasSites));
        OnPropertyChanged(nameof(HasOpenSites));
        OnPropertyChanged(nameof(HasReadySites));
        OnPropertyChanged(nameof(NoSiteMatches));
    }

    /// <summary>Listeyi verilen sıraya getirir; yerinde duran satırlara dokunmaz (basılan anahtar yeniden çizilmesin).</summary>
    private static void Fill(ObservableCollection<PackItem> list, IEnumerable<PackItem> items)
    {
        var wanted = items.ToList();
        for (var i = list.Count - 1; i >= 0; i--)
            if (!wanted.Contains(list[i])) list.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = list.IndexOf(wanted[i]);
            if (at < 0) list.Insert(i, wanted[i]);
            else if (at != i) list.Move(at, i);
        }
    }

    private void OnPackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loading || e.PropertyName != nameof(PackItem.Enabled) || sender is not PackItem { IsCustom: false } item) return;
        _settings.SetPackEnabled(item.Pack, item.Enabled);
        item.Status = PackStatus.None;
        RefreshLists();
        // İlk açılış ekranında seçimler "Bağlan"a basılınca kaydedilir.
        if (!IsOnboarding) SaveAndReconnect();
    }

    // ---- Ekleme ve silme ----

    [RelayCommand]
    private async Task AddSitesAsync()
    {
        var input = SiteInput.Parse(SiteQuery);
        if (input.Domains.Count == 0 || input.Invalid.Count > 0)
        {
            AddFailed = true;
            AddMessage = input.Invalid.Count > 0
                ? $"\"{input.Invalid[0]}\" bir site adresi değil. Örnek: reddit.com"
                : "Bir site adresi yazın, örneğin reddit.com";
            return;
        }

        var covered = _settings.BuildHostList(SitePacks.All);
        var added = input.Domains.Where(d => !SiteScanner.IsCovered(d, covered)).ToList();
        AddFailed = false;
        SiteQuery = "";
        ScanResults.Clear();
        _relatedDomains.Clear();
        LastAddedDomain = input.Domains.Count == 1 ? input.Domains[0] : null;
        if (added.Count == 0)
        {
            AddMessage = input.Domains.Count == 1 ? $"{input.Domains[0]} zaten açık." : "Bu sitelerin hepsi zaten açık.";
            return;
        }

        AddCustom(added);
        _settings.Save();
        AddMessage = added.Count == 1 ? $"{added[0]} eklendi." : $"{added.Count} site eklendi.";
        // Bağlanma sürüyorsa liste çoktan kurulmuştur; yeni site için sıraya girilip bir kez daha bağlanılır.
        if (!WantsConnection) return;

        await ReconnectAsync();
        if (LastAddedDomain is not null && IsConnected) await ScanAsync();
    }

    private void AddCustom(IEnumerable<string> domains)
    {
        foreach (var domain in domains.Where(d => !_settings.CustomDomains.Contains(d)))
        {
            _settings.CustomDomains.Add(domain);
            var item = PackItem.Custom(domain);
            item.PropertyChanged += OnPackChanged;
            Packs.Add(item);
        }
        (UndoText, _removedDomain) = (null, null);
        RefreshLists();
    }

    /// <summary>Kullanıcının eklediği siteyi siler; "Geri al" ile geri gelir.</summary>
    [RelayCommand]
    private void RemoveSite(PackItem item)
    {
        if (!item.IsCustom) return;
        var domain = item.Pack.Domains[0];
        item.PropertyChanged -= OnPackChanged;
        _settings.CustomDomains.Remove(domain);
        Packs.Remove(item);
        RefreshLists();
        (UndoText, _removedDomain) = ($"{domain} silindi", domain);
        if (LastAddedDomain == domain) (LastAddedDomain, AddMessage) = (null, null);
        SaveAndReconnect();
    }

    [RelayCommand]
    private void UndoRemove()
    {
        if (_removedDomain is not { } domain) return;
        AddCustom([domain]);
        SaveAndReconnect();
    }

    // ---- Tarama ve öneri ----

    /// <summary>Son eklenen sitenin kullandığı ve engelli görünen diğer alan adlarını bulur.</summary>
    [RelayCommand]
    private async Task ScanAsync()
    {
        if (LastAddedDomain is not { } domain) return;
        AddFailed = false;
        if (!IsConnected)
        {
            AddMessage = "Taramak için önce bağlanın; engelli site ancak o zaman okunabilir.";
            return;
        }

        IsScanning = true;
        ScanResults.Clear();
        AddMessage = $"{domain} eklendi. Kullandığı diğer adreslere bakılıyor";
        try
        {
            var found = await SiteScanner.FindBlockedRelatedDomainsAsync(domain, _settings.BuildHostList(SitePacks.All));
            foreach (var d in found) ScanResults.Add(new ScanSuggestion(d));
            _relatedDomains.AddRange(found.Except(_relatedDomains));
            AddMessage = found.Count == 0
                ? $"{domain} eklendi."
                : $"{domain} şu adresleri de kullanıyor ve engelli görünüyor:";
            Log.Write($"Tarama: {found.Count} engelli adres bulundu");
        }
        catch (Exception e)
        {
            AddMessage = $"{domain} eklendi ama sayfası açılamadı. Ayarlar'dan \"Otomatik bul\"u deneyin.";
            Log.Write($"Tarama hatası: {Log.Private(e)}");
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private void AddSuggestions()
    {
        var chosen = ScanResults.Where(s => s.Selected).Select(s => s.Domain).ToList();
        ScanResults.Clear();
        AddMessage = chosen.Count > 0 ? $"{chosen.Count} adres eklendi." : null;
        if (chosen.Count == 0) return;
        AddCustom(chosen);
        SaveAndReconnect();
    }

    /// <summary>
    /// Son eklenen siteyi (ve taramada bulunan adreslerini) GitHub'da herkes için öneri olarak açar. Form herkese açık
    /// olduğu için kullanıcının eklediği diğer siteler yazılmaz.
    /// </summary>
    [RelayCommand]
    private void SuggestToEveryone()
    {
        if (UpdateService.Repo is not { } repo || LastAddedDomain is not { } domain) return;
        var domains = string.Join("\n", _relatedDomains.Prepend(domain).Distinct());
        Shell.OpenUrl($"https://github.com/{repo}/issues/new?template=site-onerisi.yml" +
                      $"&title={Uri.EscapeDataString("Site önerisi: " + domain)}" +
                      $"&site={Uri.EscapeDataString(domain)}&domains={Uri.EscapeDataString(domains)}");
    }
}
