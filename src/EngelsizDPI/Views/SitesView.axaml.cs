using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace EngelsizDPI.Views;

public partial class SitesView : UserControl
{
    public SitesView()
    {
        InitializeComponent();
        SiteBox.PastingFromClipboard += OnPaste;
    }

    /// <summary>
    /// Tek satırlık kutu, yapıştırılan metnin ilk satırdan sonrasını atar. Alt alta yazılmış bir site listesi de
    /// yapıştırılabilsin diye satır sonları boşluğa çevrilir.
    /// </summary>
    private async void OnPaste(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        e.Handled = true;
        try
        {
            if (await clipboard.TryGetTextAsync() is { } text) SiteBox.SelectedText = OneLine(text);
        }
        catch (Exception)
        {
            // Pano başka bir programda kilitli olabilir; kullanıcı yeniden yapıştırır.
        }
    }

    internal static string OneLine(string text) => text.ReplaceLineEndings(" ").Trim();
}
