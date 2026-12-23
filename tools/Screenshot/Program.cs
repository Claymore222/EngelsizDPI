// Arayüzü ekran olmadan render edip PNG olarak kaydeder (geliştirme aracı; motor çalıştırılmaz).
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using EngelsizDPI;
using EngelsizDPI.Core;
using EngelsizDPI.ViewModels;
using EngelsizDPI.Views;

var outDir = args.Length > 0 ? args[0] : ".";
// İkinci değer (koyu / acik) verilirse yalnızca o tema çekilir; iki tema aynı anda ayrı süreçlerde çekilebilir.
var only = args.Length > 1 ? args[1] : null;
AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();

const PackStatus Open = PackStatus.Open, Blocked = PackStatus.Blocked, Testing = PackStatus.Testing;

void Shot(string name, Action<MainViewModel> setup, int height = 680, string theme = AppTheme.Dark, AppSettings? settings = null, double wait = 1.5, Action<MainWindow>? after = null)
{
    AppTheme.Apply(theme);
    var vm = new MainViewModel(null, settings ?? new AppSettings { DisabledPacks = [], CustomDomains = ["reddit.com"] });
    var w = new MainWindow { DataContext = vm, Height = height };
    w.Show();
    setup(vm);
    Tick(0.1);
    after?.Invoke(w);
    // Animasyonlar (kapının açılması, panelin genişlemesi) ilerlesin; bekleme bitince o anki kare çekilir.
    Tick(wait);
    using (var fs = File.Create(Path.Combine(outDir, name + ".png")))
#pragma warning disable CS0618 // Geliştirme aracı; PNG varsayılanı yeterli.
        w.CaptureRenderedFrame()!.Save(fs);
#pragma warning restore CS0618
    w.AllowClose = true;
    w.Close();
}

void Tick(double seconds)
{
    var until = DateTime.UtcNow.AddSeconds(seconds);
    do
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Thread.Sleep(15);
    } while (DateTime.UtcNow < until);
}

void Set(MainViewModel vm, ConnectionState state, string text, string detail, ErrorHelp? help, params PackStatus[] statuses)
{
    vm.IsBusy = state == ConnectionState.Busy;
    vm.State = state;
    vm.StatusText = text;
    vm.StatusDetail = detail;
    vm.Help = help;
    vm.Update.StatusText = "En yeni sürümü kullanıyorsunuz";
    for (var i = 0; i < statuses.Length && i < vm.VisiblePacks.Count; i++) vm.VisiblePacks[i].Status = statuses[i];
}

void On(MainViewModel vm)
{
    Set(vm, ConnectionState.On, "Bağlı", "2 saat 14 dakikadır açık", null, Open, Open, Open);
    vm.LastTestText = "Son test: 3 dakika önce";
}

