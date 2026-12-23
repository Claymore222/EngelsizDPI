using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;

namespace EngelsizDPI.Core;

/// <summary>
/// Tepsi ikonundan Windows bildirimi. Avalonia'da karşılığı yok; ikinci bir tepsi ikonu görünmesin diye Avalonia'nın
/// kendi ikonunun kimliği (pencere + numara) okunup Shell_NotifyIcon ile bildirim eklenir. Avalonia'nın iç yapısı
/// değişirse bildirim gösterilmez, uygulama etkilenmez (alan adlarını TrayBalloonTests denetler).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class TrayBalloon
{
    internal const string ImplField = "_impl", IdField = "_uniqueId";
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>Bildirimi gösterir; Windows kabul ettiyse true.</summary>
    public static bool Show(TrayIcon icon, string title, string text, bool warning)
    {
        try
        {
            var impl = typeof(TrayIcon).GetField(ImplField, Any)!.GetValue(icon)!;
            var id = (int)impl.GetType().GetField(IdField, Any)!.GetValue(impl)!;
            var data = new NotifyIconData
            {
                Size = (uint)Marshal.SizeOf<NotifyIconData>(),
                Window = PlatformWindow(impl.GetType().Assembly),
                Id = (uint)id,
                Flags = 0x10, // NIF_INFO
                Info = Shorten(text, 255),
                InfoTitle = Shorten(title, 63),
                InfoFlags = (warning ? 2u : 1u) | 0x80, // NIIF_WARNING / NIIF_INFO, NIIF_RESPECT_QUIET_TIME
            };
            if (Shell_NotifyIcon(1, ref data)) return true; // NIM_MODIFY
            Log.Write("Bildirim gösterilemedi");
        }
        catch (Exception e)
        {
            Log.Write("Bildirim gösterilemedi: " + e.Message);
        }
        return false;
    }

    internal static PropertyInfo? PlatformInstance(Assembly win32) => win32.GetType("Avalonia.Win32.Win32Platform")?.GetProperty("Instance", Any);

    private static nint PlatformWindow(Assembly win32)
    {
        var platform = PlatformInstance(win32)!.GetValue(null)!;
        return (nint)platform.GetType().GetProperty("Handle", Any)!.GetValue(platform)!;
    }

    internal static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string? Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? InfoTitle;
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);
}
