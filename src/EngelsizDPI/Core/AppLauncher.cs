using System.Runtime.Versioning;

namespace EngelsizDPI.Core;

/// <summary>
/// Uygulamayı temiz ortam değişkenleriyle açan küçük başlatıcı (src/EngelsizDPI.Launcher). Ana exe'nin içinde gelir ve
/// kurulumda onun yanına çıkarılır; yönetici görevleri uygulama yerine onu çalıştırır.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class AppLauncher
{
    private const string Resource = "launcher.exe";

    public static string InstalledPath => Path.Combine(Installer.InstallDir, "EngelsizDPI.Launcher.exe");

    /// <summary>
    /// Kurulu uygulamayı başlatırken çalıştırılacak dosya: başlatıcı, yoksa uygulamanın kendisi (geliştirme derlemesi
    /// ya da antivirüsün sildiği başlatıcı uygulamanın açılmasını engellemesin).
    /// </summary>
    public static string EntryPoint => File.Exists(InstalledPath) ? InstalledPath : Installer.InstalledExe;

    /// <summary>Gömülü başlatıcıyı kurulum klasörüne yazar; dosya zaten aynıysa dokunmaz.</summary>
    public static void Extract()
    {
        using var stream = typeof(AppLauncher).Assembly.GetManifestResourceStream(Resource);
        if (stream is null) return;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        try
        {
            WriteIfChanged(InstalledPath, bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("Başlatıcı yazılamadı: " + e.Message);
        }
    }

    internal static void WriteIfChanged(string path, byte[] bytes)
    {
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) return;
        // Yarım yazılmış dosya görevin çalıştırdığı exe olmasın.
        var temp = path + ".new";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }
}