foreach (var (suffix, theme) in new[] { ("koyu", AppTheme.Dark), ("acik", AppTheme.Light) })
{
    if (only is not null && only != suffix) continue;
    Shot($"ana-bagli-{suffix}", On, theme: theme);
    Shot($"ana-acilis-{suffix}", On, theme: theme, wait: 0.45);
    Shot($"ana-kapali-{suffix}", vm => Set(vm, ConnectionState.Off, "Kapalı", "Siteleri açmak için Bağlan'a basın", null), theme: theme);
    Shot($"ana-baglaniyor-{suffix}", vm =>
    {
        Set(vm, ConnectionState.Busy, "Bağlanıyor", "Siteler deneniyor", null, Open, Testing, Testing);
        vm.Progress = 0.5;
    }, theme: theme);
    Shot($"ana-ara-{suffix}", vm => Set(vm, ConnectionState.Paused, "Ara verildi", "14 dakika sonra kendiliğinden açılacak", null), theme: theme);
    Shot($"ana-kismen-{suffix}", vm =>
    {
        vm.SomeOpen = true;
        Set(vm, ConnectionState.Warning, "Kısmen açık", "3 sitenin 2 tanesi açık", ErrorHelp.SitesClosed(["reddit.com"], ["reddit.com"]), Blocked, Open, Open);
    }, theme: theme);
    Shot($"ana-ariyor-{suffix}", vm =>
    {
        Set(vm, ConnectionState.Busy, "Çözüm aranıyor", "Alternatif 1 yöntemi deneniyor", null, Testing, Testing, Testing);
        vm.IsSearching = true;
        vm.Steps[0].Tried = vm.Steps[1].Trying = true;
        vm.Progress = 0.4;
    }, theme: theme);
    Shot($"ana-hata-{suffix}", vm =>
    {
        Set(vm, ConnectionState.Error, "Bağlanamadı", "Siteler şu an açılmıyor", ErrorHelp.ForDriver(1275));
        vm.ShowHelpSteps = true;
        vm.ConflictText = "Eski bir GoodbyeDPI servisi kurulu (GoodbyeDPI-Turkey veya DNSChanger).";
    }, 960, theme);
    Shot($"ekle-{suffix}", On, theme: theme, after: w => w.Home.ShowAddBox());
    Shot($"yardim-{suffix}", vm =>
    {
        On(vm);
        var items = Diagnosis.Explain(new(true, true, "Yandex", true, null, null,
            [("Discord", SiteResult.Open), ("Roblox", SiteResult.Reset), ("reddit.com", SiteResult.Timeout)]));
        foreach (var item in items) vm.DiagnosisItems.Add(item);
        vm.DiagnosisSummary = Diagnosis.Summary(items);
        vm.Page = PanelPage.Help;
    }, theme: theme);
    Shot($"siteler-{suffix}", vm => { On(vm); vm.Page = PanelPage.Sites; vm.UndoText = "ornek.com silindi"; }, theme: theme);
    Shot($"siteler-ekle-{suffix}", vm =>
    {
        On(vm);
        vm.Page = PanelPage.Sites;
        vm.LastAddedDomain = "reddit.com";
        vm.AddMessage = "reddit.com eklendi.";
        vm.ScanResults.Add(new ScanSuggestion("redd.it"));
        vm.ScanResults.Add(new ScanSuggestion("redditstatic.com"));
    }, theme: theme);
    Shot($"siteler-yok-{suffix}", vm => { On(vm); vm.Page = PanelPage.Sites; vm.SiteQuery = "olmayansite.com"; }, theme: theme);
    Shot($"genel-{suffix}", vm => { On(vm); vm.Page = PanelPage.General; }, theme: theme);
    Shot($"baglanti-{suffix}", vm =>
    {
        On(vm);
        vm.Page = PanelPage.Connection;
        vm.Attempts.Add(new MethodAttempt("a", "Standart", "2/3", "Açıldı: Discord, Roblox · Açılmadı: reddit.com"));
        vm.Attempts.Add(new MethodAttempt("b", "Alternatif 1", "3/3", "Açıldı: Discord, Roblox, reddit.com") { Chosen = true });
    }, 760, theme);
    Shot($"yedekleme-{suffix}", vm => { On(vm); vm.Page = PanelPage.Backup; vm.SettingsMessage = "Ayarlar kaydedildi: engelsizdpi.json"; }, theme: theme);
    Shot($"ilk-acilis-{suffix}", vm => vm.IsOnboarding = true, theme: theme);
    Shot($"guncelleme-{suffix}", vm =>
    {
        On(vm);
        vm.Update.BannerText = "EngelsizDPI v1.6.0 kurulmaya hazır";
        vm.Update.StatusText = "1.6.0 sürümü hazır";
        vm.Update.BannerDetail = "Bir sonraki açılışta kendiliğinden kurulur. İsterseniz şimdi kurabilirsiniz; bağlantı birkaç saniye kesilir.";
        vm.Update.IsReady = true;
        vm.Update.IsAvailable = true;
        vm.Notice = "EngelsizDPI kuruldu. Artık Başlat menüsünden ve masaüstünden açabilirsiniz; indirdiğiniz dosyayı silebilirsiniz.";
    }, 960, theme);
}

if (only == "acik") return;

// README görselleri: özel site yok, Wattpad açık; sürüm yazısı derlemeye -p:Version ile verilir.
AppSettings ReadmeSettings() => new() { DisabledPacks = [], EnabledPacks = ["wattpad"] };
Shot("readme-koyu", On, theme: AppTheme.Dark, settings: ReadmeSettings());
Shot("readme-acik", On, theme: AppTheme.Light, settings: ReadmeSettings());
Shot("readme-paketler", vm => { On(vm); vm.Page = PanelPage.Sites; }, theme: AppTheme.Dark, settings: ReadmeSettings());

// Tepsi ikonları (her durum için) ve uygulama ikonu: ikon-*.png dosyalarından Assets/app.ico üretilir (bkz. MIMARI §8).
void SaveIcon(ConnectionState state, int size, double thickness, string name)
{
    using var icon = App.DrawStatusIcon(state, size, thickness);
#pragma warning disable CS0618 // Geliştirme aracı; PNG varsayılanı yeterli.
    icon.Save(Path.Combine(outDir, name + ".png"));
#pragma warning restore CS0618
}
foreach (var state in Enum.GetValues<ConnectionState>()) SaveIcon(state, 64, 12, $"tepsi-{state}");
foreach (var size in new[] { 16, 24, 32, 48, 64, 128, 256 }) SaveIcon(ConnectionState.On, size, size <= 32 ? 12 : 10, $"ikon-{size}");
SaveIcon(ConnectionState.On, 512, 10, "logo");
