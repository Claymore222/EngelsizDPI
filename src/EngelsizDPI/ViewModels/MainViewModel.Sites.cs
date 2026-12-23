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
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasAddMessage), nameof(AddHint))] private string? _addMessage;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(AddHint))] private bool _addFailed;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasLastAdded), nameof(ScanTitle))] private string? _lastAddedDomain;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanUndo))] private string? _undoText;

    private string? _removedDomain;
    private bool _removedWasEnabled;
    /// <summary>Bu oturumda eklenen ya da açılan siteler, en yenisi önde; ana ekranda üstte görünürler.</summary>
    private readonly List<string> _recent = [];
    /// <summary>Son eklenen sitenin taramada bulunan adresleri ("Herkese öner" yalnızca bunları yazar).</summary>
    private readonly List<string> _relatedDomains = [];

    /// <summary>Bütün paketler ve özel siteler.</summary>
    public ObservableCollection<PackItem> Packs { get; } = [];

    /// <summary>Ana ekrandaki kısa liste: son eklenenler ve açık siteler; gerisi "Bütün siteler"dedir.</summary>
    public ObservableCollection<PackItem> HomePacks { get; } = [];
    private const int HomePackCount = 3;

    /// <summary>Ekleme kutusundaki hazır site önerileri; yazdıkça süzülür.</summary>
    public ObservableCollection<PackItem> Chips { get; } = [];
    private const int ChipCount = 5;

    /// <summary>Açık siteler.</summary>
    public ObservableCollection<PackItem> VisiblePacks { get; } = [];

    /// <summary>Siteler sayfası: aramaya uyan açık siteler ve açılabilecek hazır paketler.</summary>
    public ObservableCollection<PackItem> OpenSites { get; } = [];
    public ObservableCollection<PackItem> ReadySites { get; } = [];

    /// <summary>İlk açılış ekranındaki liste.</summary>
    public ObservableCollection<PackItem> CatalogPacks { get; } = [];

    public ObservableCollection<ScanSuggestion> ScanResults { get; } = [];

    public bool HasScanResults => ScanResults.Count > 0;
    /// <summary>Siteler sayfası açıksa sonuç orada görünür; ana ekranda tekrarlanmaz.</summary>
    public bool ShowScanOnHome => HasScanResults && Page != PanelPage.Sites;
    public bool HasSites => VisiblePacks.Count > 0;
    public bool HasOpenSites => OpenSites.Count > 0;
    public bool HasReadySites => ReadySites.Count > 0;
    public bool NoSiteMatches => SiteQuery.Trim().Length > 0 && !HasOpenSites && !HasReadySites;
    public bool HasAddMessage => AddMessage is not null;
    public bool HasChips => Chips.Count > 0;
    public string AllSitesText => $"Bütün siteler ({Packs.Count})";
    public string ScanTitle => $"{LastAddedDomain} şu adresleri de kullanıyor ve engelli görünüyor:";

    /// <summary>Ekleme kutusunun altındaki satır: hata, yazılanın ne olacağı ya da son ekleme.</summary>
    public string AddHint
    {
        get
        {
            if (AddFailed) return AddMessage!;
            if (SiteQuery.Trim().Length == 0) return AddMessage ?? "Adres çubuğundaki linki de yapıştırabilirsiniz";
            return SiteInput.Parse(SiteQuery) is { Invalid.Count: 0 } input
                ? input.Domains.Count == 1 ? $"{input.Domains[0]} eklenecek" : $"{input.Domains.Count} site eklenecek"
                : "Sitenin adresini yazın, örneğin reddit.com";
        }
    }
    public bool HasLastAdded => LastAddedDomain is not null;
    public bool CanUndo => UndoText is not null;

    internal void RebuildPacks()
    {
        // Durumlar korunur: liste arka planda yenilenince ekrandaki "Açık" yazıları kaybolmasın.
        var previous = Packs.ToDictionary(p => p.Pack.Id);
        foreach (var item in Packs) item.PropertyChanged -= OnPackChanged;
        Packs.Clear();
        foreach (var pack in SitePacks.All) Packs.Add(new PackItem(pack, _settings.IsPackEnabled(pack)));
        // Kullanıcının ekledikleri önde, en yenisi en üstte.
        var custom = _settings.CustomDomains.Select(d => PackItem.Custom(d, _settings.IsCustomEnabled(d))).Reverse().ToList();
        for (var i = 0; i < custom.Count; i++) Packs.Insert(i, custom[i]);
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
        OnPropertyChanged(nameof(AddHint));
    }

    private void RefreshLists()
    {
        var query = SiteQuery.Trim();
        Fill(VisiblePacks, Packs.Where(p => p.Enabled));
        Fill(OpenSites, Packs.Where(p => p.Enabled && p.Matches(query)));
        Fill(ReadySites, Packs.Where(p => !p.Enabled && p.Matches(query)));
        Fill(HomePacks, VisiblePacks.OrderBy(p => _recent.IndexOf(p.Pack.Id) is >= 0 and var at ? at : int.MaxValue).Take(HomePackCount));
        // Tam bir adres yazıldıysa öneri gerekmez; o adres eklenecektir.
        var address = query.Length > 0 && SiteInput.Parse(query).Invalid.Count == 0;
        Fill(Chips, ReadySites.Where(p => !p.IsCustom && !address).Take(ChipCount));
        OnPropertyChanged(nameof(HasChips));
        OnPropertyChanged(nameof(AllSitesText));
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
        if (_loading || e.PropertyName != nameof(PackItem.Enabled) || sender is not PackItem item) return;
        if (item.IsCustom) _settings.SetCustomEnabled(item.Pack.Domains[0], item.Enabled);
        else _settings.SetPackEnabled(item.Pack, item.Enabled);
        item.Status = PackStatus.None;
        if (item.Enabled) MarkRecent(item.Pack.Id);
        RefreshLists();
        // İlk açılış ekranında seçimler "Bağlan"a basılınca kaydedilir.
        if (!IsOnboarding) SaveAndReconnect();
    }

    // ---- Ekleme ve silme ----

    /// <summary>Ekleme kutusunu boşaltır (kutu kapanınca ve sayfa değişince).</summary>
    public void ResetAddForm()
    {
        SiteQuery = "";
        (AddMessage, AddFailed) = (null, false);
    }

    private void MarkRecent(string id)
    {
        _recent.Remove(id);
        _recent.Insert(0, id);
    }

    /// <summary>Hazır bir siteyi açar (ekleme kutusundaki öneriler).</summary>
    [RelayCommand]
    private void PickSite(PackItem item)
    {
        SiteQuery = "";
        ScanResults.Clear();
        (LastAddedDomain, AddFailed, AddMessage) = (null, false, $"{item.Name} eklendi.");
        item.Enabled = true;
        ShowAdded(item.Name, [item.Pack.Id]);
    }

    /// <summary>Eklenen satırlar bir kez parlar; bağlı değilken ne yapılacağı da söylenir.</summary>
    private async void ShowAdded(string what, IReadOnlyList<string> ids)
    {
        if (State is ConnectionState.Off or ConnectionState.Paused) StatusDetail = $"{what} eklendi, Bağlan'a basınca açılacak";
        foreach (var p in Packs.Where(p => ids.Contains(p.Pack.Id))) p.IsNew = true;
        await _services.DelayAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
        foreach (var p in Packs.Where(p => ids.Contains(p.Pack.Id))) p.IsNew = false;
    }

    // Eşzamanlı çalışabilmeli: ilk sitenin denenmesi sürerken ikincisi de eklenebilsin.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task AddSitesAsync()
    {
        var query = SiteQuery.Trim();
        var input = SiteInput.Parse(query);
        // "wattpad" gibi yalnızca adı yazılan site, listede tek eşleşme varsa odur.
        if (query.Length > 0 && input.Domains.Count == 0)
        {
            if (ReadySites is [var ready])
            {
                PickSite(ready);
                return;
            }
            if (ReadySites.Count == 0 && OpenSites is [var open])
            {
                SiteQuery = "";
                AddMessage = $"{open.Name} zaten açık.";
                return;
            }
        }
        if (input.Domains.Count == 0 || input.Invalid.Count > 0)
        {
            AddFailed = true;
            AddMessage = input.Invalid.Count > 0
                ? $"\"{input.Invalid[0]}\" bir site adresine benzemiyor. Örnek: reddit.com"
                : "Önce sitenin adresini yazın";
            return;
        }

        // Adres hazır bir pakete aitse o açılır; paket sitenin kullandığı diğer adresleri de bilir.
        if (input.Domains is [var single] && Packs.FirstOrDefault(p => !p.IsCustom && !p.Enabled && p.Pack.Domains.Contains(single)) is { } pack)
        {
            PickSite(pack);
            return;
        }

        var covered = _settings.BuildHostList(SitePacks.All);
        var added = input.Domains.Where(d => !SiteScanner.IsCovered(d, covered)).ToList();
        AddFailed = false;
        IsScanning = false;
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

        var last = LastAddedDomain;
        await ReconnectAsync();
        // Bu arada başka bir site eklendiyse yalnızca o taranır.
        if (last is not null && last == LastAddedDomain && IsConnected) await ScanAsync();
    }

    private void AddCustom(IReadOnlyList<string> domains, bool enabled = true)
    {
        foreach (var domain in domains)
        {
            _settings.SetCustomEnabled(domain, enabled);
            if (!_settings.CustomDomains.Contains(domain)) _settings.CustomDomains.Add(domain);
            MarkRecent("custom:" + domain);
        }
        (UndoText, _removedDomain) = (null, null);
        RebuildPacks(); // Kapalı duran bir site yeniden yazıldıysa satırı da açılır.
        if (enabled) ShowAdded(domains.Count == 1 ? domains[0] : $"{domains.Count} site", domains.Select(d => "custom:" + d).ToList());
    }

    /// <summary>Kullanıcının eklediği siteyi siler; "Geri al" ile geri gelir.</summary>
    [RelayCommand]
    private void RemoveSite(PackItem item)
    {
        if (!item.IsCustom) return;
        var domain = item.Pack.Domains[0];
        item.PropertyChanged -= OnPackChanged;
        _settings.CustomDomains.Remove(domain);
        _settings.SetCustomEnabled(domain, true); // Kapalılar listesinde iz kalmasın.
        Packs.Remove(item);
        RefreshLists();
        (UndoText, _removedDomain) = ($"{domain} silindi", domain);
        _removedWasEnabled = item.Enabled;
        if (LastAddedDomain == domain) (LastAddedDomain, AddMessage) = (null, null);
        SaveSites(item.Enabled);
    }

    [RelayCommand]
    private void UndoRemove()
    {
        if (_removedDomain is not { } domain) return;
        AddCustom([domain], _removedWasEnabled);
        SaveSites(_removedWasEnabled);
    }

    /// <summary>Kapalı bir siteyi silmek ya da geri almak bağlantıyı etkilemez, yeniden bağlanılmaz.</summary>
    private void SaveSites(bool reconnect)
    {
        if (reconnect) SaveAndReconnect();
        else _settings.Save();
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
        AddMessage = $"{domain} eklendi, kullandığı diğer adreslere bakılıyor";
        try
        {
            var found = await SiteScanner.FindBlockedRelatedDomainsAsync(domain, _settings.BuildHostList(SitePacks.All));
            if (domain != LastAddedDomain) return;
            foreach (var d in found) ScanResults.Add(new ScanSuggestion(d));
            _relatedDomains.AddRange(found.Except(_relatedDomains));
            AddMessage = $"{domain} eklendi.";
            Log.Write($"Tarama: {found.Count} engelli adres bulundu");
        }
        catch (Exception e)
        {
            if (domain == LastAddedDomain) AddMessage = $"{domain} eklendi ama sayfası açılamadı. Bağlantı sayfasındaki \"Otomatik bul\"u deneyin.";
            Log.Write($"Tarama hatası: {Log.Private(e)}");
        }
        finally
        {
            if (domain == LastAddedDomain || LastAddedDomain is null) IsScanning = false;
        }
    }

    [RelayCommand]
    private void DismissSuggestions() => ScanResults.Clear();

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
