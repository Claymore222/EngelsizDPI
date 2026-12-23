using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net.NetworkInformation;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EngelsizDPI.Core;

namespace EngelsizDPI.ViewModels;

public enum ConnectionState { Off, Busy, On, Warning, Error }

public enum PackStatus { None, Testing, Open, Blocked }

public sealed partial class PackItem(SitePack pack, bool enabled, bool isCustom = false) : ObservableObject
{
    public SitePack Pack { get; } = pack;
    public bool IsCustom { get; } = isCustom;
    public string Name => Pack.Name;
    public string Initial => Pack.Name[..1].ToUpperInvariant();
    public string Subtitle => IsCustom ? "Özel site" : $"{Pack.Category} · {Pack.Domains.Count} alan adı";

    [ObservableProperty] private bool _enabled = enabled;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsTesting), nameof(IsBlocked))]
    private PackStatus _status;

    public bool IsOpen => Status == PackStatus.Open;
    public bool IsTesting => Status == PackStatus.Testing;
    public bool IsBlocked => Status == PackStatus.Blocked;

    public bool Matches(string query) =>
        query.Length == 0 ||
        Pack.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        Pack.Category.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        Pack.Domains.Any(d => d.Contains(query, StringComparison.OrdinalIgnoreCase));

    public static PackItem Custom(string domain) =>
        new(new SitePack("custom:" + domain, domain, "Özel", $"https://{domain}/", [domain]), true, isCustom: true);
}

public sealed partial class ScanSuggestion(string domain) : ObservableObject
{
    public string Domain { get; } = domain;
    [ObservableProperty] private bool _selected = true;
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IBypassEngine? _engine;
    private readonly AppSettings _settings;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _loading = true;
    private bool _reconnectQueued;

    // Sağlık denetimi (bkz. HealthLoopAsync)
    private static readonly TimeSpan HealthInterval = TimeSpan.FromMinutes(5);
    private DateTime _lastHealthCheck = DateTime.UtcNow;
    private DateTime _networkChangedAt = DateTime.MinValue;

    /// <summary>Çalışan motor güvenli DNS yönlendirmesiyle mi başlatıldı (sunucu düşükse yönlendirme kapatılır).</summary>
    private bool _secureDnsActive;

