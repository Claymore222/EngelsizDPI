using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EngelsizDPI.Core;

namespace EngelsizDPI.ViewModels;

/// <summary>Ayarlar, yedekleme, "Sorunu bul" ve sorun bildirme.</summary>
public sealed partial class MainViewModel
{
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsThemeSystem), nameof(IsThemeLight), nameof(IsThemeDark))]
    private string _theme = AppTheme.System;

    [ObservableProperty] private bool _dnsRedirect;
    [ObservableProperty] private bool _allSites;
    [ObservableProperty] private bool _connectOnLaunch;
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private bool _notifications;
    [ObservableProperty] private bool _rememberNetworks;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSettingsMessage))] private string? _settingsMessage;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasConflict))] private string? _conflictText;

    [ObservableProperty] private bool _isDiagnosing;
    [ObservableProperty] private string _diagnosisSummary = "";
    public ObservableCollection<DiagnosisItem> DiagnosisItems { get; } = [];
    public bool HasDiagnosis => DiagnosisItems.Count > 0;

    public bool IsThemeSystem => Theme == AppTheme.System;
    public bool IsThemeLight => Theme == AppTheme.Light;
    public bool IsThemeDark => Theme == AppTheme.Dark;
    public bool HasConflict => ConflictText is not null;
    public bool HasSettingsMessage => SettingsMessage is not null;

    /// <summary>Ayar nesnesindeki değerleri ekrana yazar (açılışta ve yedek geri yüklenince).</summary>
    private void ReadSettings()
    {
        DnsRedirect = _settings.DnsRedirect;
        AllSites = _settings.AllSites;
        ConnectOnLaunch = _settings.ConnectOnLaunch;
        Notifications = _settings.Notifications;
        RememberNetworks = _settings.RememberNetworks;
        Theme = AppTheme.Normalize(_settings.Theme);
        Update.AutoUpdate = _settings.AutoUpdate;
    }

    [RelayCommand]
    private void SetTheme(string theme)
    {
        Theme = AppTheme.Normalize(theme);
        _settings.Theme = Theme;
        _settings.Save();
        AppTheme.Apply(Theme);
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

    partial void OnNotificationsChanged(bool value)
    {
        if (_loading) return;
        _settings.Notifications = value;
        _settings.Save();
    }

    partial void OnRememberNetworksChanged(bool value)
    {
        if (_loading) return;
        _settings.RememberNetworks = value;
        if (!value) _networkId = null;
        _settings.Save();
    }

    /// <summary>Zamanlanmış görevi sorgular; schtasks yavaş olabildiği için açılışı bekletmez.</summary>
    private async Task LoadAutoStartAsync()
    {
        var enabled = false;
        try { enabled = await Task.Run(AutoStart.IsEnabled); }
        catch (Exception e) { Log.Write("Başlangıç ayarı okunamadı: " + e.Message); }
        ShowAutoStart(enabled);
    }

    private void ShowAutoStart(bool enabled)
    {
        _loading = true;
        StartWithWindows = enabled;
        _loading = false;
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_loading) return;
        try
        {
            AutoStart.SetEnabled(value);
            SettingsMessage = null;
        }
        catch (Exception e)
        {
            SettingsMessage = "Değiştirilemedi: " + e.Message;
            ShowAutoStart(!value);
        }
    }

    // ---- Yedekleme ----

    /// <summary>Ayarları kullanıcının seçtiği dosyaya yazar.</summary>
    public void ExportSettings(string path)
    {
        try
        {
            File.WriteAllText(path, SettingsBackup.Export(_settings));
            SettingsMessage = $"Ayarlar kaydedildi: {Path.GetFileName(path)}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SettingsMessage = "Kaydedilemedi: " + e.Message;
        }
    }

    public void ImportSettings(string path)
    {
        try
        {
            SettingsBackup.Import(SettingsBackup.ReadFile(path), _settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
            SettingsMessage = "Geri yüklenemedi: " + e.Message;
            return;
        }

        _loading = true;
        ReadSettings();
        SelectedProfile = Core.Profiles.ById(_settings.ProfileId);
        _loading = false;
        AppTheme.Apply(Theme);
        (UndoText, _removedDomain, LastAddedDomain, AddMessage) = (null, null, null, null);
        ScanResults.Clear();
        RebuildPacks();
        SettingsMessage = "Ayarlar geri yüklendi.";
        SaveAndReconnect();
    }

    // ---- Sorunu bul ----

    /// <summary>İnternet, DNS, motor, çakışan programlar ve siteleri sırayla ölçüp sade dille açıklar. Hiçbir şeyi değiştirmez.</summary>
    [RelayCommand]
    private async Task DiagnoseAsync()
    {
        if (_engine is null || IsBusy) return;
        Page = PanelPage.Help;
        IsDiagnosing = true;
        DiagnosisItems.Clear();
        try
        {
            await RunAsync(async ct =>
            {
                var online = await _services.IsOnlineAsync(ct);
                ShowConflicts(await Task.Run(_engine.DetectConflicts, ct));
                var dns = online && DnsRedirect ? await _services.FindDnsAsync(_activeDns, fresh: true, ct) : null;
                var active = ActivePacks();
                var results = online ? await _services.TestAsync(active.Select(p => p.Pack), ct) : [];
                var error = State == ConnectionState.Error ? Help?.Title : null;
                var items = Diagnosis.Explain(new(online, DnsRedirect, dns?.Name, IsConnected, error, ConflictText,
                    active.Where(p => results.ContainsKey(p.Pack)).Select(p => (p.Name, results[p.Pack])).ToList()));
                foreach (var item in items) DiagnosisItems.Add(item);
                DiagnosisSummary = Diagnosis.Summary(items);
                Log.Write($"Sorunu bul: internet={(online ? "var" : "yok")}, dns={dns?.Name ?? "yok"}, bağlı={IsConnected}, " +
                          string.Join(", ", active.Where(p => results.ContainsKey(p.Pack)).Select(p => $"{p.LogName}={results[p.Pack]}")));
            });
        }
        finally
        {
            IsDiagnosing = false;
        }
    }

    [RelayCommand]
    private void CloseDiagnosis() => DiagnosisItems.Clear();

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

    private void RefreshConflicts() => ShowConflicts(_engine?.DetectConflicts() ?? []);

    private void ShowConflicts(IReadOnlyList<string> conflicts)
    {
        ConflictText = conflicts.Count == 0 ? null : string.Join(" ", conflicts);
    }

    // ---- Bağlantılar ----

    /// <summary>GitHub'da uygulamanın durumuyla doldurulmuş bir sorun formu açar (bkz. <see cref="ProblemReport"/>).</summary>
    [RelayCommand]
    private void ReportProblem()
    {
        if (UpdateService.Repo is not { } repo) return;
        var detail = Help is { } help ? $"{StatusDetail} · {help}" : StatusDetail;
        var snapshot = new ProblemSnapshot(
            StatusText, ProblemReport.HideSites(detail, _settings.CustomDomains),
            SelectedProfile, DnsRedirect, IsConnected ? _activeDns?.Name : null,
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
    private static void OpenReleaseNotes()
    {
        if (UpdateService.Repo is { } repo) Shell.OpenUrl($"https://github.com/{repo}/releases");
    }

    [RelayCommand]
    private static void OpenLog()
    {
        if (!File.Exists(Log.FilePath)) Log.Write("Günlük oluşturuldu");
        Shell.OpenFile(Log.FilePath);
    }
}
