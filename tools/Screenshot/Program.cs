// Arayüzü ekran olmadan render edip PNG olarak kaydeder (geliştirme aracı; motor çalıştırılmaz).
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using EngelsizDPI;
using EngelsizDPI.Core;
using EngelsizDPI.ViewModels;
using EngelsizDPI.Views;

var outDir = args.Length > 0 ? args[0] : ".";
AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();

const PackStatus Open = PackStatus.Open, Blocked = PackStatus.Blocked, Testing = PackStatus.Testing;

void Shot(string name, Action<MainViewModel> setup, int height = 760, string theme = AppTheme.Dark, AppSettings? settings = null, double wait = 0.4)
{
    AppTheme.Apply(theme);
    var vm = new MainViewModel(null, settings ?? new AppSettings { DisabledPacks = [], CustomDomains = ["reddit.com"] });
    var w = new MainWindow { DataContext = vm, Width = 460, Height = height };
    w.Show();
    setup(vm);
    Dispatcher.UIThread.RunJobs();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    // Animasyonlu ekranlarda (ışık, kapının çizilmesi) o anki kare çekilsin.
    if (wait > 0) Thread.Sleep(TimeSpan.FromSeconds(wait));
    Dispatcher.UIThread.RunJobs();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    using (var fs = File.Create(Path.Combine(outDir, name + ".png")))
#pragma warning disable CS0618 // Geliştirme aracı; PNG varsayılanı yeterli.
        w.CaptureRenderedFrame()!.Save(fs);
#pragma warning restore CS0618
    w.AllowClose = true;
    w.Close();
}

void Set(MainViewModel vm, ConnectionState state, string text, string detail, ErrorHelp? help, params PackStatus[] statuses)
{
    vm.IsBusy = state == ConnectionState.Busy;
    vm.State = state;
    vm.StatusText = text;
    vm.StatusDetail = detail;
    vm.Help = help;
    vm.Update.StatusText = $"Güncel · v{UpdateService.CurrentVersion}";
    for (var i = 0; i < statuses.Length && i < vm.VisiblePacks.Count; i++) vm.VisiblePacks[i].Status = statuses[i];
}

void On(MainViewModel vm)
{
    Set(vm, ConnectionState.On, "Bağlı", "2 saat 14 dakikadır açık", null, Open, Open, Open);
    vm.LastTestText = "Son test: 3 dakika önce";
}

foreach (var (suffix, theme) in new[] { ("koyu", AppTheme.Dark), ("acik", AppTheme.Light) })
{
    Shot($"ana-bagli-{suffix}", On, theme: theme, wait: 1);
    Shot($"ana-cizim-{suffix}", On, theme: theme, wait: 0.15);
    Shot($"ana-kapali-{suffix}", vm => Set(vm, ConnectionState.Off, "Kapalı", "Engelli siteler açılmaz", null), theme: theme);
    Shot($"ana-baglaniyor-{suffix}", vm => Set(vm, ConnectionState.Busy, "Bağlanıyor", "Siteler test ediliyor", null, Testing, Testing, Testing), theme: theme, wait: 0.7);
    Shot($"ana-durduruldu-{suffix}", vm => Set(vm, ConnectionState.Paused, "Durduruldu", "14 dakika sonra kendiliğinden açılacak", null), theme: theme);
    Shot($"ana-kismen-{suffix}", vm =>
    {
        Set(vm, ConnectionState.Warning, "Kısmen açık", "3 sitenin 2 tanesi açık", ErrorHelp.SitesClosed(["reddit.com"], ["reddit.com"]), Open, Open, Blocked);
        vm.LastTestText = "Son test: az önce";
    }, theme: theme);
    Shot($"ana-hata-{suffix}", vm =>
    {
        Set(vm, ConnectionState.Error, "Bağlanamadı", "Siteler şu an açılmıyor", ErrorHelp.ForDriver(1275));
        vm.ShowHelpSteps = true;
        vm.ConflictText = "Eski bir GoodbyeDPI servisi kurulu (GoodbyeDPI-Turkey veya DNSChanger).";
    }, 960, theme, wait: 1);
    Shot($"sorunu-bul-{suffix}", vm =>
    {
        On(vm);
        var items = Diagnosis.Explain(new(true, true, "Yandex", true, null, null,
            [("Discord", SiteResult.Open), ("Roblox", SiteResult.Reset), ("reddit.com", SiteResult.Timeout)]));
        foreach (var item in items) vm.DiagnosisItems.Add(item);
        vm.DiagnosisSummary = Diagnosis.Summary(items);
    }, 1050, theme, wait: 1);
    Shot($"siteler-{suffix}", vm => { On(vm); vm.SelectedTab = MainViewModel.SitesTab; vm.UndoText = "ornek.com silindi"; }, theme: theme);
    Shot($"siteler-ekle-{suffix}", vm =>
    {
        On(vm);
        vm.SelectedTab = MainViewModel.SitesTab;
        vm.LastAddedDomain = "reddit.com";
        vm.AddMessage = "reddit.com şu adresleri de kullanıyor ve engelli görünüyor:";
        vm.ScanResults.Add(new ScanSuggestion("redd.it"));
        vm.ScanResults.Add(new ScanSuggestion("redditstatic.com"));
    }, theme: theme);
    Shot($"siteler-yok-{suffix}", vm => { On(vm); vm.SelectedTab = MainViewModel.SitesTab; vm.SiteQuery = "olmayansite.com"; }, 560, theme);
    Shot($"ayarlar-{suffix}", vm =>
    {
        On(vm);
        vm.SelectedTab = MainViewModel.SettingsTab;
        vm.Attempts.Add(new MethodAttempt("a", "Standart", "2/3", "Açıldı: Discord, Roblox · Açılmadı: reddit.com"));
        vm.Attempts.Add(new MethodAttempt("b", "Alternatif 1", "3/3", "Açıldı: Discord, Roblox, reddit.com") { Chosen = true });
    }, 1330, theme);
    Shot($"ilk-acilis-{suffix}", vm => vm.IsOnboarding = true, theme: theme, wait: 1);
    Shot($"guncelleme-{suffix}", vm =>
    {
        On(vm);
        vm.Update.BannerText = "EngelsizDPI v1.6.0 kurulmaya hazır";
        vm.Update.StatusText = "v1.6.0 mevcut";
        vm.Update.BannerDetail = "Bir sonraki açılışta kendiliğinden kurulur. İsterseniz şimdi kurabilirsiniz; bağlantı birkaç saniye kesilir.";
        vm.Update.IsReady = true;
        vm.Update.IsAvailable = true;
        vm.Notice = "EngelsizDPI kuruldu. Artık Başlat menüsünden ve masaüstünden açabilirsiniz; indirdiğiniz dosyayı silebilirsiniz.";
    }, 900, theme, wait: 1);
}

// README görselleri: özel site yok, Wattpad açık; sürüm yazısı derlemeye -p:Version ile verilir.
AppSettings ReadmeSettings() => new() { DisabledPacks = [], EnabledPacks = ["wattpad"] };
Shot("readme-koyu", On, 700, AppTheme.Dark, ReadmeSettings(), 1);
Shot("readme-acik", On, 700, AppTheme.Light, ReadmeSettings(), 1);
Shot("readme-paketler", vm => { On(vm); vm.SelectedTab = MainViewModel.SitesTab; }, 700, AppTheme.Dark, ReadmeSettings());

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
