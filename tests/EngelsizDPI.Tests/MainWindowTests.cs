using Avalonia.Controls;
using EngelsizDPI.Views;

namespace EngelsizDPI.Tests;

public sealed class MainWindowTests
{
    [Theory]
    [InlineData(WindowCloseReason.WindowClosing, true)]
    [InlineData(WindowCloseReason.OSShutdown, false)]
    [InlineData(WindowCloseReason.ApplicationShutdown, false)]
    public void Only_user_close_hides_to_tray(WindowCloseReason reason, bool hides) =>
        Assert.Equal(hides, MainWindow.HidesOnClose(reason));
}
