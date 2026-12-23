using Avalonia.Controls;

namespace EngelsizDPI.Views;

public partial class MainWindow : Window
{
    /// <summary>true olduğunda kapatma gerçekten uygulamadan çıkar; aksi halde pencere tepsiye gizlenir.</summary>
    public bool AllowClose { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        Closing += (_, e) =>
        {
            // Windows kapanırken de iptal edilseydi "Bu uygulama kapanmayı engelliyor" ekranı çıkardı.
            if (AllowClose || !HidesOnClose(e.CloseReason)) return;
            e.Cancel = true;
            Hide();
        };
    }

    /// <summary>Yalnızca kullanıcının pencereyi kapatması tepsiye gizler; oturum ya da uygulama kapanıyorsa pencere kapanır.</summary>
    public static bool HidesOnClose(WindowCloseReason reason) =>
        reason is not (WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown);
}
