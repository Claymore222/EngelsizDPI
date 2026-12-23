using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EngelsizDPI.Core;

public sealed class AppSettings
{
    public string ProfileId { get; set; } = Profiles.Default.Id;

    /// <summary>
    /// Yöntem bu bilgisayarda doğrulandı mı (siteler açıldı, Otomatik bul çalıştı ya da kullanıcı kendisi seçti)?
    /// false iken ilk bağlantıda siteler açılmazsa Otomatik bul kendiliğinden bir kez çalışır.
    /// </summary>
    public bool ProfileConfirmed { get; set; }
    /// <summary>Kullanıcının açıkça açtığı paketler.</summary>
    public List<string> EnabledPacks { get; set; } = [];

    /// <summary>
    /// Kullanıcının açıkça kapattığı paketler. Listede olmayan paketler kendi varsayılanını kullanır; böylece
    /// uzaktan eklenen yeni bir paket kullanıcının seçimlerini bozmadan varsayılan haliyle gelir.
    /// null: bu alan eklenmeden önce kaydedilmiş ayar dosyası (bkz. <see cref="Load"/>).
    /// </summary>
    public List<string>? DisabledPacks { get; set; }
    public List<string> CustomDomains { get; set; } = [];
    public bool DnsRedirect { get; set; } = true;

    /// <summary>
    /// Klasik GoodbyeDPI davranışı: site listesi (--blacklist) verilmez, yöntem bütün bağlantılara uygulanır.
    /// Listede olmayan bir alan adı (ör. yeni bir CDN) yüzünden görseller gelmiyorsa işe yarar; bazı sitelerde
    /// gereksiz parçalama yapacağı için varsayılan kapalıdır.
    /// </summary>
    public bool AllSites { get; set; }
    public bool ConnectOnLaunch { get; set; } = true;
    public bool AutoUpdate { get; set; } = true;

    /// <summary>"system", "light" ya da "dark" (bkz. <see cref="AppTheme"/>).</summary>
    public string Theme { get; set; } = AppTheme.System;

    /// <summary>
    /// Ayarların kaydedildiği dosya. Yalnızca <see cref="Load()"/> gerçek dosyayı verir; elle oluşturulan bir ayar
    /// nesnesi (testler, ekran görüntüsü aracı) hiçbir yere yazmaz ve kullanıcının ayarlarını bozamaz.
    /// </summary>
    [JsonIgnore] public string? FilePath { get; private set; }

    /// <summary>Ayar dosyası hiç yoktu: uygulama bu kullanıcıda ilk kez açılıyor.</summary>
    [JsonIgnore] public bool IsFirstRun { get; private set; }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static AppSettings Load() => Load(AppPaths.SettingsFile);

