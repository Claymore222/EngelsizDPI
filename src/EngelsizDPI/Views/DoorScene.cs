using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using EngelsizDPI.ViewModels;

namespace EngelsizDPI.Views;

/// <summary>
/// Pencerenin üstündeki sahne ve durum göstergesi: gece manzarasında bir kapı.
/// - Bağlanıyor: kapı aralanıp hafifçe oynar, yıldızlar kırpışır, siteler denendikçe çerçeve dolar.
/// - Bağlı: kanatlar açılır, içeride güneş doğar, gökyüzü renk değiştirir.
/// - Kısmen açık: kapı yarım açık kalır; hata: kapanır ve kısaca sallanır.
/// Kare yalnızca bir şey hareket ederken istenir; durum otururken işlemci harcanmaz.
/// </summary>
public sealed class DoorScene : Control
{
    public const double SceneWidth = 420, SkyHeight = 270;
    private const double DoorX = 132, DoorY = 62, DoorW = 156, DoorH = 204;
    private const double Perspective = 760, OpenAngle = 114;
    /// <summary>Bağlanırken saniyede ~30 kare yeter; ekran hızında çizmek işlemciyi boşuna yorar.</summary>
    private static readonly TimeSpan BusyFrame = TimeSpan.FromMilliseconds(33);

    private static readonly Geometry FarHills = Geometry.Parse("M0,204 Q80,142 170,190 T330,168 T420,190 V270 H0 Z");
    private static readonly Geometry NearHills = Geometry.Parse("M0,236 Q110,196 220,230 T420,218 V270 H0 Z");
    private static readonly Geometry Doorway = Geometry.Parse("M0,204 V78 A78,78 0 0 1 156,78 V204 Z");
    private static readonly Geometry LeftLeaf = Geometry.Parse("M78,0 A78,78 0 0 0 0,78 V204 H78 Z");
    private static readonly Geometry RightLeaf = Geometry.Parse("M78,0 A78,78 0 0 1 156,78 V204 H78 Z");
    private static readonly Geometry Frame = Geometry.Parse("M-4,202 V78 A82,82 0 0 1 160,78 V202");
    private static readonly Point[] Stars =
        [new(40, 58), new(92, 100), new(70, 150), new(130, 44), new(210, 48), new(300, 50), new(352, 90), new(388, 66), new(330, 140), new(24, 110), new(262, 44)];

    public static readonly StyledProperty<ConnectionState> StateProperty = AvaloniaProperty.Register<DoorScene, ConnectionState>(nameof(State));
    public static readonly StyledProperty<bool> SomeOpenProperty = AvaloniaProperty.Register<DoorScene, bool>(nameof(SomeOpen));

    public static readonly StyledProperty<double> ProgressProperty = AvaloniaProperty.Register<DoorScene, double>(nameof(Progress));

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Tween _door, _day, _sun, _frame, _shake;
    private bool _framePending, _wasBusy;

    public ConnectionState State { get => GetValue(StateProperty); set => SetValue(StateProperty, value); }

    /// <summary>"Kısmen açık" durumunda açılan site var mı? Yoksa kapı kapalı görünür.</summary>
    public bool SomeOpen { get => GetValue(SomeOpenProperty); set => SetValue(SomeOpenProperty, value); }

    /// <summary>Bağlanırken çerçevenin ne kadarı dolu (0–1)?</summary>
    public double Progress { get => GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }

    public DoorScene() => (Width, Height, ClipToBounds) = (SceneWidth, SkyHeight + 14, false);

    /// <summary>0–1 arası bir değerin zamana göre yumuşak değişimi.</summary>
    private readonly record struct Tween(double From, double To, TimeSpan Start, TimeSpan Length)
    {
        public double At(TimeSpan now)
        {
            if (now >= Start + Length || Length == TimeSpan.Zero) return To;
            if (now <= Start) return From;
            var x = (now - Start) / Length;
            var eased = x < 0.5 ? 4 * x * x * x : 1 - Math.Pow(-2 * x + 2, 3) / 2;
            return From + (To - From) * eased;
        }

        public bool Running(TimeSpan now) => now < Start + Length;
    }

