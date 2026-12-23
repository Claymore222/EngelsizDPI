using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using EngelsizDPI.Core;
using EngelsizDPI.ViewModels;

namespace EngelsizDPI.Views;

public partial class SettingsView : UserControl
{
    private static readonly FilePickerFileType JsonFiles = new("Ayar yedeği") { Patterns = ["*.json"] };

    public SettingsView() => InitializeComponent();

    private async void OnExport(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage || DataContext is not MainViewModel vm) return;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Ayarları kaydet",
            SuggestedFileName = SettingsBackup.DefaultFileName,
            DefaultExtension = "json",
            FileTypeChoices = [JsonFiles],
        });
        if (file?.TryGetLocalPath() is { } path) vm.ExportSettings(path);
    }

    private async void OnImport(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage || DataContext is not MainViewModel vm) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Ayarları geri yükle", FileTypeFilter = [JsonFiles] });
        if (files is [var file] && file.TryGetLocalPath() is { } path) vm.ImportSettings(path);
    }
}
