using System.Collections.ObjectModel;
using System.Net.NetworkInformation;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EngelsizDPI.Core;

namespace EngelsizDPI.ViewModels;

public enum ConnectionState { Off, Busy, On, Warning, Error, Paused }

/// <summary>
/// Pencerenin ve tepsinin durumu. Bölümler: bağlantı (MainViewModel.Connection), siteler (MainViewModel.Sites),
/// ayarlar ve yardım (MainViewModel.Settings).
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    public const int HomeTab = 0, SitesTab = 1, SettingsTab = 2;

    private readonly IBypassEngine? _engine;
    private readonly AppSettings _settings;
    private readonly IConnectionServices _services;
    private bool _loading = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnected), nameof(ToggleLabel), nameof(TogglePrimary), nameof(StateOn), nameof(StateBusy),
        nameof(StateError), nameof(StateWarning), nameof(StateOff), nameof(CanPause), nameof(CanTest))]
    private ConnectionState _state = ConnectionState.Off;

    [ObservableProperty] private string _statusText = "Kapalı";
    [ObservableProperty] private string _statusDetail = OffDetail;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanTest))] private bool _isBusy;

    /// <summary>Ekrandaki hata; "Ne yapmalıyım?" adımları <see cref="ShowHelpSteps"/> ile açılır.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasHelp))] private ErrorHelp? _help;
    [ObservableProperty] private bool _showHelpSteps;

    /// <summary>Kapatılabilir bilgi bandı (ör. kurulum tamamlandı).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNotice))] private string? _notice;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(OnHome), nameof(OnSites), nameof(OnSettings))]
    private int _selectedTab = HomeTab;

    /// <summary>İlk açılış ekranı: site seç, bağlan. Bitene kadar kendiliğinden bağlanılmaz.</summary>
    [ObservableProperty] private bool _isOnboarding;

    public IReadOnlyList<BypassProfile> Profiles { get; } = Core.Profiles.All;
    public UpdateViewModel Update { get; }

    /// <summary>Kullanıcı bir şey yapmadan durum değişince (koptu / düzeldi) gösterilecek Windows bildirimi: başlık, metin.</summary>
    public event Action<string, string>? NotificationRequested;

    private const string OffDetail = "Engelli siteler açılmaz";

    public bool IsConnected => State is ConnectionState.On or ConnectionState.Warning;
    private bool WantsConnection => IsConnected || State == ConnectionState.Busy;

    // Arayüz renkleri ve animasyonları bu bayraklara göre stil sınıflarıyla seçilir (temaya duyarlı).
    public bool StateOn => State == ConnectionState.On;
    public bool StateWarning => State == ConnectionState.Warning;
    public bool StateBusy => State == ConnectionState.Busy;
    public bool StateError => State == ConnectionState.Error;
    public bool StateOff => State is ConnectionState.Off or ConnectionState.Paused;

    public bool OnHome => SelectedTab == HomeTab;
    public bool OnSites => SelectedTab == SitesTab;
    public bool OnSettings => SelectedTab == SettingsTab;

    public bool HasHelp => Help is not null;
    public bool HasNotice => Notice is not null;
    public bool CanPause => IsConnected;
    public bool CanTest => IsConnected && !IsBusy;

    public string ToggleLabel => State switch
    {
        ConnectionState.On or ConnectionState.Warning => "Bağlantıyı kes",
        ConnectionState.Busy => "İptal",
        ConnectionState.Error => "Tekrar dene",
        ConnectionState.Paused => "Şimdi devam et",
        _ => "Bağlan",
    };

    /// <summary>Düğme vurgu renginde mi? Yalnızca bağlantıyı açan eylemlerde.</summary>
    public bool TogglePrimary => !IsConnected && State != ConnectionState.Busy;

    public string AppVersion => "v" + UpdateService.CurrentVersion;
    public bool CanSuggest => UpdateService.Repo is not null;

    public MainViewModel(IBypassEngine? engine, AppSettings settings, IConnectionServices? services = null, Action<Action>? post = null)
    {
        _engine = engine;
        _settings = settings;
        _services = services ?? new ConnectionServices();
        _lastTick = _services.UtcNow;
        post ??= action => Dispatcher.UIThread.Post(action);
        Update = new UpdateViewModel(settings);

        _selectedProfile = Core.Profiles.ById(settings.ProfileId);
        ReadSettings();
        RebuildPacks();
        ScanResults.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasScanResults));
        Attempts.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasAttempts));
        DiagnosisItems.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasDiagnosis));
        SitePacks.Changed += _ => post(OnCatalogChanged);

        if (_engine is null)
        {
            SetState(ConnectionState.Error, "Desteklenmiyor", "Bu işletim sistemi henüz desteklenmiyor.");
        }
        else
        {
            _engine.UnexpectedExit += (_, _) => post(OnEngineCrashed);
            RefreshConflicts();
            _isOnboarding = settings.IsFirstRun;
        }
        _loading = false;
    }

    /// <summary>Oturum açılışında / uygulama başlarken ayar açıksa bağlanır.</summary>
    public async Task StartupAsync()
    {
        _ = LoadAutoStartAsync();
        if (_engine is null) return;
        _ = TickLoopAsync();
        if (IsOnboarding || !(ConnectOnLaunch || Program.ForceConnect)) return;

        // Oturum açılışında ağ bağdaştırıcısı birkaç saniye geç hazır olabilir; aksi halde test boşuna başarısız olur.
        for (var i = 0; i < 30 && !NetworkInterface.GetIsNetworkAvailable(); i++) await Task.Delay(1000);

        // Beklerken kullanıcı kendisi bağlanmış ya da durdurmuş olabilir.
        if (State == ConnectionState.Off) await ConnectAsync();
    }

    /// <summary>İlk açılış ekranındaki "Bağlan": seçimler kaydedilir ve bağlanılır.</summary>
    [RelayCommand]
    private Task FinishOnboardingAsync()
    {
        IsOnboarding = false;
        _settings.Save();
        return ConnectAsync();
    }

    [RelayCommand]
    private void SelectTab(string tab) => SelectedTab = int.Parse(tab);

    [RelayCommand]
    private void DismissNotice() => Notice = null;

    [RelayCommand]
    private void ToggleHelpSteps() => ShowHelpSteps = !ShowHelpSteps;

    private void SetState(ConnectionState state, string text, string detail, ErrorHelp? help = null)
    {
        State = state;
        StatusText = text;
        StatusDetail = detail;
        // Aynı hata yeniden gelirse açılmış adımlar kapanmasın.
        if (help?.Title != Help?.Title) ShowHelpSteps = false;
        Help = help;
    }
}
