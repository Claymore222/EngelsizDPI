using Avalonia;
using Avalonia.Media;
using EngelsizDPI.ViewModels;

namespace EngelsizDPI.Views;

/// <summary>Logo: koyu karo üstünde zemin çizgisi ve kapı. Tepsi ikonunda kapının rengi durumu gösterir.</summary>
internal static class LogoMark
{
    // 100 birimlik kare içinde.
    private static readonly Geometry Ground = Geometry.Parse("M16,76 H31 M69,76 H84");
    private static readonly Geometry Arch = Geometry.Parse("M31,76 V46 A19,19 0 0 1 69,46 V76");

    /// <summary>Logoyu çizer (tepsi ikonu ve uygulama ikonu aynı çizimi kullanır).</summary>
    public static void Draw(DrawingContext ctx, Size size, ConnectionState state, double thickness, Func<string, IBrush> brush)
    {
        var scale = Math.Min(size.Width, size.Height) / 100;
        using var transform = ctx.PushTransform(Matrix.CreateScale(scale, scale));
        ctx.DrawRectangle(brush("LogoTileBrush"), null, new RoundedRect(new Rect(0, 0, 100, 100), 22));
        // Kapı zeminin üstüne çizilir; birleştikleri yerde kapının rengi görünür.
        ctx.DrawGeometry(null, Pen("LogoGroundBrush"), Ground);
        ctx.DrawGeometry(null, Pen(ArchKey(state)), Arch);

        Pen Pen(string key) => new(brush(key), thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    }

    internal static string ArchKey(ConnectionState state) => state switch
    {
        ConnectionState.On => "LogoOnBrush",
        ConnectionState.Busy => "LogoBusyBrush",
        // "Kısmen açık" da dikkat ister: pencere kapalıyken kullanıcı bunu yalnızca tepsiden görür.
        ConnectionState.Error or ConnectionState.Warning => "LogoErrorBrush",
        _ => "LogoOffBrush",
    };
}
