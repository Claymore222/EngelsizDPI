using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using EngelsizDPI.Core;
using EngelsizDPI.ViewModels;
using EngelsizDPI.Views;

namespace EngelsizDPI;

public partial class App : Application
{
    private IBypassEngine? _engine;
    private MainViewModel? _vm;
    private MainWindow? _window;
    private TrayIcon? _tray;
    private NativeMenuItem? _toggleItem;
    private NativeMenuItem? _testItem;
    private NativeMenuItem? _pauseItem;
    private readonly List<(BypassProfile Method, NativeMenuItem Item)> _methodItems = [];
    private NativeMenuItem? _updateItem;
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private bool _exiting;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try { _engine = EngineFactory.Create(); }
            catch (PlatformNotSupportedException) { _engine = null; }

            var settings = AppSettings.Load();
            AppTheme.Apply(settings.Theme);
            _vm = new MainViewModel(_engine, settings);
            _vm.PropertyChanged += OnViewModelChanged;
            _vm.NotificationRequested += ShowNotification;
            _window = new MainWindow { DataContext = _vm };

            CreateTrayIcon();
            if (!Program.StartInTray) _window.Show();

            Program.ShowRequested += () => Dispatcher.UIThread.Post(ShowWindow);
            Program.ExitRequested += () => Dispatcher.UIThread.Post(() => _ = ExitAsync());
            if (Program.JustInstalled)
                _vm.Notice = "EngelsizDPI kuruldu. Artık Başlat menüsünden ve masaüstünden açabilirsiniz; indirdiğiniz dosyayı silebilirsiniz.";
            // Tepsiden çıkışta da, Windows kapanırken de çalışır.
            desktop.Exit += (_, _) =>
            {
                StartupHealth.MarkCurrentHealthy();
                _engine?.Dispose();
                DnsPins.Remove();
            };

            _vm.Update.PropertyChanged += OnUpdateChanged;
            _vm.Update.RestartRequested += path => _ = RestartForUpdateAsync(path);
            _ = ConfirmHealthyAsync();
            StartPackRefresh();

