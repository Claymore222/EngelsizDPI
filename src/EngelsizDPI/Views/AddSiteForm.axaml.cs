using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using EngelsizDPI.ViewModels;

namespace EngelsizDPI.Views;

public partial class AddSiteForm : UserControl
{
    /// <summary>Site eklendi; açılır kutu kendini kapatır.</summary>
    public event Action? Done;

    /// <summary>Hazır site önerileri görünsün mü? Siteler sayfasında liste zaten altta durur.</summary>
    public bool ShowChips { get => ChipRow.IsVisible; set => ChipRow.IsVisible = value; }

    public AddSiteForm()
    {
        InitializeComponent();
        SiteBox.PastingFromClipboard += OnPaste;
    }

    public void FocusBox() => SiteBox.Focus();

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Add();
    }

    private void OnAdd(object? sender, RoutedEventArgs e) => Add();

    private void Add()
    {
        if (DataContext is not MainViewModel vm) return;
        // Girdi komutun ilk (beklemesiz) bölümünde denetlenir; hata varsa kutu açık kalır.
        vm.AddSitesCommand.Execute(null);
        if (vm.AddFailed) SiteBox.Focus();
        else Done?.Invoke();
    }

    private void OnPick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || (sender as Control)?.DataContext is not PackItem item) return;
        vm.PickSiteCommand.Execute(item);
        Done?.Invoke();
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