    private void Aim(bool animate)
    {
        var now = _clock.Elapsed;
        var (door, day) = State switch
        {
            ConnectionState.On => (1.0, 1.0),
            ConnectionState.Warning when SomeOpen => (0.45, 0.5),
            ConnectionState.Busy => (0.14, 0.0),
            _ => (0.0, 0.0),
        };
        _door = To(_door, door, 1.0);
        _day = To(_day, day, 0.9);
        _sun = To(_sun, day, 1.2, day > 0 ? 0.3 : 0);
        // Bağlanırken dolan çerçeve yeni renkle kaldığı yerden tamamlanır.
        var filled = _wasBusy && State != ConnectionState.Busy ? _frame.At(now) : 0;
        _wasBusy = State == ConnectionState.Busy;
        var frame = _wasBusy ? Progress : 1;
        _frame = animate ? new(filled, frame, now, TimeSpan.FromSeconds(0.6)) : new(frame, frame, default, default);
        _shake = animate && (State == ConnectionState.Error || (State == ConnectionState.Warning && !SomeOpen))
            ? new(0, 1, now, TimeSpan.FromSeconds(0.45)) : default;
        InvalidateVisual();

        Tween To(Tween current, double target, double seconds, double delay = 0) => animate
            ? new(current.At(now), target, now + TimeSpan.FromSeconds(delay), TimeSpan.FromSeconds(seconds))
            : new(target, target, default, default);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == StateProperty || (change.Property == SomeOpenProperty && State == ConnectionState.Warning))
            Aim(TopLevel.GetTopLevel(this) is not null && Motion.Enabled);
        else if (change.Property == ProgressProperty && State == ConnectionState.Busy)
        {
            var now = _clock.Elapsed;
            _frame = Motion.Enabled ? new(_frame.At(now), Progress, now, TimeSpan.FromSeconds(0.5)) : new(Progress, Progress, default, default);
            InvalidateVisual();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ActualThemeVariantChanged += OnThemeChanged;
        Aim(animate: false);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ActualThemeVariantChanged -= OnThemeChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext ctx)
    {
        var now = _clock.Elapsed;
        var busy = State == ConnectionState.Busy && Motion.Enabled;
        Draw(ctx, now, busy);

        // Pencere gizliyken çizim yapılmaz, dolayısıyla yeni kare de istenmez.
        if (_door.Running(now) || _day.Running(now) || _sun.Running(now) || _frame.Running(now) || _shake.Running(now))
            TopLevel.GetTopLevel(this)?.RequestAnimationFrame(_ => InvalidateVisual());
        else if (busy && !_framePending && TopLevel.GetTopLevel(this) is Window { IsVisible: true, WindowState: not WindowState.Minimized })
        {
            _framePending = true;
            DispatcherTimer.RunOnce(() =>
            {
                _framePending = false;
                InvalidateVisual();
            }, BusyFrame);
        }
    }

    private void Draw(DrawingContext ctx, TimeSpan now, bool busy)
    {
        var (open, day, sun) = (_door.At(now), _day.At(now), _sun.At(now));
        if (busy) open += 0.03 * Math.Sin(now.TotalSeconds * 2.6);

        ctx.FillRectangle(Mix("SceneSky", "SceneSkyOn", day), new Rect(0, 0, SceneWidth, SkyHeight));
        var starlight = Find<double>("SceneStarOpacity") * (1 - day);
        if (starlight > 0.01)
        {
            var star = Solid("SceneLight");
            for (var i = 0; i < Stars.Length; i++)
            {
                var twinkle = busy ? 0.55 + 0.45 * Math.Sin(now.TotalSeconds * 4 + i * 1.3) : 1;
                using var _ = ctx.PushOpacity(starlight * twinkle);
                var r = i % 3 == 0 ? 2.2 : 1.5;
                ctx.DrawEllipse(star, null, Stars[i], r, r);
            }
        }
        ctx.DrawGeometry(Mix("SceneFar", "SceneFarOn", day), null, FarHills);
        ctx.DrawGeometry(Mix("SceneNear", "SceneNearOn", day), null, NearHills);

        var shake = _shake.Running(now) ? _shake.At(now) : 1;
        var shift = 7 * (1 - shake) * Math.Sin(shake * 6 * Math.PI);
        using var door = ctx.PushTransform(Matrix.CreateTranslation(DoorX + shift, DoorY));

        if (open > 0) DrawInside(ctx, sun);
        DrawLeaf(ctx, LeftLeaf, left: true, open);
        DrawLeaf(ctx, RightLeaf, left: false, open);
        DrawFrame(ctx, now);
    }