            _ = _vm.StartupAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Uygulama bir süre sorunsuz çalışınca açılışı sağlıklı sayar (bkz. <see cref="StartupHealth"/>), ardından
    /// güncelleme denetimlerini başlatır. Denetim önceki sürümün (.old) yedeğini sildiği için önce sağlık gelir.
    /// </summary>
    private async Task ConfirmHealthyAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(10));
        if (_exiting) return;
        StartupHealth.MarkCurrentHealthy();
        if (OperatingSystem.IsWindows()) _ = Task.Run(NativeExtraction.CleanupOldVersions);
        _vm!.Update.StartBackgroundChecks();
    }

    /// <summary>Site listesini açılıştan kısa süre sonra ve ardından 6 saatte bir GitHub'dan yeniler.</summary>
    private static void StartPackRefresh() => _ = Task.Run(async () =>
    {
        await Task.Delay(TimeSpan.FromSeconds(5));
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        do
        {
            await SitePacks.RefreshAsync();
        } while (await timer.WaitForNextTickAsync());
    });

    private void CreateTrayIcon()
    {
        _toggleItem = new NativeMenuItem(_vm!.ToggleLabel);
        _toggleItem.Click += (_, _) => _vm.ToggleCommand.Execute(null);

        _testItem = new NativeMenuItem("Şimdi test et") { Command = _vm.TestAllCommand, IsEnabled = _vm.CanTest };
        _pauseItem = new NativeMenuItem("Geçici durdur")
        {
            IsEnabled = _vm.CanPause,
            Menu =
            [
                new NativeMenuItem("15 dakika") { Command = _vm.PauseCommand, CommandParameter = "15" },
                new NativeMenuItem("1 saat") { Command = _vm.PauseCommand, CommandParameter = "60" },
                new NativeMenuItem("Ben açana kadar") { Command = _vm.PauseCommand, CommandParameter = "0" },
            ],
        };

        var methods = new NativeMenu();
        foreach (var method in _vm.Profiles)
        {
            var item = new NativeMenuItem(method.Name) { ToggleType = MenuItemToggleType.Radio, IsChecked = method == _vm.SelectedProfile };
            item.Click += (_, _) =>
            {
                if (!_vm.IsBusy) _vm.SelectedProfile = method;
                MarkSelectedMethod();
            };
            _methodItems.Add((method, item));
            methods.Add(item);
        }
        methods.Add(new NativeMenuItemSeparator());
        methods.Add(new NativeMenuItem("Otomatik bul") { Command = _vm.AutoFindCommand });

        var showItem = new NativeMenuItem("Göster");
        showItem.Click += (_, _) => ShowWindow();

        _updateItem = new NativeMenuItem("Güncelle") { IsVisible = false };
        _updateItem.Click += (_, _) =>
        {
            ShowWindow();
            _vm.Update.UpdateNowCommand.Execute(null);
        };

        var exitItem = new NativeMenuItem("Çıkış");
        exitItem.Click += async (_, _) => await ExitAsync();

        _tray = new TrayIcon
        {
            ToolTipText = "EngelsizDPI — " + _vm.StatusText,
            Icon = CreateStatusIcon(_vm.State),
            Menu =
            [
                showItem, new NativeMenuItemSeparator(),
                _toggleItem, _pauseItem, _testItem, new NativeMenuItem("Yöntem") { Menu = methods },
                new NativeMenuItemSeparator(), _updateItem, exitItem,
            ],
            IsVisible = true,
        };
        _tray.Clicked += (_, _) => ShowWindow();
        TrayIcon.SetIcons(this, [_tray]);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_tray is null || _vm is null) return;
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.State):
                _tray.Icon = CreateStatusIcon(_vm.State);
                break;
            case nameof(MainViewModel.StatusText):
                _tray.ToolTipText = "EngelsizDPI — " + _vm.StatusText;
                break;
            case nameof(MainViewModel.ToggleLabel):
                _toggleItem!.Header = _vm.ToggleLabel;
                break;
            case nameof(MainViewModel.CanTest):
                _testItem!.IsEnabled = _vm.CanTest;
                break;
            case nameof(MainViewModel.CanPause):
                _pauseItem!.IsEnabled = _vm.CanPause;
                break;
            case nameof(MainViewModel.SelectedProfile):
                MarkSelectedMethod();
                break;
        }
    }

    private void MarkSelectedMethod()
    {
        foreach (var (method, item) in _methodItems) item.IsChecked = method == _vm!.SelectedProfile;
    }

    /// <summary>Pencere öndeyse kullanıcı durumu zaten görüyordur; bildirim yalnızca pencere arkadayken ya da gizliyken çıkar.</summary>
    private void ShowNotification(string title, string text)
    {
        if (!OperatingSystem.IsWindows() || _tray is null || _window is { IsVisible: true, IsActive: true }) return;
        TrayBalloon.Show(_tray, title, text, warning: !_vm!.StateOn);
    }

    private void OnUpdateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_updateItem is null || _vm is null) return;
        _updateItem.IsVisible = _vm.Update.IsAvailable && UpdateService.CanSelfUpdate;
        _updateItem.Header = _vm.Update.TrayLabel;
    }

    /// <summary>Motoru durdurur, exe'yi yeni sürümle değiştirir ve yeni sürümü aynı durumda başlatır.</summary>
    private async Task RestartForUpdateAsync(string newExe)
    {
        if (_vm is null || _exiting) return;

        var args = new List<string>();
        if (_vm.IsConnected) args.Add("--connect");
        if (_window is not { IsVisible: true }) args.Add("--tray");

        _exiting = true;
        StartupHealth.MarkCurrentHealthy();
        await _vm.DisconnectAsync();
        try
        {
            UpdateService.ApplyAndRestart(newExe, args);
        }
        catch (Exception e)
        {
            _exiting = false;
            _vm.Update.ReportApplyFailure(e);
            if (args.Contains("--connect")) await _vm.ConnectAsync();
            return;
        }

        if (_window is not null)
        {
            _window.AllowClose = true;
            _window.Close();
        }
        if (_tray is not null) _tray.IsVisible = false;
        _desktop?.Shutdown();
    }

    private void ShowWindow()
    {
        if (_window is null) return;
        _window.Show();
        _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private async Task ExitAsync()
    {
        if (_exiting) return;
        _exiting = true;
        // Düzgün kapanış: uygulama çalışıyordu, bu açılış bozuk sayılmaz.
        StartupHealth.MarkCurrentHealthy();
        if (_vm is not null) await _vm.DisconnectAsync();
        if (_window is not null)
        {
            _window.AllowClose = true;
            _window.Close();
        }
        if (_tray is not null) _tray.IsVisible = false;
        _desktop?.Shutdown();
    }

    /// <summary>Tepsi ikonu: logo; kapının rengi duruma göre değişir.</summary>
    private static WindowIcon CreateStatusIcon(ConnectionState state) => new(DrawStatusIcon(state));

    /// <summary>Tepsi ikonunun görüntüsü (ekran görüntüsü aracı uygulama ikonunu da bununla üretir).</summary>
    internal static RenderTargetBitmap DrawStatusIcon(ConnectionState state, int size = 64, double thickness = 12)
    {
        // Tepsi küçük olduğu için çizgi pencere logosundakinden biraz kalın. Karo iki temada da aynı renktir.
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size));
        using var ctx = bitmap.CreateDrawingContext();
        LogoMark.Draw(ctx, new Size(size, size), state, thickness, null, key => (IBrush)Current!.FindResource(ThemeVariant.Dark, key)!);
        return bitmap;
    }
}
