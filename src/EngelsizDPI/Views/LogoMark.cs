using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using EngelsizDPI.ViewModels;

namespace EngelsizDPI.Views;

/// <summary>
/// Logo, aynı zamanda durum göstergesi: koyu karo üstünde zemin çizgisi ve kapı. Duruma göre kapının rengi değişir.
/// - Bağlanıyor: beyaz bir ışık çizgi boyunca kapının içinden geçer.
/// - Bağlandı: kapı baştan çizilir, logo hafifçe büyüyüp yerine oturur.
/// - Hata: bir kez kısaca sallanır.
/// Animasyon yalnızca gerektiği sürece kare ister; durum otururken işlemci harcanmaz.
/// </summary>
public sealed class LogoMark : Control
{
    private const double Thickness = 10;
    private static readonly TimeSpan LightLoop = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan OpenTime = TimeSpan.FromSeconds(0.7);
    private static readonly TimeSpan ShakeTime = TimeSpan.FromSeconds(0.45);

    // 100 birimlik kare içinde; tek çizgi halinde zemin, kapı, zemin.
    private static readonly Geometry Ground = Geometry.Parse("M16,76 H31 M69,76 H84");
    private static readonly Geometry Arch = Geometry.Parse("M31,76 V46 A19,19 0 0 1 69,46 V76");
    private static readonly Geometry Full = Geometry.Parse("M16,76 H31 V46 A19,19 0 0 1 69,46 V76 H84");

    public static readonly StyledProperty<ConnectionState> StateProperty = AvaloniaProperty.Register<LogoMark, ConnectionState>(nameof(State));
    public static readonly StyledProperty<bool> AnimatedProperty = AvaloniaProperty.Register<LogoMark, bool>(nameof(Animated));

    private readonly Stopwatch _clock = new();

    static LogoMark() => AffectsRender<LogoMark>(StateProperty);

    public ConnectionState State { get => GetValue(StateProperty); set => SetValue(StateProperty, value); }

    /// <summary>Durum değişince animasyon oynatılsın mı (başlıktaki küçük logoda kapalı)?</summary>
    public bool Animated { get => GetValue(AnimatedProperty); set => SetValue(AnimatedProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != StateProperty) return;
        var state = change.GetNewValue<ConnectionState>();
        if (Animated && state is ConnectionState.Busy or ConnectionState.On or ConnectionState.Error && Motion.Enabled) _clock.Restart();
        else _clock.Reset();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ActualThemeVariantChanged += OnThemeChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ActualThemeVariantChanged -= OnThemeChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext ctx)
    {
        var time = _clock.IsRunning ? _clock.Elapsed : (TimeSpan?)null;
        Draw(ctx, Bounds.Size, State, Thickness, time, key => (IBrush)this.FindResource(ActualThemeVariant, key)!);

        var length = State switch
        {
            ConnectionState.Busy => TimeSpan.MaxValue,
            ConnectionState.On => OpenTime,
            _ => ShakeTime,
        };
        if (time is null) return;
        // Pencere gizliyken çizim yapılmaz, dolayısıyla yeni kare de istenmez; pencere açılınca kaldığı yerden sürer.
        if (time < length) TopLevel.GetTopLevel(this)?.RequestAnimationFrame(_ => InvalidateVisual());
        else _clock.Reset();
    }

    /// <summary>Logoyu çizer (pencere, tepsi ikonu ve ikon üretimi aynı çizimi kullanır).</summary>
    /// <param name="time">Durum başlayalı geçen süre; null ise hareketsiz.</param>
    internal static void Draw(DrawingContext ctx, Size size, ConnectionState state, double thickness, TimeSpan? time, Func<string, IBrush> brush)
    {
        var scale = Math.Min(size.Width, size.Height) / 100;
        var (zoom, shift) = (1.0, 0.0);
        if (time is { } t)
        {
            if (state == ConnectionState.On && t < OpenTime) zoom = 1 - 0.06 * Math.Sin(Math.PI * (t / OpenTime));
            if (state == ConnectionState.Error && t < ShakeTime) shift = 4 * (1 - t / ShakeTime) * Math.Sin(6 * Math.PI * (t / ShakeTime));
        }

        var center = Matrix.CreateTranslation(-50, -50) * Matrix.CreateScale(zoom, zoom) * Matrix.CreateTranslation(50 + shift, 50);
        using var transform = ctx.PushTransform(center * Matrix.CreateScale(scale, scale));

        ctx.DrawRectangle(brush("LogoTileBrush"), null, new RoundedRect(new Rect(0, 0, 100, 100), 22));
        // Kapı zeminin üstüne çizilir; birleştikleri yerde kapının rengi görünür.
        ctx.DrawGeometry(null, Pen(brush("LogoGroundBrush")), Ground);

        if (state == ConnectionState.On && time < OpenTime)
        {
            ctx.DrawGeometry(null, Pen(brush("LogoOffBrush")), Arch);
            DrawPart(ctx, Arch, 0, EaseOut(time.Value / OpenTime), Pen(brush("LogoOnBrush")));
        }
        else
        {
            ctx.DrawGeometry(null, Pen(brush(ArchKey(state))), Arch);
        }

        if (state == ConnectionState.Busy && time is { } busy)
        {
            const double tail = 0.22;
            var head = busy / LightLoop % 1 * (1 + tail);
            DrawPart(ctx, Full, head - tail, head, Pen(Brushes.White));
        }
        return;

        Pen Pen(IBrush b) => new(b, thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    }

    internal static string ArchKey(ConnectionState state) => state switch
    {
        ConnectionState.On => "LogoOnBrush",
        ConnectionState.Busy => "LogoBusyBrush",
        // "Kısmen açık" da dikkat ister: pencere kapalıyken kullanıcı bunu yalnızca tepsiden görür.
        ConnectionState.Error or ConnectionState.Warning => "LogoErrorBrush",
        _ => "LogoOffBrush",
    };

    private static double EaseOut(double x) => 1 - Math.Pow(1 - x, 3);

    /// <summary>Çizginin verilen aralığını (0–1) çizer.</summary>
    private static void DrawPart(DrawingContext ctx, Geometry path, double from, double to, Pen pen)
    {
        from = Math.Clamp(from, 0, 1) * path.ContourLength;
        to = Math.Clamp(to, 0, 1) * path.ContourLength;
        if (to - from > 0.1 && path.TryGetSegment(from, to, true, out var part)) ctx.DrawGeometry(null, pen, part);
    }
}
