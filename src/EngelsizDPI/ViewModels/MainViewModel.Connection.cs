using System.Collections.ObjectModel;
using System.Net.NetworkInformation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EngelsizDPI.Core;

namespace EngelsizDPI.ViewModels;

/// <summary>Bağlanma, durdurma, Otomatik bul ve bağlıyken yapılan denetimler.</summary>
public sealed partial class MainViewModel
{
    private static readonly TimeSpan HealthInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    /// <summary>Art arda yapılan değişiklikler (birkaç siteyi peş peşe açmak) tek yeniden bağlanmada toplanır.</summary>
    private static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(1.5);
    /// <summary>Motor bu süre içinde ikinci kez çökerse kendiliğinden yeniden bağlanılmaz; döngüye girilmesin.</summary>
    private static readonly TimeSpan RecoveryWindow = TimeSpan.FromMinutes(10);

    private const string DnsFallbackNotice =
        "Güvenli DNS'e şu an ulaşılamıyor. İnternetiniz kesilmesin diye bu bağlantıda normal DNS kullanılıyor; " +
        "sunucu düzelince kendiliğinden geri geçilir.";

    // Motor işlemleri _gate ile sıraya girer. Uzun süren işlem _operation ile iptal edilebilir: kullanıcı "Bağlantıyı kes"
    // ya da "Çıkış" dediğinde bir dakikalık Otomatik bul'un bitmesi beklenmez.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _operation;
    private int _stopRequests;
    private int _changeVersion;

    private DateTime _lastTick;
    private DateTime _lastHealthCheck;
    private DateTime _networkChangedAt = DateTime.MinValue;
    private DateTime _lastRecovery = DateTime.MinValue;
    private DateTime? _connectedSince;
    private DateTime? _lastTestAt;
    private DateTime _pausedUntil;
    private bool _problemAnnounced;

    /// <summary>Çalışan motorun DNS sorgularını yönlendirdiği sunucu; yönlendirme yoksa null.</summary>
    private DnsServer? _activeDns;
    private string? _networkId;
    /// <summary>Kullanıcının son yöntem seçiminin kaydı; bağlanma bunu bekler ki seçim eski kayıtla ezilmesin.</summary>
    private Task _choosing = Task.CompletedTask;

