namespace EngelsizDPI.Core;

/// <summary>
/// Sorun giderme günlüğü: C:\ProgramData\EngelsizDPI\logs\engelsizdpi.log. Kullanıcılar hata bildirirken bu dosyayı ekler.
/// </summary>
public static class Log
{
    private const long MaxSize = 1024 * 1024;
    private static readonly Lock Sync = new();

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "EngelsizDPI", "logs", "engelsizdpi.log");

    /// <summary>
    /// Kullanıcının eklediği siteyle ilgili hatanın günlüğe yazılacak hali. Hata mesajları site adını içerebilir
    /// ("No such host is known. (ornek.com:443)"); günlük sorun bildirimine eklenebildiği için yalnızca türü yazılır.
    /// </summary>
    public static string Private(Exception e) =>
        e is HttpRequestException http ? $"{nameof(HttpRequestException)}/{http.HttpRequestError}" : e.GetType().Name;

    /// <summary>
    /// Yakalanmamış hatayı ayrıntısıyla yazar. Hata yutulmaz: üst üste çöken sürümden geri dönüş
    /// (<see cref="StartupHealth"/>) uygulamanın gerçekten kapanmasına dayanır.
    /// </summary>
    public static void Crash(string source, object? error) =>
        Write($"ÇÖKME ({source}, v{UpdateService.CurrentVersion}): " +
              ProblemReport.Scrub(error?.ToString() ?? "bilinmeyen hata", Environment.UserName));

    public static void Write(string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxSize)
                    File.Move(FilePath, FilePath + ".1", overwrite: true);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}{Environment.NewLine}");
            }
        }
        catch (Exception)
        {
            // Günlük yazılamaması uygulamayı etkilememeli.
        }
    }
}
