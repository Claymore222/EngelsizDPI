using System.Runtime.InteropServices;

namespace EngelsizDPI.Views;

/// <summary>Windows'un "Animasyon efektleri" ayarı (Erişilebilirlik > Görsel efektler). Kapalıysa uygulama da animasyon oynatmaz.</summary>
internal static partial class Motion
{
    private const uint GetClientAreaAnimation = 0x1042; // SPI_GETCLIENTAREAANIMATION

    public static bool Enabled
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return true;
            var on = 1;
            return !SystemParametersInfo(GetClientAreaAnimation, 0, ref on, 0) || on != 0;
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint param, ref int value, uint flags);
}
