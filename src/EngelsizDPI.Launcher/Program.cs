using System.Diagnostics;
using System.Runtime.InteropServices;

namespace EngelsizDPI.Launcher;

/// <summary>
/// Yönetici görevlerinin çalıştırdığı küçük başlatıcı. Görev UAC sormadan yönetici yetkisi verir ama ortam değişkenlerini
/// kullanıcının kayıt defterinden alır; oraya her program yazabilir. .NET bazı değişkenlerde (ör. CORECLR_PROFILER) yazan
/// DLL'i kendi içine yükler, yani sıradan bir program EngelsizDPI üzerinden yönetici yetkisi kazanabilirdi.
///
/// Bu yüzden uygulama doğrudan değil, yalnızca gerekli değişkenlerin geçtiği temiz bir ortamla buradan başlatılır.
/// </summary>
internal static partial class Program
{
    private const string AppExe = "EngelsizDPI.exe";

    /// <summary>
    /// Kullanıcının oturumundan geçmesine izin verilenler. Yalnızca klasör ve kullanıcı bilgisidir; değiştirilseler de
    /// kod yüklenmesine yol açmazlar.
    /// </summary>
    private static readonly string[] PassThrough =
    [
        "USERNAME", "USERDOMAIN", "USERPROFILE", "HOMEDRIVE", "HOMEPATH", "APPDATA", "LOCALAPPDATA", "TEMP", "TMP",
        "COMPUTERNAME", "SESSIONNAME", "LOGONSERVER",
    ];

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            var dir = Path.GetDirectoryName(Environment.ProcessPath)!;
            var psi = new ProcessStartInfo(Path.Combine(dir, AppExe)) { UseShellExecute = false, WorkingDirectory = dir };
            foreach (var a in args) psi.ArgumentList.Add(a);
            FillEnvironment(psi.Environment, dir);

            // Ön plana gelme hakkı varsa uygulamaya devredilir; yoksa pencere arkada açılabilir.
            AllowSetForegroundWindow(-1);
            Process.Start(psi)!.Dispose();
            return 0;
        }
        catch (Exception e)
        {
            MessageBoxW(0, "EngelsizDPI açılamadı: " + e.Message + "\n\nUygulamayı yeniden indirip açın; ayarlarınız korunur.", "EngelsizDPI", 0x10);
            return 1;
        }
    }

    private static void FillEnvironment(IDictionary<string, string?> env, string dir)
    {
        var kept = PassThrough.Select(name => (name, value: Environment.GetEnvironmentVariable(name))).ToList();
        env.Clear();
        foreach (var (name, value) in kept)
            if (!string.IsNullOrEmpty(value)) env[name] = value;

        // Sistem yolları ortamdan değil doğrudan Windows'tan okunur.
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var system = Environment.SystemDirectory;
        env["SystemRoot"] = windows;
        env["windir"] = windows;
        env["SystemDrive"] = Path.GetPathRoot(windows)!.TrimEnd('\\');
        env["ComSpec"] = Path.Combine(system, "cmd.exe");
        env["PATH"] = $"{system};{windows};{Path.Combine(system, "Wbem")}";
        env["PATHEXT"] = ".COM;.EXE;.BAT;.CMD";
        env["OS"] = "Windows_NT";
        env["NUMBER_OF_PROCESSORS"] = Environment.ProcessorCount.ToString();
        env["PROCESSOR_ARCHITECTURE"] = "AMD64";
        env["ProgramData"] = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        env["ProgramFiles"] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        // Yerel kütüphaneler %TEMP% yerine yalnızca yöneticinin yazabildiği klasöre çıkarılır (uygulamada: NativeExtraction).
        env["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = Path.Combine(dir, "runtime");
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint window, string text, string caption, uint type);
}
