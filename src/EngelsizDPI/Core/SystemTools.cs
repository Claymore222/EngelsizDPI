namespace EngelsizDPI.Core;

/// <summary>
/// Windows araçlarının tam yolları. Yalnızca ad verilseydi Windows önce uygulamanın kendi klasörüne bakardı: exe
/// İndirilenler'den yönetici olarak açıldığında (ilk kurulum), oraya konmuş sahte bir schtasks.exe de yönetici
/// yetkisiyle çalışırdı. Yollar ortam değişkenlerinden (%SystemRoot%) değil doğrudan Windows'tan alınır; ortam
/// değişkenlerini kullanıcının programları değiştirebilir.
/// </summary>
internal static class SystemTools
{
    public static string Schtasks { get; } = InSystem("schtasks.exe");
    public static string Sc { get; } = InSystem("sc.exe");
    public static string Cmd { get; } = InSystem("cmd.exe");
    public static string Ping { get; } = InSystem("ping.exe");

    public static string Explorer { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    private static string InSystem(string exe) => Path.Combine(Environment.SystemDirectory, exe);
}