    [ObservableProperty] private BypassProfile _selectedProfile;
    [ObservableProperty] private string? _lastTestText;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanTest))] private bool _isSearching;

    /// <summary>Bağlanmanın ne kadarı bitti (0–1); kapının çerçevesi bununla dolar.</summary>
    [ObservableProperty] private double _progress;

    /// <summary>"Kısmen açık" iken açılan en az bir site var mı? Kapı buna göre yarım açık ya da kapalı görünür.</summary>
    [ObservableProperty] private bool _someOpen;

    /// <summary>Otomatik bul sürerken ekranda duran küçük kapılar; her yöntem için bir tane.</summary>
    public IReadOnlyList<MethodStep> Steps { get; } = Core.Profiles.All.Select(p => new MethodStep(p.Name)).ToList();

    /// <summary>Son Otomatik bul'da denenen yöntemler.</summary>
    public ObservableCollection<MethodAttempt> Attempts { get; } = [];
    public bool HasAttempts => Attempts.Count > 0;

    private List<PackItem> ActivePacks() => Packs.Where(p => p.Enabled).ToList();

    // ---- İşlem sırası ----

    /// <summary>İşlemi sırası gelince çalıştırır. İptal edilirse ve ardından durdurma gelmiyorsa bağlantı kapatılır.</summary>
    private async Task RunAsync(Func<CancellationToken, Task> work)
    {
        await _gate.WaitAsync();
        await RunHoldingGateAsync(work);
    }

    private async Task RunHoldingGateAsync(Func<CancellationToken, Task> work)
    {
        using var cts = new CancellationTokenSource();
        _operation = cts;
        try
        {
            // Sırada beklerken kullanıcı durdurmak istediyse bu işlemin anlamı kalmadı.
            if (_stopRequests == 0) await work(cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (_stopRequests == 0) await StopCoreAsync();
        }
        finally
        {
            _operation = null;
            _gate.Release();
        }
    }

    /// <summary>Süren işlemi iptal edip bağlantıyı kapatır, ardından verilen durumu yazar.</summary>
    private async Task StopAsync(Action? then = null)
    {
        if (_engine is null) return;
        _stopRequests++;
        _operation?.Cancel();
        await _gate.WaitAsync();
        try
        {
            await StopCoreAsync();
            then?.Invoke();
        }
        finally
        {
            _stopRequests--;
            _gate.Release();
        }
    }

    private async Task StopCoreAsync()
    {
        await _engine!.StopAsync();
        _services.RemovePins();
        _activeDns = null;
        _connectedSince = null;
        LastTestText = null;
        IsBusy = false;
        foreach (var p in Packs) p.Status = PackStatus.None;
        SetState(ConnectionState.Off, "Kapalı", OffDetail);
        _problemAnnounced = false;
    }

    // ---- Kullanıcı eylemleri ----

    // Eşzamanlı çalışabilmeli: bağlanma sürerken aynı düğme "İptal" olur.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ToggleAsync()
    {
        if (IsSearching)
        {
            // Durdurma değil iptal: arama başlamadan önceki bağlantı geri gelir (bkz. AutoFindAsync).
            _operation?.Cancel();
            return Task.CompletedTask;
        }
        return WantsConnection ? DisconnectAsync() : ConnectAsync();
    }

    public Task DisconnectAsync() => StopAsync();

    public async Task ConnectAsync()
    {
        if (_engine is null) return;
        // Hemen yazılır: aşağıdaki beklemeler sırasında ikinci tıklama yeni bir bağlanma başlatmasın.
        ShowConnecting("Hazırlanıyor");
        await RunAsync(async ct =>
        {
            ShowConnecting("Hazırlanıyor");
            await UseNetworkMethodAsync();
            var opened = await ConnectCoreAsync(SelectedProfile, ct);
            await ConfirmProfileAsync(opened, ct);
        });
        MarkSeen();
    }

    /// <summary>Kullanıcının başlattığı işlemin sonucu ekranda görünür; sonradan ayrıca bildirilmez.</summary>
    private void MarkSeen() => _problemAnnounced = State is ConnectionState.Warning or ConnectionState.Error;

    /// <summary>Bağlantıyı bir süreliğine kapatır; süre dolunca kendiliğinden açılır.</summary>
    /// <param name="minutes">"0": kullanıcı açana kadar.</param>
    [RelayCommand]
    private Task PauseAsync(string minutes) => StopAsync(() =>
    {
        var m = int.Parse(minutes);
        _pausedUntil = m == 0 ? DateTime.MaxValue : _services.UtcNow.AddMinutes(m);
        SetState(ConnectionState.Paused, "Ara verildi", PausedText(_services.UtcNow));
        Log.Write(m == 0 ? "Kullanıcı durdurdu" : $"Kullanıcı {m} dakika durdurdu");
    });

    private string PausedText(DateTime now) => _pausedUntil == DateTime.MaxValue
        ? "Siz açana kadar kapalı kalacak"
        : TimeText.In(_pausedUntil - now) + " kendiliğinden açılacak";

    /// <summary>Yöntemleri sırayla dener ve etkin sitelerin hepsini açan ilkini seçer.</summary>
    [RelayCommand]
    private Task AutoFindAsync() => _engine is null ? Task.CompletedTask : RunAsync(async ct =>
    {
        await _choosing;
        await ReadNetworkAsync(); // Sonuç doğru ağa kaydedilsin.
        var original = SelectedProfile;
        var wasConnected = IsConnected;
        try
        {
            await AutoFindCoreAsync(ct);
            MarkSeen();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested && wasConnected && _stopRequests == 0)
        {
            // Arama iptal edildi: önceki bağlantı geri gelir. Bu bağlanma da iptal edilebilmeli.
            using var restore = new CancellationTokenSource();
            _operation = restore;
            await ConnectCoreAsync(original, restore.Token);
        }
    });

    /// <summary>Siteleri motora dokunmadan yeniden test eder.</summary>
    [RelayCommand]
    private async Task TestAllAsync()
    {
        if (_engine is null || !IsConnected) return;
        await RunAsync(async ct =>
        {
            if (!IsConnected) return;
            var packs = ActivePacks();
            foreach (var p in packs) p.Status = PackStatus.Testing;
            await MeasureAsync(packs, ct);
            if (!_engine.IsRunning) return;
            ShowResults();
            MarkSeen();
        });
    }

    // ---- Bağlanma ----

    private void ShowConnecting(string detail)
    {
        IsBusy = true;
        SetState(ConnectionState.Busy, IsSearching ? "Çözüm aranıyor" : "Bağlanıyor", detail);
    }

    /// <summary>Motoru verilen yöntemle başlatır ve siteleri test eder; açılan site sayısını, motor başlatılamadıysa -1 döner.</summary>
    private async Task<int> ConnectCoreAsync(BypassProfile profile, CancellationToken ct, string? busyText = null)
    {
        var hosts = _settings.BuildHostList(SitePacks.All);
        if (hosts.Count == 0 && !AllSites)
        {
            await StopCoreAsync();
            IsBusy = false;
            StatusDetail = "Önce açmak istediğiniz bir site ekleyin";
            return 0;
        }

        ShowConnecting(busyText ?? "Kapı aralanıyor");
        Progress = 0.1;
        foreach (var p in Packs) p.Status = p.Enabled ? PackStatus.Testing : PackStatus.None;

        try
        {
            var dns = await ChooseDnsAsync(ct);
            // Tüm siteler modunda boş liste verilir; motor --blacklist eklemez ve yöntem her bağlantıya uygulanır.
            await _engine!.StartAsync(new EngineOptions(profile, AllSites ? [] : hosts, dns), ct);
            _activeDns = dns;
            await _services.ApplyPinsAsync(_settings.BuildPinList(SitePacks.All), ct);

            if (busyText is null) StatusDetail = "Siteler deneniyor";
            Progress = 0.25;
            await MeasureAsync(ActivePacks(), ct);
            Log.Write($"Test ({profile.Name}): " + string.Join(", ", ActivePacks().Select(p => $"{p.LogName}={(p.IsOpen ? "açık" : "kapalı")}")));

            // Motor testler sürerken kapandıysa sonuçlar anlamsızdır.
            if (!_engine.IsRunning) throw new EngineException(ErrorHelp.EngineExited(_engine.LastOutputLine()));
            _connectedSince ??= _services.UtcNow;
            _lastHealthCheck = _services.UtcNow;
            return ShowResults();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            Log.Write($"Bağlanma hatası ({profile.Name}): {e.Message}");
            ShowEngineError("Bağlanamadı", (e as EngineException)?.Help ?? ErrorHelp.Unexpected(e));
            RefreshConflicts();
            return -1;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowEngineError(string status, ErrorHelp help)
    {
        _connectedSince = null;
        LastTestText = null;
        foreach (var p in Packs) p.Status = PackStatus.None;
        SetState(ConnectionState.Error, status, "Siteler şu an açılmıyor", help);
    }

    /// <summary>
    /// Yanıt veren DNS sunucusunu seçer; hiçbiri vermiyorsa yönlendirme bu bağlantıda kapatılır. Açık kalsaydı bilgisayarda
    /// hiçbir alan adı çözülmezdi. İnternet hiç yokken karar verilmez (sağlık denetimi bağlantı gelince yeniden bakar).
    /// </summary>
    private async Task<DnsServer?> ChooseDnsAsync(CancellationToken ct)
    {
        if (!DnsRedirect) return null;
        var server = await _services.FindDnsAsync(_activeDns, fresh: false, ct);
        if (server is not null)
        {
            if (Notice == DnsFallbackNotice) Notice = null;
            if (server != SecureDns.Servers[0]) Log.Write($"Güvenli DNS: yedek sunucu kullanılıyor ({server.Name})");
            return server;
        }
        if (!await _services.IsOnlineAsync(ct)) return _activeDns ?? SecureDns.Servers[0];

        Log.Write("Güvenli DNS'e ulaşılamadı; bu bağlantıda normal DNS kullanılıyor");
        Notice = DnsFallbackNotice;
        return null;
    }

    private async Task MeasureAsync(List<PackItem> packs, CancellationToken ct)
    {
        var results = await _services.TestAsync(packs.Select(p => p.Pack), ct, (pack, result) =>
        {
            // İptal edilen testin geç kalan sonucu kapanmış bağlantının satırlarına yazılmasın.
            if (ct.IsCancellationRequested) return;
            Show(pack.Id, result);
            if (StateBusy) Progress += 0.75 / packs.Count;
        });
        // Test sürerken site listesi arka planda yenilenmiş ve satırlar değişmiş olabilir; sonuç kimliğe göre yazılır.
        foreach (var (pack, result) in results) Show(pack.Id, result);
        _lastTestAt = _services.UtcNow;
        LastTestText = "Son test: az önce";

        void Show(string id, SiteResult result) => ActivePacks().FirstOrDefault(p => p.Pack.Id == id)?.SetResult(result);
    }

    /// <summary>Site durumlarını ana duruma yansıtır; açık site sayısını döner.</summary>
    private int ShowResults()
    {
        // Henüz test edilmemiş satırlar (listeye az önce eklenen) kapalı sayılmaz.
        var active = ActivePacks().Where(p => p.IsOpen || p.IsBlocked).ToList();
        var closed = active.Where(p => p.IsBlocked).ToList();
        if (closed.Count == 0)
        {
            SetState(ConnectionState.On, "Bağlı", OpenText(_services.UtcNow));
            return active.Count;
        }

        var allClosed = closed.Count == active.Count;
        SomeOpen = !allClosed;
        SetState(ConnectionState.Warning, allClosed ? "Siteler açılmıyor" : "Kısmen açık",
            allClosed ? "Bağlantı çalışıyor ama hiçbir site yanıt vermedi" : $"{active.Count} sitenin {active.Count - closed.Count} tanesi açık",
            ErrorHelp.SitesClosed(closed.Select(p => p.Name).ToList(),
                closed.Where(p => p.LastResult == SiteResult.Timeout).Select(p => p.Name).ToList()));
        return active.Count - closed.Count;
    }

    private string OpenText(DateTime now) => TimeText.OpenFor(now - (_connectedSince ?? now));

    // ---- Yöntem seçimi ----

    partial void OnSelectedProfileChanged(BypassProfile value)
    {
        if (_loading || value is null) return;
        _choosing = ConfirmChoiceAsync(value);
    }

    /// <summary>
    /// Kullanıcının seçtiği yöntemi şu an bağlı olunan ağa kaydeder. Ağ burada yeniden okunur: bağlı değilken henüz
    /// bilinmez ya da eskimiş olur ve seçim, ağın eski yöntemiyle geri alınırdı.
    /// </summary>
    private async Task ConfirmChoiceAsync(BypassProfile method)
    {
        await ReadNetworkAsync();
        _settings.ConfirmMethod(_networkId, method.Id);
        SaveAndReconnect();
    }

    private async Task ReadNetworkAsync()
    {
        _networkId = RememberNetworks ? await _services.GetNetworkIdAsync() : null;
        _settings.AdoptFirstNetwork(_networkId);
    }

    /// <summary>Yöntemi kullanıcı seçmiş gibi kaydetmeden değiştirir.</summary>
    private void ShowProfile(BypassProfile profile)
    {
        _loading = true;
        SelectedProfile = profile;
        _loading = false;
    }

    /// <summary>Bağlı olunan ağı öğrenir ve o ağda doğrulanmış yöntem varsa ona geçer; yöntem değiştiyse true.</summary>
    private async Task<bool> UseNetworkMethodAsync()
    {
        await _choosing;
        await ReadNetworkAsync();
        // Ağ okunamıyorsa ya da ilk kez görülüyorsa seçili yöntemle devam edilir.
        if (_settings.MethodFor(_networkId) is not { } id || Core.Profiles.ById(id) is var method && method == SelectedProfile) return false;
        Log.Write($"Bu ağ için hatırlanan yöntem: {method.Name}");
        ShowProfile(method);
        return true;
    }

    /// <summary>
    /// Bu ağda ilk bağlantı: seçili yöntem siteleri açmıyorsa Otomatik bul kendiliğinden bir kez çalışır; başka
    /// operatördeki kullanıcı "Kısmen açık" görüp ne yapacağını aramak zorunda kalmasın. Sonuç ne olursa olsun yöntem
    /// doğrulanmış sayılır; Otomatik bul her bağlanışta tekrar çalışmaz.
    /// </summary>
    private async Task ConfirmProfileAsync(int opened, CancellationToken ct)
    {
        // Motor hiç başlamadıysa (hata) yöntem hakkında bir şey öğrenilmedi.
        if (_settings.IsMethodConfirmed(_networkId) || opened < 0 || !IsConnected) return;

        if (opened < ActivePacks().Count)
        {
            // İnternet yokken bütün yöntemler başarısız görünür; bağlantı gelince sonraki açılışta denenir.
            if (opened == 0 && !await _services.IsOnlineAsync(ct)) return;

            var before = SelectedProfile;
            Log.Write($"Bu ağda ilk bağlantı: {before.Name} yöntemi siteleri açmadı, Otomatik bul çalışıyor");
            // Motor yarıda açılamaz olduysa yöntem doğrulanmış sayılmaz.
            if (!await AutoFindCoreAsync(ct)) return;
            if (SelectedProfile != before)
                Notice = $"Bağlantınızda en iyi çalışan yöntem otomatik olarak seçildi: {SelectedProfile.Name}.";
        }

        _settings.ConfirmMethod(_networkId, SelectedProfile.Id);
        _settings.Save();
    }

    /// <summary>Otomatik bul (bkz. <see cref="MethodFinder"/>). Motor başlatılamadığı için sonuç alınamadıysa false.</summary>
    private async Task<bool> AutoFindCoreAsync(CancellationToken ct)
    {
        var current = SelectedProfile;
        Attempts.Clear();
        var siteCount = ActivePacks().Count;
        if (siteCount == 0)
        {
            // Test edilecek site yok; yöntemler karşılaştırılamaz.
            await ConnectCoreAsync(current, ct);
            return false;
        }

        IsSearching = true;
        foreach (var step in Steps) (step.Trying, step.Tried) = (false, false);
        try
        {
            var result = await MethodFinder.FindAsync(Profiles, current, siteCount, async i =>
            {
                // Yöntemler baştan sırayla denenir: öncekiler bitmiştir.
                for (var s = 0; s < Steps.Count; s++) (Steps[s].Trying, Steps[s].Tried) = (s == i, s < i);
                var score = await ConnectCoreAsync(Profiles[i], ct, $"{Profiles[i].Name} yöntemi deneniyor");
                if (score >= 0) Attempts.Add(DescribeAttempt(Profiles[i]));
                return score;
            });

            var reopened = result.NeedsReconnect ? await ConnectCoreAsync(result.Choice, ct) : (int?)null;
            // Yeniden bağlanma da bittikten sonra kaydedilir: arama iptal edilirse eski yöntem değişmemiş olur.
            if (result.Choice != current)
            {
                ShowProfile(result.Choice);
                _settings.ProfileId = result.Choice.Id;
            }

            if (result.EngineFailed || reopened < 0)
            {
                Log.Write($"Otomatik bul: motor başlatılamadı, arama yarıda kaldı; yöntem: {result.Choice.Name}");
                _settings.Save();
                return false;
            }
            if (!result.AnyOpened) Log.Write($"Otomatik bul: hiçbir yöntem site açmadı, {current.Name} yöntemi korunuyor");

            foreach (var a in Attempts) a.Chosen = a.Id == result.Choice.Id;
            _settings.ConfirmMethod(_networkId, result.Choice.Id);
            _settings.Save();
            return true;
        }
        finally
        {
            IsSearching = false;
        }
    }

    private MethodAttempt DescribeAttempt(BypassProfile method)
    {
        var active = ActivePacks();
        var open = active.Where(p => p.IsOpen).Select(p => p.Name).ToList();
        var closed = active.Where(p => !p.IsOpen).Select(p => p.Name).ToList();
        var parts = new List<string>();
        if (open.Count > 0) parts.Add("Açıldı: " + string.Join(", ", open));
        if (closed.Count > 0) parts.Add("Açılmadı: " + string.Join(", ", closed));
        return new(method.Id, method.Name, $"{open.Count}/{active.Count}", string.Join(" · ", parts));
    }

    // ---- Bağlıyken yapılan denetimler ----

    /// <summary>
    /// 15 saniyede bir: ekrandaki süreleri yeniler, geçici durdurmanın süresini izler, gerekiyorsa siteleri denetler.
    /// Arayüz iş parçacığında çalışır; durum değişiklikleri güvenlidir.
    /// </summary>
    private async Task TickLoopAsync()
    {
        NetworkChange.NetworkAddressChanged += (_, _) => _networkChangedAt = _services.UtcNow;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        _lastTick = _services.UtcNow;
        while (await timer.WaitForNextTickAsync())
        {
            try { await TickAsync(); }
            catch (Exception e) { Log.Write("Denetim hatası: " + e.Message); }
        }
    }

    internal async Task TickAsync()
    {
        var now = _services.UtcNow;
        // Zamanlayıcı uzun süre çalışmadıysa bilgisayar uykudaydı.
        var slept = now - _lastTick > TimeSpan.FromMinutes(1);
        _lastTick = now;

        if (_lastTestAt is { } test && LastTestText is not null) LastTestText = "Son test: " + TimeText.Ago(now - test);
        if (State == ConnectionState.On) StatusDetail = OpenText(now);
        if (State == ConnectionState.Paused)
        {
            // Bitiş zamanı saklandığı için süre uykudayken de işler.
            if (now >= _pausedUntil) await ConnectAsync();
            else StatusDetail = PausedText(now);
            return;
        }

        var reason = slept ? "uykudan uyanma"
            // Ağ değişikliğinden sonra bağlantının oturması beklenir.
            : _networkChangedAt > _lastHealthCheck && now - _networkChangedAt > TimeSpan.FromSeconds(10) ? "ağ değişti"
            : now - _lastHealthCheck >= HealthInterval ? "periyodik"
            : null;
        if (reason is not null) await HealthCheckAsync(reason);
    }

    /// <summary>
    /// Yalnızca bozulmaya tepki verir: daha önce açık olan bir site kapandıysa ya da güvenli DNS'in durumu değiştiyse
    /// yeniden bağlanır; yine olmazsa Otomatik bul'u dener. Tek bir başarısız test yeterli sayılmaz, birkaç saniye sonra
    /// yeniden denenir. Baştan beri açılmayan bir site (ör. kapanmış bir özel site) her denetimde motoru yeniden
    /// başlatmasın diye yok sayılır.
    /// </summary>
    internal async Task HealthCheckAsync(string reason)
    {
        _lastHealthCheck = _services.UtcNow;
        // Kullanıcı o sırada bağlanıyor ya da ayar değiştiriyorsa bu tur atlanır.
        if (_engine is null || !IsConnected || !await _gate.WaitAsync(0)) return;
        await RunHoldingGateAsync(async ct =>
        {
            try
            {
                await HealthCheckCoreAsync(reason, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Log.Write("Sağlık denetimi hatası: " + e.Message);
            }
        });
        Announce();
    }

    private async Task HealthCheckCoreAsync(string reason, CancellationToken ct)
    {
        // İnternet yokken siteler de açılmaz; bu durumda bir şey değiştirilmez.
        if (!await _services.IsOnlineAsync(ct)) return;

        if (await UseNetworkMethodAsync())
        {
            Log.Write($"Sağlık denetimi ({reason}): başka bir ağa geçildi, {SelectedProfile.Name} yöntemiyle yeniden bağlanılıyor");
            await ConnectCoreAsync(SelectedProfile, ct);
            return;
        }

        if (DnsRedirect && await DnsChangedAsync(ct))
        {
            Log.Write($"Sağlık denetimi ({reason}): güvenli DNS " +
                      (_activeDns is null ? "yeniden yanıt veriyor" : $"({_activeDns.Name}) yanıt vermiyor") + ", yeniden bağlanılıyor");
            await ConnectCoreAsync(SelectedProfile, ct);
            return;
        }

        // CDN adresleri değişebilir; onarılan adlar her denetimde yeniden çözülür.
        await _services.ApplyPinsAsync(_settings.BuildPinList(SitePacks.All), ct);

        var wasOpen = ActivePacks().Where(p => p.IsOpen).ToList();
        if (wasOpen.Count == 0)
        {
            // Kesinti geçtiyse durum motora dokunmadan düzelir.
            await MeasureAsync(ActivePacks(), ct);
            if (_engine!.IsRunning) ShowResults();
            return;
        }

        var lost = await StillClosedAsync(wasOpen, ct);
        if (lost.Count > 0)
        {
            await _services.DelayAsync(RetryDelay, ct);
            lost = await StillClosedAsync(lost, ct);
        }
        if (!_engine!.IsRunning) return; // Çökme ayrıca ele alınır (bkz. OnEngineCrashed).
        if (lost.Count == 0)
        {
            _lastTestAt = _services.UtcNow;
            LastTestText = "Son test: az önce";
            if (!_settings.IsMethodConfirmed(_networkId) && ActivePacks().All(p => p.IsOpen))
            {
                _settings.ConfirmMethod(_networkId, SelectedProfile.Id);
                _settings.Save();
            }
            return;
        }

        Log.Write($"Sağlık denetimi ({reason}): {string.Join(", ", lost.Select(p => p.LogName))} kapandı, yeniden bağlanılıyor");
        // Motor başlatılamadıysa sorun yöntemde değildir; Otomatik bul çözmez.
        if (await ConnectCoreAsync(SelectedProfile, ct) < 0) return;
        var lostIds = lost.Select(p => p.Pack.Id).ToHashSet();
        if (!ActivePacks().Any(p => p.IsBlocked && lostIds.Contains(p.Pack.Id))) return;
        // Yeniden bağlanırken internet gittiyse yöntemleri denemek boşunadır.
        if (!await _services.IsOnlineAsync(ct)) return;

        Log.Write($"Sağlık denetimi: {SelectedProfile.Name} yöntemi artık açmıyor, Otomatik bul deneniyor");
        await AutoFindCoreAsync(ct);
    }

    /// <summary>Siteleri ekrandaki durumlarını değiştirmeden test eder, kapalı çıkanları döner.</summary>
    private async Task<List<PackItem>> StillClosedAsync(List<PackItem> packs, CancellationToken ct)
    {
        var results = await _services.TestAsync(packs.Select(p => p.Pack), ct);
        return packs.Where(p => results[p.Pack] != SiteResult.Open).ToList();
    }

    /// <summary>Kullanılan sunucu üst üste iki denemede de yanıt vermiyorsa ya da hiç yokken biri düzeldiyse true.</summary>
    private async Task<bool> DnsChangedAsync(CancellationToken ct)
    {
        if (await _services.FindDnsAsync(_activeDns, fresh: true, ct) == _activeDns) return false;
        await _services.DelayAsync(RetryDelay, ct);
        return await _services.FindDnsAsync(_activeDns, fresh: true, ct) != _activeDns;
    }

    /// <summary>goodbyedpi kendiliğinden kapandı: bir kez sessizce yeniden bağlanılır, yine kapanırsa kullanıcıya bırakılır.</summary>
    private async void OnEngineCrashed()
    {
        // Bağlanma sürerken kapanırsa hatayı bağlanma işlemi kendisi gösterir.
        if (!IsConnected) return;
        var now = _services.UtcNow;
        if (now - _lastRecovery > RecoveryWindow)
        {
            _lastRecovery = now;
            Log.Write("Motor kapandı, bir kez kendiliğinden yeniden bağlanılıyor");
            await RunAsync(async ct =>
            {
                if (!_engine!.IsRunning && IsConnected) await ConnectCoreAsync(SelectedProfile, ct);
            });
        }
        else
        {
            ShowEngineError("Bağlantı koptu", ErrorHelp.EngineExited(_engine!.LastOutputLine()));
        }
        Announce();
    }

    /// <summary>Kullanıcı bir şey yapmadan durum bozulduysa ya da düzeldiyse bildirim ister; aynı sorun bir kez bildirilir.</summary>
    private void Announce()
    {
        var problem = State is ConnectionState.Warning or ConnectionState.Error;
        if (problem == _problemAnnounced || State is ConnectionState.Off or ConnectionState.Paused or ConnectionState.Busy) return;
        _problemAnnounced = problem;
        if (!Notifications) return;
        if (problem) NotificationRequested?.Invoke(StatusText, (Help?.Title ?? StatusDetail) + " Ayrıntı için uygulamayı açın.");
        else NotificationRequested?.Invoke("Bağlantı düzeldi", "Siteler yeniden açılıyor.");
    }

    /// <summary>
    /// Ayarı kaydeder ve bağlıysa motoru yeni ayarla yeniden başlatır. Art arda gelen değişikliklerden yalnızca sonuncusu
    /// yeniden bağlanır; o da en güncel listeyi kullanır.
    /// </summary>
    private async void SaveAndReconnect()
    {
        _settings.Save();
        if (_engine is null || !WantsConnection) return;

        var version = ++_changeVersion;
        await _services.DelayAsync(SettleDelay, CancellationToken.None);
        if (version != _changeVersion) return;
        await ReconnectAsync();
    }

    private Task ReconnectAsync() => RunAsync(async ct =>
    {
        // Beklerken bağlantı kesilmiş ya da hata almış olabilir; o zaman yeniden başlatılmaz.
        if (!IsConnected) return;
        await ConnectCoreAsync(SelectedProfile, ct);
        MarkSeen();
    });
}