    private const string DnsFallbackNotice =
        "Güvenli DNS'e (Yandex) şu an ulaşılamıyor. İnternetiniz kesilmesin diye bu bağlantıda normal DNS kullanılıyor; " +
        "sunucu düzelince kendiliğinden geri geçilir.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnected), nameof(ToggleLabel), nameof(SwitchOn), nameof(StateOn), nameof(StateBusy), nameof(StateError))]
    private ConnectionState _state = ConnectionState.Off;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsThemeSystem), nameof(IsThemeLight), nameof(IsThemeDark))]
    private string _theme;

    [ObservableProperty] private string _statusText = "Bağlı değil";
    [ObservableProperty] private string _statusDetail = "Başlatmak için anahtarı açın";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private BypassProfile _selectedProfile;
    [ObservableProperty] private bool _dnsRedirect;
    [ObservableProperty] private bool _allSites;
    [ObservableProperty] private bool _connectOnLaunch;
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasConflict))] private string? _conflictText;

    /// <summary>Kapatılabilir bilgi bandı (ör. kurulum tamamlandı).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNotice))] private string? _notice;

    // Site listesi, hazır paketler ve ekleme paneli
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowListActions))] private bool _isAddOpen;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowListActions))] private bool _isCatalogOpen;
    [ObservableProperty] private string _newDomain = "";
    [ObservableProperty] private string? _addMessage;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string? _lastAddedDomain;

    public IReadOnlyList<BypassProfile> Profiles { get; } = Core.Profiles.All;
    public UpdateViewModel Update { get; }

    /// <summary>Paketler ve özel siteler tek listede; özel siteler en altta.</summary>
    public ObservableCollection<PackItem> Packs { get; } = [];

    /// <summary>Ana listede görünenler: açık paketler ve özel siteler.</summary>
    public ObservableCollection<PackItem> VisiblePacks { get; } = [];

    /// <summary>"Hazır paketler" panelindeki, arama kutusuna göre süzülmüş katalog.</summary>
    public ObservableCollection<PackItem> CatalogPacks { get; } = [];

    /// <summary>Katalog açıkken yapılan değişiklikler; panel kapanınca tek seferde yeniden bağlanılır.</summary>
    private bool _catalogDirty;

    public ObservableCollection<ScanSuggestion> ScanResults { get; } = [];

    public bool IsConnected => State is ConnectionState.On or ConnectionState.Warning;
    public bool SwitchOn => State is ConnectionState.On or ConnectionState.Warning or ConnectionState.Busy;

    // Arayüz renkleri bu bayraklara göre stil sınıflarıyla seçilir (temaya duyarlı).
    public bool StateOn => State is ConnectionState.On or ConnectionState.Warning;
    public bool StateBusy => State == ConnectionState.Busy;
    public bool StateError => State == ConnectionState.Error;

    public bool IsThemeSystem => Theme == AppTheme.System;
    public bool IsThemeLight => Theme == AppTheme.Light;
    public bool IsThemeDark => Theme == AppTheme.Dark;
    public bool HasConflict => ConflictText is not null;
    public bool HasNotice => Notice is not null;
    public bool HasScanResults => ScanResults.Count > 0;
    public bool HasSites => VisiblePacks.Count > 0;
    public bool HasCatalogMatches => CatalogPacks.Count > 0;
    public bool ShowListActions => !IsAddOpen && !IsCatalogOpen;
    public string ToggleLabel => IsConnected ? "Bağlantıyı kes" : "Bağlan";
    public string AppVersion => "v" + UpdateService.CurrentVersion;
    public bool CanSuggest => UpdateService.Repo is not null;

    public MainViewModel(IBypassEngine? engine, AppSettings settings)
    {
        _engine = engine;
        _settings = settings;
        Update = new UpdateViewModel(settings);

        _selectedProfile = Core.Profiles.ById(settings.ProfileId);
        _dnsRedirect = settings.DnsRedirect;
        _allSites = settings.AllSites;
        _connectOnLaunch = settings.ConnectOnLaunch;
        _startWithWindows = SafeAutoStartState();
        _theme = AppTheme.Normalize(settings.Theme);

        RebuildPacks();
        ScanResults.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasScanResults));
        SitePacks.Changed += _ => Dispatcher.UIThread.Post(OnCatalogChanged);

        if (_engine is null)
        {
            State = ConnectionState.Error;
            StatusText = "Desteklenmiyor";
            StatusDetail = "Bu işletim sistemi henüz desteklenmiyor.";
        }
        else
        {
            _engine.UnexpectedExit += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                State = ConnectionState.Error;
                StatusText = "Bağlantı koptu";
                StatusDetail = "GoodbyeDPI beklenmedik şekilde kapandı" +
                    (_engine.LastOutputLine() is { } line ? $": {line}" : ". Tekrar bağlanmayı deneyin.");
            });
            RefreshConflicts();
        }

        _loading = false;
    }

    /// <summary>Oturum açılışında / uygulama başlarken ayar açıksa bağlanır.</summary>
    public async Task StartupAsync()
    {
        if (_engine is null) return;
        _ = HealthLoopAsync();
        if (!(ConnectOnLaunch || Program.ForceConnect)) return;

        // Oturum açılışında ağ bağdaştırıcısı birkaç saniye geç hazır olabilir; aksi halde test boşuna başarısız olur.
        for (var i = 0; i < 30 && !System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable(); i++)
            await Task.Delay(1000);

        await ConnectAsync();
    }

    // ---- Site listesi ----

    private void RebuildPacks()
    {
        foreach (var item in Packs) item.PropertyChanged -= OnPackChanged;
        Packs.Clear();
        foreach (var pack in SitePacks.All) Packs.Add(new PackItem(pack, _settings.IsPackEnabled(pack)));
        foreach (var domain in _settings.CustomDomains) Packs.Add(PackItem.Custom(domain));
        foreach (var item in Packs) item.PropertyChanged += OnPackChanged;
        ApplyFilter();
    }

    private void OnCatalogChanged()
    {
        var before = _settings.BuildHostList(SitePacks.All);
        RebuildPacks();
        if (IsConnected && !before.SequenceEqual(_settings.BuildHostList(SitePacks.All))) SaveAndReconnect();
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        RefreshVisible();

        var query = SearchText.Trim();
        CatalogPacks.Clear();
        foreach (var item in Packs.Where(p => !p.IsCustom && p.Matches(query))) CatalogPacks.Add(item);
        OnPropertyChanged(nameof(HasCatalogMatches));
    }

    private void RefreshVisible()
    {
        VisiblePacks.Clear();
        foreach (var item in Packs.Where(p => p.Enabled)) VisiblePacks.Add(item);
        OnPropertyChanged(nameof(HasSites));
    }

    private void OnPackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loading || e.PropertyName != nameof(PackItem.Enabled) || sender is not PackItem { IsCustom: false } item) return;
        _settings.SetPackEnabled(item.Pack, item.Enabled);
        if (!item.Enabled) item.Status = PackStatus.None;

        // Katalog listesi yerinde kalır (anahtarı çevrilen satır kaybolmasın); yalnızca ana liste yenilenir.
        RefreshVisible();

        if (IsCatalogOpen)
        {
            // Art arda birkaç paket açılırken motor her seferinde yeniden başlamasın.
            _settings.Save();
            _catalogDirty = true;
        }
        else
        {
            SaveAndReconnect();
        }
    }

    [RelayCommand]
    private void ToggleAddPanel()
    {
        IsAddOpen = !IsAddOpen;
        AddMessage = null;
    }

    [RelayCommand]
    private void ToggleCatalog()
    {
        IsCatalogOpen = !IsCatalogOpen;
        if (IsCatalogOpen) return;

        SearchText = "";
        if (!_catalogDirty) return;
        _catalogDirty = false;
        SaveAndReconnect();
    }

    [RelayCommand]
    private async Task AddDomainAsync()
    {
        var domain = NormalizeDomain(NewDomain);
        if (domain is null)
        {
            AddMessage = "Geçerli bir alan adı yazın, ör. reddit.com";
            return;
        }
        NewDomain = "";
        LastAddedDomain = domain;

        if (SiteScanner.IsCovered(domain, _settings.BuildHostList(SitePacks.All)))
        {
            AddMessage = $"{domain} zaten listede.";
            return;
        }

        _settings.CustomDomains.Add(domain);
        _settings.Save();
        var item = PackItem.Custom(domain);
        item.PropertyChanged += OnPackChanged;
        Packs.Add(item);
        ApplyFilter();

        if (!IsConnected)
        {
            AddMessage = $"{domain} eklendi. Bağlandığınızda bu sitenin kullandığı diğer adresleri de tarayabilirsiniz.";
            return;
        }

        await ConnectAsync();
        await ScanAsync();
    }

    /// <summary>Son eklenen sitenin kullandığı ve engelli görünen diğer alan adlarını bulur.</summary>
    [RelayCommand]
    private async Task ScanAsync()
    {
        if (LastAddedDomain is not { } domain) return;
        if (!IsConnected)
        {
            AddMessage = "Taramak için önce bağlanın; aksi halde engelli site açılamaz.";
            return;
        }

        IsScanning = true;
        ScanResults.Clear();
        AddMessage = $"{domain} taranıyor…";
        try
        {
            var found = await SiteScanner.FindBlockedRelatedDomainsAsync(domain, _settings.BuildHostList(SitePacks.All));
            foreach (var d in found) ScanResults.Add(new ScanSuggestion(d));
            AddMessage = found.Count == 0
                ? $"{domain} için engelli başka adres bulunmadı."
                : $"{domain} şu adresleri de kullanıyor ve engelli görünüyor:";
            Log.Write($"Tarama ({domain}): {(found.Count == 0 ? "yok" : string.Join(", ", found))}");
        }
        catch (Exception e)
        {
            AddMessage = $"{domain} açılamadı, taranamadı. Yöntemi değiştirip tekrar deneyin.";
            Log.Write($"Tarama hatası ({domain}): {e.Message}");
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
        foreach (var d in chosen.Where(d => !_settings.CustomDomains.Contains(d)))
        {
            _settings.CustomDomains.Add(d);
            var item = PackItem.Custom(d);
            item.PropertyChanged += OnPackChanged;
            Packs.Add(item);
        }
        ScanResults.Clear();
        ApplyFilter();
        AddMessage = chosen.Count > 0 ? $"{chosen.Count} adres eklendi." : null;
        SaveAndReconnect();
    }

    /// <summary>Ana listeden çıkarır: hazır paket kapatılır (katalogdan geri açılabilir), özel site silinir.</summary>
    [RelayCommand]
    private void Remove(PackItem item)
    {
        if (!item.IsCustom)
        {
            item.Enabled = false;
            return;
        }
        item.PropertyChanged -= OnPackChanged;
        _settings.CustomDomains.Remove(item.Pack.Domains[0]);
        Packs.Remove(item);
        ApplyFilter();
        SaveAndReconnect();
    }

    /// <summary>Son eklenen siteyi (ve bulunan adreslerini) GitHub'da herkes için öneri olarak açar.</summary>
    [RelayCommand]
    private void SuggestToEveryone()
    {
        if (UpdateService.Repo is not { } repo || LastAddedDomain is not { } domain) return;
        var related = _settings.CustomDomains.Where(d => d != domain).ToList();
        var domains = string.Join("\n", new[] { domain }.Concat(ScanResults.Select(s => s.Domain)).Concat(related).Distinct());
        var url = $"https://github.com/{repo}/issues/new?template=site-onerisi.yml" +
                  $"&title={Uri.EscapeDataString("Site önerisi: " + domain)}" +
                  $"&site={Uri.EscapeDataString(domain)}&domains={Uri.EscapeDataString(domains)}";
        Shell.OpenUrl(url);
    }

    // ---- Ayarlar ----

    [RelayCommand]
    private void SetTheme(string theme)
    {
        Theme = AppTheme.Normalize(theme);
        _settings.Theme = Theme;
        _settings.Save();
        AppTheme.Apply(Theme);
    }

    partial void OnSelectedProfileChanged(BypassProfile value)
    {
        if (_loading) return;
        _settings.ProfileId = value.Id;
        _settings.ProfileConfirmed = true; // Kullanıcının kendi seçimi; Otomatik bul onu ezmesin.
        SaveAndReconnect();
    }

    partial void OnDnsRedirectChanged(bool value)
    {
        if (_loading) return;
        _settings.DnsRedirect = value;
        SaveAndReconnect();
    }

    partial void OnAllSitesChanged(bool value)
    {
        if (_loading) return;
        _settings.AllSites = value;
        SaveAndReconnect();
    }

    partial void OnConnectOnLaunchChanged(bool value)
    {
        if (_loading) return;
        _settings.ConnectOnLaunch = value;
        _settings.Save();
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_loading) return;
        try
        {
            AutoStart.SetEnabled(value);
        }
        catch (Exception e)
        {
            StatusDetail = "Başlangıç ayarı değiştirilemedi: " + e.Message;
            _loading = true;
            StartWithWindows = !value;
            _loading = false;
        }
    }

    // ---- Bağlantı ----

    [RelayCommand]
    private Task ToggleAsync() => IsConnected || State == ConnectionState.Busy ? DisconnectAsync() : ConnectAsync();

    [RelayCommand]
    public async Task DisconnectAsync()
    {
        if (_engine is null) return;
        await _gate.WaitAsync();
        try
        {
            await _engine.StopAsync();
            DnsPins.Remove();
            SetOff();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ConnectAsync()
    {
        if (_engine is null) return;
        await _gate.WaitAsync();
        try
        {
            var opened = await ConnectCoreAsync(SelectedProfile);
            await ConfirmProfileAsync(opened);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// İlk bağlantı: varsayılan yöntem bu operatörde siteleri açmıyorsa Otomatik bul kendiliğinden bir kez çalışır;
    /// başka operatördeki kullanıcı "Kısmen açık" görüp ne yapacağını aramak zorunda kalmasın. Sonuç ne olursa
    /// olsun yöntem doğrulanmış sayılır; Otomatik bul her bağlanışta tekrar çalışmaz.
    /// </summary>
    private async Task ConfirmProfileAsync(int opened)
    {
        // Motor hiç başlamadıysa (hata) yöntem hakkında bir şey öğrenilmedi.
        if (_settings.ProfileConfirmed || opened < 0) return;

        if (opened < ActivePacks().Count)
        {
            // İnternet yokken bütün yöntemler başarısız görünür; bağlantı gelince sonraki açılışta denenir.
            if (opened == 0 && !await SecureDns.IsOnlineAsync()) return;

            var before = SelectedProfile;
            Log.Write($"İlk bağlantı: {before.Name} yöntemi siteleri açmadı, Otomatik bul çalışıyor");
            // Motor yarıda açılamaz olduysa yöntem doğrulanmış sayılmaz.
            if (!await AutoFindCoreAsync()) return;
            if (SelectedProfile != before)
                Notice = $"Bağlantınızda en iyi çalışan yöntem otomatik olarak seçildi: {SelectedProfile.Name}.";
        }

        _settings.ProfileConfirmed = true;
        _settings.Save();
    }

    /// <summary>Yöntemleri sırayla dener ve etkin sitelerin hepsini açan ilkini seçer.</summary>
    [RelayCommand]
    private async Task AutoFindAsync()
    {
        if (_engine is null) return;
        await _gate.WaitAsync();
        try
        {
            await AutoFindCoreAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Otomatik bul (bkz. <see cref="MethodFinder"/>). Motor başlatılamadığı için sonuç alınamadıysa false.</summary>
    private async Task<bool> AutoFindCoreAsync()
    {
        var current = SelectedProfile;
        var siteCount = ActivePacks().Count;
        if (siteCount == 0)
        {
            // Test edilecek site yok; yöntemler karşılaştırılamaz.
            await ConnectCoreAsync(current);
            return false;
        }

        var result = await MethodFinder.FindAsync(Profiles, current, siteCount, i =>
            ConnectCoreAsync(Profiles[i], $"{Profiles[i].Name} deneniyor ({i + 1}/{Profiles.Count})"));

        if (result.Choice != current)
        {
            _loading = true;
            SelectedProfile = result.Choice;
            _loading = false;
            _settings.ProfileId = result.Choice.Id;
            _settings.Save();
        }
        var reopened = result.NeedsReconnect ? await ConnectCoreAsync(result.Choice) : (int?)null;

        if (result.EngineFailed || reopened < 0)
        {
            Log.Write($"Otomatik bul: motor başlatılamadı, arama yarıda kaldı; yöntem: {result.Choice.Name}");
            return false;
        }
        if (!result.AnyOpened)
        {
            Log.Write($"Otomatik bul: hiçbir yöntem site açmadı, {current.Name} yöntemi korunuyor");
            // Son yeniden bağlanmada siteler açıldıysa (kesinti o sırada bitti) durum zaten doğru yazılmıştır.
            if (reopened is null or 0) StatusDetail = $"Hiçbir yöntem siteleri açamadı · {current.Name} yöntemi korunuyor";
        }

        _settings.ProfileConfirmed = true;
        _settings.Save();
        return true;
    }

    // ---- Sağlık denetimi ----

    /// <summary>
    /// Bağlıyken siteleri 5 dakikada bir, ağ değişince ve uykudan uyanınca sessizce yeniden test eder. Siteler
    /// yalnızca bağlanırken test edilseydi operatör yöntemi değiştirdiğinde ya da ağ değiştiğinde anahtar "Bağlı"
    /// dediği hâlde siteler açılmazdı.
    /// </summary>
    private async Task HealthLoopAsync()
    {
        NetworkChange.NetworkAddressChanged += (_, _) => _networkChangedAt = DateTime.UtcNow;

        // Arayüz iş parçacığında çalışır: zamanlayıcının devamı oraya döner, durum değişiklikleri güvenlidir.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        var lastTick = DateTime.UtcNow;
        while (await timer.WaitForNextTickAsync())
        {
            var now = DateTime.UtcNow;
            // Zamanlayıcı uzun süre çalışmadıysa bilgisayar uykudaydı.
            var reason = now - lastTick > TimeSpan.FromMinutes(1) ? "uykudan uyanma"
                // Ağ değişikliğinden sonra bağlantının oturması beklenir.
                : _networkChangedAt > _lastHealthCheck && now - _networkChangedAt > TimeSpan.FromSeconds(10) ? "ağ değişti"
                : now - _lastHealthCheck >= HealthInterval ? "periyodik"
                : null;
            lastTick = now;
            if (reason is not null) await HealthCheckAsync(reason);
        }
    }

    /// <summary>
    /// Yalnızca bozulmaya tepki verir: daha önce açık olan bir site kapandıysa ya da güvenli DNS'in durumu değiştiyse
    /// yeniden bağlanır; yine olmazsa Otomatik bul'u dener. Baştan beri açılmayan bir site (ör. kapanmış bir
    /// özel site) her denetimde motoru yeniden başlatmasın diye yok sayılır. Hiçbir site açık değilse yalnızca sessizce
    /// yeniden test edilir; kesinti geçince durum motora dokunmadan düzelir.
    /// </summary>
    private async Task HealthCheckAsync(string reason)
    {
        _lastHealthCheck = DateTime.UtcNow;
        // Kullanıcı o sırada bağlanıyor ya da ayar değiştiriyorsa bu tur atlanır.
        if (_engine is null || !IsConnected || !await _gate.WaitAsync(0)) return;
        try
        {
            // İnternet yokken siteler de açılmaz; bu durumda bir şey değiştirilmez.
            if (!await SecureDns.IsOnlineAsync()) return;

            if (DnsRedirect && await SecureDns.IsReachableAsync(fresh: true) != _secureDnsActive)
            {
                Log.Write($"Sağlık denetimi ({reason}): güvenli DNS " +
                          (_secureDnsActive ? "yanıt vermiyor" : "yeniden yanıt veriyor") + ", yeniden bağlanılıyor");
                await ConnectCoreAsync(SelectedProfile);
                return;
            }

            // CDN adresleri değişebilir; onarılan adlar her denetimde yeniden çözülür.
            await DnsPins.ApplyAsync(_settings.BuildPinList(SitePacks.All));

            var wasOpen = ActivePacks().Where(p => p.Status == PackStatus.Open).ToList();
            if (wasOpen.Count == 0)
            {
                var active = ActivePacks();
                var retest = await ConnectivityTester.TestPacksAsync(active.Select(p => p.Pack));
                // Motor test sürerken kapandıysa "Bağlantı koptu" durumu ezilmez.
                if (!_engine.IsRunning || !retest.Values.Any(open => open)) return;
                Log.Write($"Sağlık denetimi ({reason}): siteler yeniden açılıyor");
                ShowResults(SelectedProfile, active, retest);
                return;
            }
            var results = await ConnectivityTester.TestPacksAsync(wasOpen.Select(p => p.Pack));
            var lost = wasOpen.Where(p => !results[p.Pack]).ToList();
            if (lost.Count == 0) return;

            Log.Write($"Sağlık denetimi ({reason}): {string.Join(", ", lost.Select(p => p.Name))} kapandı, yeniden bağlanılıyor");
            // Motor başlatılamadıysa sorun yöntemde değildir; Otomatik bul çözmez.
            if (await ConnectCoreAsync(SelectedProfile) < 0) return;
            if (lost.All(p => p.Status == PackStatus.Open)) return;

            Log.Write($"Sağlık denetimi: {SelectedProfile.Name} yöntemi artık açmıyor, Otomatik bul deneniyor");
            await AutoFindCoreAsync();
        }
        catch (Exception e)
        {
            Log.Write("Sağlık denetimi hatası: " + e.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Güvenli DNS'e ulaşılamıyorsa yönlendirme bu bağlantıda kapatılır; açık kalsaydı bilgisayarda hiçbir alan adı
    /// çözülmezdi. İnternet hiç yokken karar verilmez (sağlık denetimi bağlantı gelince yeniden bakar).
    /// </summary>
    private async Task<bool> UseSecureDnsAsync()
    {
        if (!DnsRedirect) return false;
        if (await SecureDns.IsReachableAsync())
        {
            if (Notice == DnsFallbackNotice) Notice = null;
            return true;
        }
        if (!await SecureDns.IsOnlineAsync()) return true;

        Log.Write("Güvenli DNS'e ulaşılamadı; bu bağlantıda normal DNS kullanılıyor");
        Notice = DnsFallbackNotice;
        return false;
    }

    [RelayCommand]
    private async Task FixConflictsAsync()
    {
        if (_engine is null) return;
        var wasConnected = IsConnected;
        IsBusy = true;
        try
        {
            await _engine.RemoveConflictsAsync();
        }
        finally
        {
            IsBusy = false;
            RefreshConflicts();
        }
        // Eski araç kaldırılınca motor temiz bir sürücüyle yeniden başlatılır ve siteler yeniden test edilir.
        if (wasConnected) await ConnectAsync();
    }

    [RelayCommand]
    private void DismissNotice() => Notice = null;

    /// <summary>GitHub'da uygulamanın durumuyla doldurulmuş bir sorun formu açar (bkz. <see cref="ProblemReport"/>).</summary>
    [RelayCommand]
    private void ReportProblem()
    {
        if (UpdateService.Repo is not { } repo) return;
        var snapshot = new ProblemSnapshot(
            StatusText, StatusDetail, SelectedProfile, DnsRedirect, _secureDnsActive && IsConnected,
            Packs.Where(p => !p.IsCustom && p.Enabled).Select(p => (p.Name, p.Status switch
            {
                PackStatus.Open => "açık",
                PackStatus.Blocked => "açılmadı",
                PackStatus.Testing => "test ediliyor",
                _ => "test edilmedi",
            })).ToList(),
            Packs.Count(p => p.IsCustom),
            _engine?.LastOutputLine(),
            ConflictText);
        var failing = Packs.Where(p => !p.IsCustom && p.IsBlocked).Select(p => p.Name).ToList();
        var title = failing.Count > 0 ? $"Sorun: {string.Join(", ", failing)} açılmıyor" : "Sorun: ";
        Shell.OpenUrl(ProblemReport.IssueUrl(repo, title, ProblemReport.Describe(snapshot, UpdateService.CurrentVersion)));
    }

    [RelayCommand]
    private static void OpenLog()
    {
        if (!File.Exists(Log.FilePath)) Log.Write("Günlük oluşturuldu");
        Shell.OpenFile(Log.FilePath);
    }

    /// <summary>Motoru verilen yöntemle başlatır ve siteleri test eder; erişilebilen paket sayısını döner.</summary>
    private async Task<int> ConnectCoreAsync(BypassProfile profile, string? busyText = null)
    {
        var hosts = _settings.BuildHostList(SitePacks.All);
        if (hosts.Count == 0 && !AllSites)
        {
            await _engine!.StopAsync();
            DnsPins.Remove();
            SetOff();
            StatusDetail = "En az bir site açın veya ekleyin.";
            return 0;
        }

        var active = ActivePacks();
        IsBusy = true;
        State = ConnectionState.Busy;
        StatusText = "Bağlanıyor…";
        StatusDetail = busyText ?? $"{profile.Name} yöntemi başlatılıyor";
        foreach (var p in Packs) p.Status = p.Enabled ? PackStatus.Testing : PackStatus.None;

        try
        {
            var secureDns = await UseSecureDnsAsync();
            // Tüm siteler modunda boş liste verilir; motor --blacklist eklemez ve yöntem her bağlantıya uygulanır.
            await _engine!.StartAsync(new EngineOptions(profile, AllSites ? [] : hosts, secureDns));
            _secureDnsActive = secureDns;
            await DnsPins.ApplyAsync(_settings.BuildPinList(SitePacks.All));

            if (busyText is null) StatusDetail = "Siteler test ediliyor";
            var results = await ConnectivityTester.TestPacksAsync(active.Select(p => p.Pack));
            Log.Write($"Test ({profile.Name}): " + string.Join(", ", results.Select(r => $"{r.Key.Name}={(r.Value ? "açık" : "kapalı")}")));
            return ShowResults(profile, active, results);
        }
        catch (Exception e)
        {
            Log.Write($"Bağlanma hatası ({profile.Name}): {e.Message}");
            foreach (var p in Packs) p.Status = PackStatus.None;
            State = ConnectionState.Error;
            StatusText = "Bağlanamadı";
            StatusDetail = e.Message;
            RefreshConflicts();
            return -1;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Test sonuçlarını listeye ve durum kartına yansıtır; açılan site sayısını döner.</summary>
    private int ShowResults(BypassProfile profile, List<PackItem> active, Dictionary<SitePack, bool> results)
    {
        foreach (var p in active) p.Status = results[p.Pack] ? PackStatus.Open : PackStatus.Blocked;

        var ok = results.Count(r => r.Value);
        if (ok == active.Count)
        {
            SetOn(ConnectionState.On, "Bağlı", $"{profile.Name} yöntemi · {ok} site açık");
        }
        else
        {
            var failed = string.Join(", ", results.Where(r => !r.Value).Select(r => r.Key.Name));
            SetOn(ConnectionState.Warning, "Kısmen açık", $"{failed} açılmadı · Otomatik bul'u deneyin");
        }
        return ok;
    }

    private List<PackItem> ActivePacks() => Packs.Where(p => p.Enabled).ToList();

    private void SetOn(ConnectionState state, string text, string detail)
    {
        State = state;
        StatusText = text;
        StatusDetail = detail;
    }

    private void SetOff()
    {
        State = ConnectionState.Off;
        StatusText = "Bağlı değil";
        StatusDetail = "Başlatmak için anahtarı açın";
        foreach (var p in Packs) p.Status = PackStatus.None;
    }

    /// <summary>
    /// Ayarı kaydeder ve bağlıysa motoru yeni listeyle yeniden başlatır. Yeniden bağlanma sürerken gelen
    /// değişiklikler yok sayılmaz: sıraya tek bir yeniden bağlanma daha alınır ve o, en güncel listeyi kullanır.
    /// </summary>
    private async void SaveAndReconnect()
    {
        _settings.Save();
        if (_engine is null || !SwitchOn || _reconnectQueued) return;

        _reconnectQueued = true;
        await _gate.WaitAsync();
        try
        {
            _reconnectQueued = false;
            // Beklerken bağlantı kesilmiş ya da hata almış olabilir; o zaman yeniden başlatılmaz.
            if (IsConnected) await ConnectCoreAsync(SelectedProfile);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void RefreshConflicts()
    {
        var conflicts = _engine?.DetectConflicts() ?? [];
        ConflictText = conflicts.Count == 0 ? null : string.Join(" ", conflicts);
    }

    private static bool SafeAutoStartState()
    {
        try { return AutoStart.IsEnabled(); }
        catch (Exception) { return false; }
    }

    /// <summary>"https://www.Reddit.com/r/x" gibi girdileri "reddit.com" haline getirir.</summary>
    public static string? NormalizeDomain(string input)
    {
        var s = input.Trim().ToLowerInvariant();
        if (s.Length == 0) return null;
        if (!s.Contains("://")) s = "http://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri) || uri.HostNameType != UriHostNameType.Dns) return null;

        var host = uri.IdnHost;
        if (host.StartsWith("www.")) host = host[4..];
        return host.Contains('.') ? host : null;
    }
}