    public static AppSettings Load(string path)
    {
        var exists = File.Exists(path);
        if (exists)
        {
            try
            {
                var settings = Normalize(JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions) ?? new());
                settings.FilePath = path;
                return settings;
            }
            catch (Exception e)
            {
                // Bozuk ayar dosyası uygulamayı açılmaz hale getirmemeli; varsayılanlarla devam edilir. Dosya bir
                // sonraki kayıtta ezileceği için kopyası saklanır (eklenen siteler oradan kurtarılabilir).
                Log.Write("Ayar dosyası okunamadı, varsayılanlarla açılıyor: " + e.Message);
                try { File.Copy(path, path + ".bozuk", overwrite: true); }
                catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
            }
        }
        return new() { DisabledPacks = [], FilePath = path, IsFirstRun = !exists };
    }

    /// <summary>Elle düzenlenmiş ya da eski sürümden kalan dosyadaki eksik alanları tamamlar.</summary>
    private static AppSettings Normalize(AppSettings s)
    {
        s.EnabledPacks ??= [];
        s.CustomDomains ??= [];
        // Eski dosyalarda yalnızca açık paketler tutuluyordu; o zaman bilinen ve açık olmayanlar kapatılmıştı.
        s.DisabledPacks ??= SitePacks.All.Select(p => p.Id).Except(s.EnabledPacks).ToList();
        return s;
    }

    public bool IsPackEnabled(SitePack pack) =>
        EnabledPacks.Contains(pack.Id) || (pack.Default && !(DisabledPacks ?? []).Contains(pack.Id));

    public void SetPackEnabled(SitePack pack, bool enabled)
    {
        DisabledPacks ??= [];
        EnabledPacks.Remove(pack.Id);
        DisabledPacks.Remove(pack.Id);
        // Yalnızca varsayılandan farklı seçim saklanır.
        if (enabled != pack.Default) (enabled ? EnabledPacks : DisabledPacks).Add(pack.Id);
    }

    /// <summary>
    /// Ayarları kaydeder. Önce yan dosyaya yazılıp sonra yer değiştirilir: kayıt sırasında elektrik giderse ya da
    /// uygulama kapanırsa eski dosya sağlam kalır. Yazılamazsa (disk dolu, dosya kilitli) günlüğe yazılıp devam edilir.
    /// </summary>
    public void Save()
    {
        if (FilePath is not { } path) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var partial = path + ".tmp";
            File.WriteAllText(partial, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(partial, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("Ayarlar kaydedilemedi: " + e.Message);
        }
    }

    /// <summary>Etkin paketlerin ve özel sitelerin birleşik, tekrarsız alan adı listesi.</summary>
    public IReadOnlyList<string> BuildHostList(IEnumerable<SitePack> catalog) =>
        catalog.Where(IsPackEnabled).SelectMany(p => p.Domains)
            .Concat(CustomDomains.Where(SitePacks.IsValidDomain)) // Elle düzenlenmiş ayar dosyasına karşı
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public IReadOnlyList<string> BuildPinList(IEnumerable<SitePack> catalog) =>
        catalog.Where(IsPackEnabled).SelectMany(p => p.Pin ?? []).Where(SitePacks.IsValidDomain)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

public static class AppPaths
{
    public static string SettingsFile { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EngelsizDPI", "settings.json");

    /// <summary>Günlük gibi paylaşılan veriler (C:\ProgramData\EngelsizDPI).</summary>
    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "EngelsizDPI");

    /// <summary>
    /// Yönetici olarak çalıştırılan motor dosyaları. Kuruluyken yalnızca yöneticilerin yazabildiği Program Files
    /// altında durur: uygulama UAC sormadan yönetici olarak başlayabildiği için, sıradan bir sürecin
    /// değiştirebileceği bir klasörden exe/dll çalıştırmak yetki yükseltme açığı olurdu.
    /// </summary>
    public static string EngineDir { get; } = OperatingSystem.IsWindows() && Installer.IsRunningInstalled
        ? Path.Combine(Installer.InstallDir, "engine")
        : Path.Combine(DataDir, "engine");

    /// <summary>v1.1.0'ın kullanıcının yazabildiği yerlerde bıraktığı ve artık kullanılmayan klasörler.</summary>
    public static IEnumerable<string> LegacyWritableDirs =>
    [
        Path.Combine(DataDir, "engine"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EngelsizDPI"),
    ];

    public static string HostListFile => Path.Combine(EngineDir, "hosts.txt");

    /// <summary>
    /// ProgramData altındaki klasörlere Windows varsayılan olarak bütün kullanıcıların dosya eklemesine izin verir.
    /// Yönetici olarak çalışan uygulama buraya günlük yazdığı (ve günlüğü döndürürken dosya taşıdığı) için, sıradan
    /// bir programın oraya bağlantı (junction/symlink) koyup yönetici sürecine başka bir dosyayı yazdırması
    /// engellenir: klasör yalnızca SYSTEM ve yöneticilere yazılabilir, kullanıcılara salt okunur yapılır.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static void SecureDataDir()
    {
        try
        {
            var dir = Directory.CreateDirectory(DataDir);
            var all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));
            // Klasörü daha önce başka biri oluşturduysa sahibi olarak izinleri geri açabilirdi.
            security.SetOwner(admins);
            dir.SetAccessControl(security);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or PrivilegeNotHeldException)
        {
            Log.Write("Veri klasörünün izinleri ayarlanamadı: " + e.Message);
        }
    }
}
