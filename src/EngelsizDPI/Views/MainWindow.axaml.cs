using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using EngelsizDPI.ViewModels;

namespace EngelsizDPI.Views;

public partial class MainWindow : Window
{
    private const double HomeWidth = 420, PanelWidth = 520;
    private static readonly TimeSpan WidenTime = TimeSpan.FromSeconds(0.26);

    private INotifyPropertyChanged? _watched;
    private readonly Stopwatch _widening = new();
    private double _fromWidth, _toWidth;
    private bool _panelOpen;
    /// <summary>Panel ekrana sığsın diye pencere sola kaydıysa önceki ve yeni yeri.</summary>
    private (PixelPoint Before, PixelPoint After)? _shifted;

    /// <summary>true olduğunda kapatma gerçekten uygulamadan çıkar; aksi halde pencere tepsiye gizlenir.</summary>
    public bool AllowClose { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        if (!Motion.Enabled)
        {
            Classes.Add("still"); // Stillerdeki geçişleri de kapatır (Styles.axaml).
            TitleBack.Transitions = null;
        }
        Home.Scrolled += scrolled => TitleBack.Opacity = scrolled ? 1 : 0;
        Opened += (_, _) => FitHeight();
        Closing += (_, e) =>
        {
            // Windows kapanırken de iptal edilseydi "Bu uygulama kapanmayı engelliyor" ekranı çıkardı.
            if (AllowClose || !HidesOnClose(e.CloseReason)) return;
            e.Cancel = true;
            Hide();
        };
    }

    /// <summary>Yalnızca kullanıcının pencereyi kapatması tepsiye gizler; oturum ya da uygulama kapanıyorsa pencere kapanır.</summary>
    public static bool HidesOnClose(WindowCloseReason reason) =>
        reason is not (WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown);

    private void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape || DataContext is not MainViewModel { PanelOpen: true } vm) return;
        vm.ClosePanelCommand.Execute(null);
        e.Handled = true;
    }

    // ---- Panel açılınca genişleme ----

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_watched is not null) _watched.PropertyChanged -= OnChanged;
        _watched = DataContext as INotifyPropertyChanged;
        if (_watched is not null) _watched.PropertyChanged += OnChanged;
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        // PanelOpen sayfa değişince de bildirilir; pencere yalnızca panel açılıp kapanınca değişir.
        if (e.PropertyName != nameof(MainViewModel.PanelOpen) || ((MainViewModel)sender!).PanelOpen == _panelOpen) return;
        _panelOpen = !_panelOpen;
        Widen(_panelOpen);
    }

    private void Widen(bool open)
    {
        if (open) Side.IsVisible = true;
        _fromWidth = Width;
        _toWidth = open ? HomeWidth + PanelWidth : HomeWidth;
        // Sağda yer yoksa pencere sola kayar. Her karede hem taşımak hem büyütmek ekranı titretir; o zaman bir kerede yapılır.
        var jump = false;
        if (open && ShiftToFit() is > 0 and var shift)
        {
            var before = Position;
            Position = before.WithX(before.X - shift);
            _shifted = (before, Position);
            jump = true;
        }
        else if (!open && _shifted is { } moved)
        {
            // Kullanıcı bu arada pencereyi taşıdıysa bıraktığı yerde kalır.
            if (Position == moved.After) (Position, jump) = (moved.Before, true);
            _shifted = null;
        }

        if (jump || !Motion.Enabled || !IsVisible) SetWidth(_toWidth);
        else
        {
            _widening.Restart();
            Step();
        }
        if (open && Motion.Enabled) _ = PanelView.SlideIn().RunAsync(Side);
    }

    private void Step()
    {
        if (!_widening.IsRunning) return;
        var t = Math.Min(1, _widening.Elapsed / WidenTime);
        SetWidth(Math.Round(_fromWidth + (_toWidth - _fromWidth) * (1 - Math.Pow(1 - t, 3))));
        if (t < 1) RequestAnimationFrame(_ => Step());
        else _widening.Reset();
    }

    /// <summary>Kullanıcı yalnızca yüksekliği değiştirebilir; genişlik sabittir.</summary>
    private void SetWidth(double width)
    {
        if (width > MaxWidth) (MaxWidth, MinWidth) = (width, width);
        else (MinWidth, MaxWidth) = (width, width);
        Width = width;
        // Kapanış bitti; görünmeyen sayfalar klavyeyle de gezilmesin.
        if (width == _toWidth && width == HomeWidth) Side.IsVisible = false;
    }

    private int ShiftToFit()
    {
        if (Screens.ScreenFromWindow(this) is not { } screen) return 0;
        var right = Position.X + (int)Math.Ceiling((HomeWidth + PanelWidth) * screen.Scaling);
        return Math.Clamp(right - screen.WorkingArea.Right, 0, Math.Max(0, Position.X - screen.WorkingArea.X));
    }

    /// <summary>Küçük ya da yüksek ölçekli ekranlarda pencere görev çubuğunun altına taşmasın.</summary>
    private void FitHeight()
    {
        if (Screens.ScreenFromWindow(this) is not { } screen) return;
        var available = screen.WorkingArea.Height / screen.Scaling;
        if (Height <= available) return;
        Height = Math.Max(MinHeight, available);
        Position = new PixelPoint(Position.X, screen.WorkingArea.Y);
    }
}