    private void DrawInside(DrawingContext ctx, double sun)
    {
        using var clip = ctx.PushGeometryClip(Doorway);
        ctx.FillRectangle(Solid("SceneInside"), new Rect(0, 0, DoorW, DoorH));
        ctx.DrawEllipse(Solid("SceneSun"), null, new Point(78, 122 + 110 * (1 - sun)), 36, 36);
        ctx.DrawEllipse(Solid("SceneSand"), null, new Point(78, 212), 104, 66);
        ctx.DrawEllipse(Solid("SceneSandNear"), null, new Point(128, 224), 90, 62);
    }

    private void DrawLeaf(DrawingContext ctx, Geometry leaf, bool left, double open)
    {
        using var turn = ctx.PushTransform(Hinge(left, open * OpenAngle * Math.PI / 180));
        ctx.DrawGeometry(Solid("SceneLeaf"), null, leaf);
        ctx.DrawRectangle(null, new Pen(Solid("SceneLeafLine"), 2), new RoundedRect(new Rect(left ? 16 : 99, 57, 41, 126), 8));
        ctx.DrawRectangle(Solid("SceneHandle"), null, new RoundedRect(new Rect(left ? 64 : 85, 114, 7, 20), 3.5));
    }

    /// <summary>
    /// Kanadın menteşesi etrafında izleyiciye doğru dönmüş görüntüsü (tek kaçış noktalı perspektif). Göz, kapının
    /// ortasının tam karşısındadır; w = 1 - derinlik / uzaklık.
    /// </summary>
    internal static Matrix Hinge(bool left, double angle)
    {
        var (hinge, side) = left ? (0.0, 1.0) : (DoorW, -1.0);
        const double cx = DoorW / 2, cy = DoorH / 2;
        var b = -side * Math.Sin(angle) / Perspective;
        var a = 1 - b * hinge;
        return new Matrix(
            cx * b + Math.Cos(angle), cy * b, b,
            0, 1, 0,
            cx * a + hinge - cx - hinge * Math.Cos(angle), cy * a - cy, a);
    }

    private void DrawFrame(DrawingContext ctx, TimeSpan now)
    {
        ctx.DrawGeometry(null, Pen("SceneFrame"), Frame);
        switch (State)
        {
            case ConnectionState.On:
                Part("AccentBrush", 0, _frame.At(now));
                break;
            case ConnectionState.Warning or ConnectionState.Error:
                Part("ErrorBrush", 0, _frame.At(now));
                break;
            case ConnectionState.Busy:
                Part("BusyBrush", 0, _frame.At(now));
                break;
        }
        return;

        Pen Pen(string key) => new(Find<IBrush>(key), 8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

        void Part(string key, double from, double to)
        {
            from = Math.Clamp(from, 0, 1) * Frame.ContourLength;
            to = Math.Clamp(to, 0, 1) * Frame.ContourLength;
            if (to - from > 0.1 && Frame.TryGetSegment(from, to, true, out var part)) ctx.DrawGeometry(null, Pen(key), part);
        }
    }

    private T Find<T>(string key) => (T)this.FindResource(ActualThemeVariant, key)!;
    private IBrush Solid(string key) => Find<IBrush>(key);

    private IBrush Mix(string from, string to, double t)
    {
        var (a, b) = (Find<ISolidColorBrush>(from).Color, Find<ISolidColorBrush>(to).Color);
        return new SolidColorBrush(Color.FromRgb(Channel(a.R, b.R), Channel(a.G, b.G), Channel(a.B, b.B)));
        byte Channel(byte x, byte y) => (byte)Math.Round(x + (y - x) * t);
    }
}
