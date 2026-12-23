using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using EngelsizDPI.ViewModels;

namespace EngelsizDPI.Views;

public partial class PanelView : UserControl
{
    private const int RowHeight = 40;
    private INotifyPropertyChanged? _watched;

    public PanelView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_watched is not null) _watched.PropertyChanged -= OnChanged;
        _watched = DataContext as INotifyPropertyChanged;
        if (_watched is not null) _watched.PropertyChanged += OnChanged;
        MoveMarker(animate: false);
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.ShownPage)) return;
        MoveMarker(Motion.Enabled);
        Scroller.Offset = default;
        if (Motion.Enabled) _ = SlideIn().RunAsync(Pages);
    }

    private void MoveMarker(bool animate)
    {
        if (DataContext is not MainViewModel vm) return;
        Marker.Transitions = animate
            ? [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromSeconds(0.25), Easing = new CubicEaseOut() }]
            : null;
        Marker.RenderTransform = TransformOperations.Parse($"translateY({((int)vm.ShownPage - (int)PanelPage.Sites) * RowHeight}px)");
    }

    /// <summary>Sayfa içeriği hafifçe kayarak belirir.</summary>
    internal static Animation SlideIn() => new()
    {
        Duration = TimeSpan.FromSeconds(0.24),
        Easing = new CubicEaseOut(),
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0.0), new Setter(Avalonia.Media.TranslateTransform.XProperty, 12.0) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1.0), new Setter(Avalonia.Media.TranslateTransform.XProperty, 0.0) } },
        },
    };
}
