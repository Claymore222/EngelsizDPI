using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using EngelsizDPI.ViewModels;

namespace EngelsizDPI.Views;

public partial class SiteRow : UserControl
{
    public static readonly StyledProperty<bool> FullProperty = AvaloniaProperty.Register<SiteRow, bool>(nameof(Full));

    /// <summary>Alt yazı ve silme düğmesi de görünsün mü?</summary>
    public bool Full { get => GetValue(FullProperty); set => SetValue(FullProperty, value); }

    public SiteRow() => InitializeComponent();

    private void OnRemove(object? sender, RoutedEventArgs e)
    {
        if (DataContext is PackItem item && this.FindAncestorOfType<ItemsControl>()?.DataContext is MainViewModel vm) vm.RemoveSiteCommand.Execute(item);
    }
}
