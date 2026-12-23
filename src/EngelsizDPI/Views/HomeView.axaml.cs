using Avalonia.Controls;
using Avalonia.Threading;
using EngelsizDPI.ViewModels;

namespace EngelsizDPI.Views;

public partial class HomeView : UserControl
{
    /// <summary>Sayfa kaydırıldı mı? Başlık çubuğu o zaman düz zemin alır.</summary>
    public event Action<bool>? Scrolled;

    public HomeView()
    {
        InitializeComponent();
        Scroller.ScrollChanged += (_, _) => Scrolled?.Invoke(Scroller.Offset.Y > 0);
    }

    internal void ShowAddBox() => AddButton.Flyout!.ShowAt(AddButton);

    // Kutu açılırken henüz odak alamaz.
    private void OnAddOpened(object? sender, EventArgs e)
    {
        (DataContext as MainViewModel)?.ResetAddForm(); // Kutu kapandıktan sonra biten taramanın yazısı kalmış olabilir.
        Dispatcher.UIThread.Post(AddForm.FocusBox, DispatcherPriority.Input);
    }

    private void OnAddClosed(object? sender, EventArgs e) => (DataContext as MainViewModel)?.ResetAddForm();

    private void OnAdded() => AddButton.Flyout?.Hide();
}
