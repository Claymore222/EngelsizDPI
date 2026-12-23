# EngelsizDPI — Mimari ve Çalışma Mantığı

Bu belge, projeyi ilk kez açan bir geliştiricinin (insan ya da yapay zekâ) kodu okumadan önce bilmesi
gerekenleri anlatır: uygulama neyi, nasıl ve neden öyle yapıyor. Olası sorunlar ve çözümleri için
[SORUN-GIDERME.md](SORUN-GIDERME.md), çalışma kuralları için kökteki [AGENTS.md](../AGENTS.md) dosyasına bakın.

---

## 1. Ne yapıyor?

Türkiye'de erişime kapatılan sitelere (varsayılan olarak Discord ve Roblox) VPN kullanmadan erişim sağlayan,
sistem tepsisinde çalışan bir Windows uygulaması. Arka planda [GoodbyeDPI](https://github.com/ValdikSS/GoodbyeDPI)
çalıştırır, DNS sorgularını güvenli bir sunucuya yönlendirir, siteleri kendisi test eder ve kendini kurar,
günceller, Windows açılışında başlatır.

Temel ilkeler:

- **Sistemi kirletmemek.** Kalıcı Windows servisi kurulmaz, Windows DNS ayarlarına dokunulmaz. GoodbyeDPI
  uygulamanın alt sürecidir; uygulama kapanınca (çökse bile) her şey eski hâline döner.
- **Yalnızca seçilen siteler.** Engel aşma, listedeki alan adlarına uygulanır (`--blacklist`). Oyunlar ve diğer
  trafik etkilenmez.
- **Kullanıcıya iş bırakmamak.** Tek exe indirilir; kendini kurar, UAC'yi yalnızca ilk seferde sorar, kendini
  günceller.

---

## 2. Engel nasıl çalışıyor, nasıl aşılıyor?

### Engelleme

Türk operatörleri engelli siteleri **SNI tabanlı DPI** (derin paket incelemesi) ile tespit eder. HTTPS
bağlantısının ilk paketi olan TLS ClientHello'da site adı (SNI) açık metin olarak gider. DPI cihazı bu adı
görür ve bağlantıya sahte bir TCP RST gönderir. Geliştirici hattında ölçüldüğü üzere RST yaklaşık **20 ms**
içinde gelir. `curl` ile `Recv failure: Connection was reset` (çıkış kodu 35) olarak görünür.

Bazı operatörler ayrıca **DNS'i zehirler**: 53. porttaki DNS trafiğini araya girip yanıtlar ve engelli alan
adı için yanlış IP döner. Bu yüzden yalnızca Windows'ta DNS'i 1.1.1.1 yapmak her zaman yetmez.

**IP engeli** ayrı bir şeydir: sunucunun IP adresine giden trafik tamamen düşürülür. `curl`'de zaman aşımı
(çıkış kodu 28) olarak görünür. DPI atlatma bunu **açamaz**; yalnızca VPN ya da proxy açar.

### Atlatma

GoodbyeDPI, [WinDivert](https://github.com/basil00/WinDivert) çekirdek sürücüsüyle giden paketleri yakalar ve:

- ClientHello'yu parçalara böler; SNI tek pakette görünmez.
- DPI cihazına ulaşan ama sunucuya ulaşmayan **sahte paketler** gönderir: düşük TTL (`--set-ttl`), yanlış
  sağlama toplamı (`--wrong-chksum`) ya da yanlış sıra numarası (`--wrong-seq`). DPI cihazı sahte paketi
  gerçek sanar ve oturumu yanlış izler.
- `--dns-addr/--dns-port` ile 53. porttaki UDP DNS sorgularını standart dışı bir porta yönlendirir: **Yandex DNS,
  1253** (`77.88.8.8`, IPv6 `2a02:6b8::feed:0ff`), o yanıt vermezse **AdGuard'ın filtresiz sunucusu, 5353**
  (`94.140.14.140`, IPv6 `2a10:50c0::1:ff`). Operatör standart dışı portu ele geçirmez. Liste: `SecureDns.Servers`.

Trafik başka bir sunucudan geçmez, bu yüzden hız kaybı olmaz.

### Yöntemler (profiller)

`Core/Profiles.cs`. Argümanlar [GoodbyeDPI-Turkey](https://github.com/cagritaskn/GoodbyeDPI-Turkey)'in test
edilmiş `.cmd` dosyalarından alınmıştır. Site listesi ve DNS argümanlarını motor ayrıca ekler.

| Id | Ad | Argümanlar | Not |
|---|---|---|---|
| `standard` | Standart | `-5 --set-ttl 5` | Varsayılan. Türk Telekom, Vodafone, Türknet |
| `ttl3` | Alternatif 1 | `--set-ttl 3` | Superonline |
| `mode5` | Alternatif 2 | `-5` | Otomatik TTL |
| `mode9` | Alternatif 3 | `-9` | `-q` içerir: QUIC/HTTP3'ü **tüm siteler için** engeller |
| `mode7` | Alternatif 4 | `-7` | Yalnızca yanlış sağlama toplamı |

GoodbyeDPI'ın hazır modları: `-5` = `-f 2 -e 2 --auto-ttl --reverse-frag --max-payload`,
`-7` = `-f 2 -e 2 --wrong-chksum --reverse-frag --max-payload`,
`-9` = `-f 2 -e 2 --wrong-seq --wrong-chksum --reverse-frag --max-payload -q`.

### Site listesi eşleşmesi

`--blacklist hosts.txt`, listedeki alan adını ve **onun alt alan adlarını** kapsar (`discord.com` →
`cdn.discord.com`). Farklı bir alan adını kapsamaz (`discord.com` listede olsa da `discordapp.net` ayrıca
yazılmalı). Kodda aynı mantık `SiteScanner.IsCovered` içinde de var.

### Kapsam dışı

GoodbyeDPI yalnızca TCP üzerindeki TLS/HTTP'yi ve DNS'i işler. Discord sesli sohbet ve Roblox oyun içi
bağlantılar UDP'dir; şu an bunlara dokunulmuyor (şimdilik operatörler bunları engellemiyor). Gerekirse çözüm,
`IBypassEngine` arkasına eklenecek bir zapret (`winws`) motorudur.

---

## 3. Teknoloji

| Parça | Seçim |
|---|---|
| Dil / çalışma zamanı | C# / .NET 10, `net10.0`, `Nullable` ve `ImplicitUsings` açık |
| Arayüz | Avalonia 12.1.3 (Fluent tema, Inter yazı tipi), derlenmiş bağlamalar varsayılan |
| MVVM | CommunityToolkit.Mvvm 8.4.2 (`[ObservableProperty]`, `[RelayCommand]`) |
| DPI motoru | GoodbyeDPI v0.2.3rc3 + WinDivert 2.2 (`src/EngelsizDPI/Engine/win-x64/`, exe'ye gömülü) |
| Test | xunit.v3 4.0.1, Microsoft Testing Platform (`global.json`) |
| Yayın | Tek dosya, self-contained `win-x64` exe (yalnızca `-r` verilince) |
| Başlatıcı | `EngelsizDPI.Launcher`: Native AOT (yayında Visual Studio C++ araçları gerekir) |
| CI | Her push: test + yayın derlemesi (`test.yml`). `v*` etiketi: test → publish → SHA-256 → Release (`release.yml`) |

---

## 4. Depo yapısı

```
EngelsizDPI.slnx
global.json                       Test çalıştırıcısı: Microsoft.Testing.Platform
packs/packs.json                  Hazır site paketleri (uzaktan güncellenir, exe'ye de gömülür)
.github/workflows/test.yml        Her push'ta test ve yayın derlemesi (packs.json hataları da burada yakalanır)
.github/workflows/release.yml     Sürüm yayını
.github/ISSUE_TEMPLATE/site-onerisi.yml   "Herkese öner" düğmesinin açtığı form
.github/ISSUE_TEMPLATE/sorun-bildirimi.yml "Sorun bildir" düğmesinin açtığı form
src/EngelsizDPI.Launcher/         Uygulamayı temiz ortam değişkenleriyle açan küçük yerel exe (bkz. §6)
src/EngelsizDPI/
  Program.cs                      Giriş noktası: yetki, kurulum, tek kopya, bekleyen güncelleme
  App.axaml(.cs)                  Tema kaynakları, tepsi ikonu, uygulama yaşam döngüsü
  app.manifest                    asInvoker (UAC'yi manifest değil Elevation istiyor)
  Core/
    Elevation.cs                  Yönetici yetkisi: Launch görevi ya da UAC
    AutoStart.cs                  Zamanlanmış görevler (Launch, Autostart)
    AppLauncher.cs                Gömülü başlatıcıyı kurulum klasörüne çıkarır
    Installer.cs                  Kendini kurma, kaldırma, kısayollar, Uninstall kaydı
    StartupHealth.cs              Bozuk sürüm tespiti: üst üste açılamayan sürümden geri dönüş
    NativeExtraction.cs           Yerel kütüphaneleri %TEMP% yerine Program Files altına çıkarmak için yeniden başlatma
    GoodbyeDpiEngine.cs           Motor: dosyaları çıkarır, goodbyedpi.exe'yi başlatır, çakışmaları bulur
    WinDivertKeepAlive.cs         Sürücüye boş bir handle tutar (1058 hatası çözümü)
    WinDivertHandles.cs           Açık WinDivert handle'larını listeler: GoodbyeDPI'ın filtresi gerçekten açık mı
    KillOnCloseJob.cs             Job Object: uygulama ölünce goodbyedpi da ölür
    IBypassEngine.cs              Motor arayüzü + EngineFactory
    ErrorHelp.cs                  Hata: kısa başlık + "Ne yapmalıyım?" adımları (sürücü hata kodları burada)
    ConnectivityTester.cs         Sitenin açılıp açılmadığını ve açılmıyorsa nedenini ölçer (SiteResult)
    ConnectionServices.cs         Bağlantı akışının ağa dokunduğu yerler; testlerde taklidi kullanılır
    Diagnosis.cs                  "Sorunu bul" ölçümlerini sade dille açıklar (yan etkisiz)
    NetworkIdentity.cs            Bağlı olunan ağın Windows kimliği (ağa göre yöntem için)
    SecureDns.cs                  Güvenli DNS sunucuları (asıl + yedek), sınama, internet var mı kontrolü
    DnsPins.cs                    UDP DNS'te çözülmeyen adları hosts dosyasına yazar
    TrayBalloon.cs                Windows bildirimi
    SettingsBackup.cs             Ayar yedeği: dışa aktarma ve doğrulayarak geri yükleme
    SiteInput.cs, TimeText.cs     Site girdisini ayıklama, süreleri yazma
    ProblemReport.cs              "Sorun bildir": durum metni ve önceden doldurulmuş GitHub form adresi
    Profiles.cs                   Yöntemler
    MethodFinder.cs               Otomatik bul'un karar mantığı (yan etkisiz)
    SystemTools.cs                Windows araçlarının tam yolları (schtasks, sc, cmd, ping, explorer)
    SitePacks.cs                  Paket kataloğu: ayrıştırma, doğrulama, uzaktan yenileme
    SiteScanner.cs                Eklenen sitenin kullandığı engelli alan adlarını bulur
    UpdateService.cs              GitHub Releases'ten kendini güncelleme
    AppSettings.cs                Ayarlar + AppPaths (tüm dosya yolları)
    AppTheme.cs, Log.cs, Shell.cs
  ViewModels/MainViewModel.cs     Durum, yan panel, ilk açılış
  ViewModels/MainViewModel.Connection.cs  Bağlanma, iptal, durdurma, Otomatik bul, sağlık denetimi
  ViewModels/MainViewModel.Sites.cs       Site listesi, ekleme, silme/geri alma, tarama
  ViewModels/MainViewModel.Settings.cs    Ayarlar, yedekleme, Sorunu bul, sorun bildirme
  ViewModels/PackItem.cs          Liste satırları
  ViewModels/UpdateViewModel.cs   Güncelleme bandı ve tepsi öğesi
  Views/MainWindow.axaml(.cs)     Tek pencere: kendi başlık çubuğu, panel için genişleme; kapatınca tepsiye gizlenir
  Views/HomeView, OnboardingView  Ana ekran ve ilk açılış ekranı
  Views/PanelView                 Sağda açılan panel: menü ve sayfalar
  Views/SitesView, GeneralPage, ConnectionPage, BackupPage, HelpPage   Panel sayfaları
  Views/AddSiteForm, SiteRow, ScanResultCard   Birden fazla yerde kullanılan parçalar
  Views/DoorScene.cs              Kapı sahnesi: durum göstergesi ve animasyonları
  Views/LogoMark.cs               Logo çizimi (tepsi ve uygulama ikonu)
  Views/Themes.axaml              Düğme ve anahtarın şablonu
  Views/Styles.axaml              Ortak stiller
tests/EngelsizDPI.Tests/          Testler; Fakes.cs motor ve ağ taklitleri
tools/Screenshot/                 Arayüzü ekransız render edip PNG kaydeder
```

---

## 5. Açılış akışı ve yetki modeli

GoodbyeDPI bir çekirdek sürücüsü yüklediği için **yönetici yetkisi** şarttır. Her açılışta UAC sormamak için
uygulama normal kullanıcı olarak başlar (`app.manifest`: `asInvoker`) ve yetkiyi kendisi alır.

```
Kullanıcı exe'yi açar (asInvoker, yönetici değil)
 └─ Program.Main → (--from-task argümanı ayıklanır) → Elevation.Elevate(args, fromTask)
     ├─ Argüman yok + (kurulu kopyanın kendisi ya da kurulu sürüm güncel ve bozuk değil)
     │  + "EngelsizDPI\Launch-<SID>" görevi var
     │    → schtasks /run → görev EngelsizDPI.Launcher.exe'yi, o da exe'yi --from-task ile yönetici olarak
     │      başlatır (UAC YOK). Görevin açacağı dosya silinmişse görev denenmez, UAC sorulur
     ├─ --from-task ile gelip yine yönetici değilse (hesap artık yönetici değil)
     │    → görev tekrar çalıştırılmaz (sonsuz döngü olurdu), UAC sorulur
     └─ Aksi halde → runas ile UAC sorulur (ilk kurulumda bir kez)
     (bu süreç çıkar)

Yönetici süreç → Program.Main
 1. --uninstall  → RunUninstall (çalışan kopyayı Exit olayıyla kapatır, her şeyi siler)
 2. Installer.Decide():
      RunHere          → kurulu kopyadan ya da geliştirme ortamından çalışıyoruz, devam
      LaunchInstalled  → kurulu sürüm aynı/yeni: kurulu kopyayı başlat (açıksa öne getir), çık
      InstallAndLaunch → kendini Program Files'a kopyala, kurulu kopyayı --installed ile başlat, çık
 3. Tek kopya mutex'i (--updated ile 20 sn bekler; başka kopya varsa Show olayını tetikleyip çıkar)
 4. Bekleyen güncelleme varsa (ve Otomatik güncelle açıksa) uygula, yeni sürümü başlat, çık
 5. Kurulu kopyaysa StartupHealth.BeginStartup: bu sürüm üst üste 2 kez sağlıklı açılamadıysa ve .old
    duruyorsa önceki sürüme dön, bu sürümü atla, çık (bkz. §10.1)
 6. Installer.RefreshInstalledState(): Uninstall kaydı, kısayol, Launch görevi tazelenir, eski ortak görevler
    kullanıcıya özel ada taşınır, eski klasörler silinir
 7. Show/Exit olay dinleyicileri → Avalonia başlar (App.OnFrameworkInitializationCompleted)
 8. 10 sn sorunsuz çalışınca açılış sağlıklı sayılır, ardından güncelleme denetimleri başlar
```

**Zamanlanmış görevler** (`AutoStart.cs`, XML ile oluşturulur çünkü `schtasks` varsayılanları pilde başlatmayı
engeller ve görevi 72 saat sonra sonlandırır):

| Görev | Tetikleyici | Argüman | Amaç |
|---|---|---|---|
| `EngelsizDPI\Launch-<SID>` | Yok | `--from-task` | UAC'siz yönetici başlatma; kurulumda ve her açılışta yeniden oluşturulur |
| `EngelsizDPI\Autostart-<SID>` | Oturum açılışı (beklemesiz) | `--tray` | "Windows açılınca başlat" ayarı |
| `EngelsizDPI\Launch`, `EngelsizDPI\Autostart` | — | — | v1.2.0–v1.3.x'in ortak görevleri; taşınır/silinir |
| `EngelsizDPI` (kök) | — | — | v1.1.0 ve öncesinin görevi; taşınır |

**Görevler kullanıcıya özeldir** (`<SID>` = görevi oluşturan Windows kullanıcısının SID'i). `InteractiveToken`
görevi yalnızca sahibinin oturumunda çalışır; ortak ad kullanılsaydı aynı bilgisayardaki ikinci kullanıcı
birincinin görevini ezer, kendi açılışında pencere hiç gelmezdi. Eski ortak görevler, yalnızca o kullanıcıya
aitse (görev XML'indeki `UserId` SID ya da `DOMAIN\kullanıcı`) taşınır. Kaldırma, `\EngelsizDPI\`
klasöründeki **bütün** kullanıcıların görevlerini siler.

Hepsi `RunLevel=HighestAvailable`, `LogonType=InteractiveToken`, `MultipleInstancesPolicy=Parallel`.
**Parallel önemlidir:** uygulama tepside çalışırken görev "çalışıyor" sayılır. `IgnoreNew` olsaydı ikinci açılış
hiç başlamaz, pencere öne gelmezdi.

**Komut satırı argümanları:**

| Argüman | Anlam |
|---|---|
| `--tray` | Pencereyi gösterme (oturum açılışı) |
| `--connect` | Ayardan bağımsız olarak açılışta bağlan (güncelleme öncesi bağlıysa) |
| `--updated` | Güncelleme sonrası başlatıldı; eski kopyanın kapanmasını 20 sn bekle |
| `--installed` | Kurulumdan hemen sonra; "kuruldu" bilgi bandını göster |
| `--uninstall [--quiet]` | Kaldır (Windows "Yüklü uygulamalar" bunu çağırır) |
| `--from-task` | Launch görevi başlattı (Main en başta ayıklar; yalnızca döngü koruması için) |
| `--secure-runtime` | Güvenli çıkarma klasörüyle yeniden başlatılan kopya (Main en başta ayıklar; döngü koruması) |

**Adlandırılmış nesneler:** `Local\EngelsizDPI.Instance` (mutex), `Local\EngelsizDPI.Show` (ikinci açılış
pencereyi öne getirir), `Local\EngelsizDPI.Exit` (kurulum/kaldırma çalışan kopyayı kapatır). Exit olayı mutex
alındıktan sonra `Reset()` edilir; yoksa kimsenin dinlemediği eski sinyal, yeni açılan kopyayı hemen kapatırdı.

---

## 6. Dosya yolları ve kurulum

Tüm yollar `Core/AppSettings.cs` içindeki `AppPaths`, `Installer` ve `UpdateService` sınıflarındadır.

| Ne | Yol | Kim yazabilir |
|---|---|---|
| Kurulu exe | `C:\Program Files\EngelsizDPI\EngelsizDPI.exe` | Yalnızca yönetici |
| Başlatıcı | `C:\Program Files\EngelsizDPI\EngelsizDPI.Launcher.exe` | Yalnızca yönetici |
| Motor dosyaları (kuruluyken) | `C:\Program Files\EngelsizDPI\engine\` | Yalnızca yönetici |
| İndirilen güncellemeler (kuruluyken) | `C:\Program Files\EngelsizDPI\updates\` | Yalnızca yönetici |
| Yerel kütüphaneler (SkiaSharp, HarfBuzz, ANGLE) | `C:\Program Files\EngelsizDPI\runtime\EngelsizDPI\<özet>\` | Yalnızca yönetici |
| Uzun bağlantılar için internet kısayolu | `C:\Program Files\EngelsizDPI\baglanti.url` | Yalnızca yönetici |
| Motor dosyaları (kurulu değilken) | `C:\ProgramData\EngelsizDPI\engine\` | — |
| Günlük | `C:\ProgramData\EngelsizDPI\logs\engelsizdpi.log` (1 MB'da `.1`'e döner) | Yalnızca yönetici (`SecureDataDir`) |
| Ayarlar | `%AppData%\EngelsizDPI\settings.json` | Kullanıcı |
| Paket önbelleği | `%AppData%\EngelsizDPI\packs.json` | Kullanıcı |
| Açılış durumu / atlanan sürüm | `C:\Program Files\EngelsizDPI\startup-state`, `skipped-version` | Yalnızca yönetici |
| Kısayollar | Ortak Başlat menüsü ve ortak masaüstü: `EngelsizDPI.lnk` | — |
| Kaldırma kaydı | `HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\EngelsizDPI` | — |

**Güvenlik kararı:** Uygulama UAC sormadan yönetici olarak başlayabildiği için, yönetici olarak çalıştırılan
hiçbir exe/dll kullanıcının yazabildiği bir klasörde durmamalı. Aksi halde herhangi bir program oraya kendi
dosyasını koyup yönetici yetkisi kazanabilirdi. Bu yüzden motor ve güncellemeler kuruluyken Program Files
altındadır. Aynı sebeple:

- **Yerel kütüphaneler:** Tek dosyalık .NET uygulaması SkiaSharp/HarfBuzz/ANGLE DLL'lerini varsayılan olarak
  kullanıcının yazabildiği `%TEMP%\.net` altına çıkarıp oradan yükler. Klasör yalnızca süreç başlamadan
  `DOTNET_BUNDLE_EXTRACT_BASE_DIR` ortam değişkeniyle değiştirilebildiği için yönetici kopya (`Program.Main`,
  yetki alındıktan hemen sonra) kendini bu değişken `Program Files\EngelsizDPI\runtime`'ı gösterecek şekilde bir
  kez yeniden başlatır (`NativeExtraction`). İlk süreç Avalonia'yı başlatmadığı için %TEMP%'teki DLL'leri hiç
  yüklemez. Yeniden başlatılan kopya `--secure-runtime` argümanını taşır; değişken ulaşmazsa ikinci kez yeniden
  başlatmaz (sonsuz döngü koruması). Değişken alt süreçlere miras kaldığı için güncelleme sonrası başlatılan
  yeni sürüm tekrar yeniden başlatmaz. Eski sürümlerin klasörleri açılış sağlıklı sayıldıktan sonra silinir
  (kullanımdaki klasörün DLL'leri kilitli olduğu için o kalır).
- **ProgramData:** Windows bu klasörün altında bütün kullanıcılara dosya ekleme izni verir. Yönetici süreci oraya
  günlük yazdığı için `AppPaths.SecureDataDir` her açılışta klasörün izinlerini SYSTEM/Yöneticiler tam,
  Kullanıcılar salt okunur olarak sıfırlar ve sahibini Yöneticiler yapar.
- **Bağlantılar ve günlük** Explorer üzerinden normal kullanıcı yetkisiyle açılır (`Shell`).
- **Görev XML'i** `%TEMP%`'e değil kurulum klasörüne yazılır (`AutoStart.CreateTask`). `%TEMP%`'te dursaydı sıradan
  bir program dosyayı `schtasks` okumadan değiştirip kendini yönetici olarak çalışacak göreve yazdırabilirdi.
- **Windows araçları tam yolla çağrılır** (`SystemTools`). Yalnızca ad verilirse Windows önce exe'nin kendi klasörüne
  bakar; ilk kurulumda bu İndirilenler'dir. Kaldırmadaki `cmd` ayrıca `/d` ile (kullanıcının AutoRun komutu
  çalışmasın) ve System32'de başlatılır.
- **Başlatıcı** (`EngelsizDPI.Launcher.exe`): Görev, kullanıcının kayıt defterindeki ortam değişkenleriyle başlar ve
  .NET bazılarında yazan DLL'i (`CORECLR_PROFILER` vb.) `Main`'den önce yükler. Bu yüzden görevler, kurulum sonrası
  açılış ve kurulu kopyanın UAC isteği uygulamayı doğrudan değil, .NET çalışma zamanı kullanmayan bu küçük exe ile
  açar. Başlatıcı ortamı boşaltır, yalnızca bilinen kullanıcı/klasör değişkenlerini geçirir, sistem yollarını
  Windows'tan okur ve `DOTNET_BUNDLE_EXTRACT_BASE_DIR`'i ayarlar (böylece `NativeExtraction` ikinci kez başlatmaz).
  Ana exe'ye gömülüdür (yalnızca yayında), kurulumda ve her açılışta değiştiyse yeniden yazılır. Yoksa ya da
  yazılamadıysa görevler ana exe'yi çalıştırır. `DOTNET_STARTUP_HOOKS` ayrıca kapalıdır (`StartupHookSupport=false`).
  **Kalan sınır:** kurulmamış exe ilk kez açılırken (UAC onayıyla) kullanıcının ortamıyla çalışır.
- **"Windows açılınca başlat" yalnızca kurulu kopyada açılır.** İndirilenler'deki exe göreve yazılsaydı onu
  değiştiren her program yönetici olurdu.
- **Kalan bilinen nokta:** Ayarlar ve paket önbelleği kullanıcıya özel olduğu için `%AppData%\EngelsizDPI`
  altındadır ve yönetici süreci oraya yazar. Kötü niyetli bir program oraya bağlantı koyup yazmayı başka yere
  yönlendirebilir; yazılan içerik (JSON ayarlar) ve dosya adları sabit olduğu için etkisi sınırlıdır. Okunan
  içerik doğrulanır (paket listesi şeması, alan adları).

Güvenlik özeti ve ağ istekleri listesi için kökteki [SECURITY.md](../SECURITY.md) dosyasına bakın.

v1.1.0 bunları `%LocalAppData%` ve `ProgramData\engine` altında tutuyordu; `RefreshInstalledState`
bu eski klasörleri her açılışta silmeyi dener. `WinDivert64.sys` yeniden başlatmaya kadar kilitli kalabildiği
için her klasör ayrı denenir.

**Kurulum** (`Installer.Install`): exe Program Files'a kopyalanır (önceki exe `.old` olarak yeniden
adlandırılır ve geri dönüş için saklanır), kısayollar `WScript.Shell` COM ile oluşturulur, Uninstall kaydı
yazılır, Launch görevi kurulur. Kurulu sürüm indirilen exe'den **yeni** olduğu hâlde kurulum yapılıyorsa (yalnızca
kurulu sürüm bozuk sayıldığında olur), o sürüm atlananlara yazılır.

**Kaldırma** (`Installer.Uninstall`): görevler, kısayollar, kayıt, `ProgramData\EngelsizDPI`,
`%AppData%\EngelsizDPI` silinir. Çalışan exe kendini silemediği için kurulum klasörünü birkaç saniye sonra silen
gizli bir `cmd` bırakılır.

---

## 7. Motor (GoodbyeDpiEngine)

`StartAsync(EngineOptions)` sırası:

1. Çalışan goodbyedpi varsa durdurulur.
2. Gömülü dosyalar (`goodbyedpi.exe`, `WinDivert.dll`, `WinDivert64.sys`) EngineDir'e çıkarılır. Yalnızca
   diskteki kopya farklıysa yazılır; kilitli `.sys` mevcut kopyayla kullanılır.
3. Etkin alan adları `hosts.txt`'ye yazılır.
4. **WinDivertKeepAlive** sürücüyü açar (aşağıya bakın). Açılamazsa goodbyedpi hiç başlatılmaz; Windows hata
   kodu `ErrorHelp.ForDriver` ile kısa bir başlığa ve yapılacaklara çevrilip gösterilir.
5. `goodbyedpi.exe <profil> [--dns-addr ...] --blacklist hosts.txt` alt süreç olarak, penceresiz başlatılır ve
   Job Object'e bağlanır.
6. 1,5 sn beklenir; süreç kapandıysa çıktısındaki son hata satırıyla birlikte hata fırlatılır.
7. **Filtre denetimi** (`WaitForFilterAsync`): GoodbyeDPI'ın paket filtresinin açık olduğu sürücüye sorulur, en fazla 8
   sn beklenir. Açılmadıysa süreç durdurulur, hata kodu öğrenilir ve bağlantı "Bağlanamadı" olur.

**WinDivertKeepAlive, projenin en önemli dersidir.** WinDivert, son handle kapanınca sürücüyü kaldırır ve bu
birkaç saniye sürer. O arada goodbyedpi yeniden başlatılırsa `Error opening filter: 1058` (ya da 1060, 1072)
alır. Hata alan goodbyedpi `die()` içinde **20 saniye bekler** ve bu sırada servis handle'ını tuttuğu için
sürücü "silinmek üzere" durumunda takılı kalır. Otomatik bul ve ayar değişiklikleri goodbyedpi'ı art arda
yeniden başlattığından uygulama bu kısır döngüye düşüyordu ("Açılmadı", ardından "koptu").

Çözüm: uygulama, hiçbir paket yakalamayan (`"false"` filtreli, `SNIFF | RECV_ONLY`) bir WinDivert handle'ını
uygulama ömrü boyunca açık tutar. Sürücü hep yüklü kalır. İlk açılışta geçici hatalar (1058/1060/1072) 15 sn
boyunca yeniden denenir. Yan faydası: goodbyedpi'ın çıktısı pipe'ta tamponlandığı için hata ancak süreç
kapanınca görünür, ama sürücü hatası bu sayede anında öğrenilir.

**Filtre denetimi neden var?** `"false"` filtreli handle Windows'un ağ filtrelerine (WFP) hiçbir şey eklemez; onun
açılması goodbyedpi'ın filtresinin de açılacağını göstermez. Filtresini açamayan goodbyedpi 20 sn daha ayakta
kaldığı için uygulama "çalışıyor" sanıyor, Otomatik bul da suçu yöntemlerde arıyordu. `WinDivertHandles`,
WinDivert'in REFLECT katmanıyla açık handle'ları listeler (WinDivert'in `windivertctl list` aracıyla aynı yöntem).
Değiştirirken dikkat:

- Sürücü "açıldı" olayını filtreyi eklemeden **önce** bildirir; bu yüzden handle iki kez üst üste görülmelidir.
- `-9` yöntemi QUIC için `DROP` bayraklı ayrı bir filtre de açar. Yalnızca **bayraksız** ağ filtresi sayılır.
- Liste alınamazsa ya da bizim kendi handle'ımızı göstermiyorsa sonuç `Unknown`'dır ve bağlantı eskisi gibi sürer.
  Denetimin kendisi bozulursa çalışan kullanıcıların bağlantısı kesilmemeli.
- Süreç erken durdurulunca goodbyedpi kendi hata satırını yazamaz; kod, zararsız bir deneme filtresi açılarak
  öğrenilir (`ProbeFilter`).

**Diğer ayrıntılar:**

- `KillOnCloseJob`: `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`. Uygulama çökerse goodbyedpi arkada kalmaz.
- Çıktı okunmazsa pipe dolup süreç kilitlenir; bu yüzden stdout/stderr asenkron okunur ve `[goodbyedpi]`
  önekiyle günlüğe yazılır.
- `UnexpectedExit`: goodbyedpi uygulama durdurmadan kapanırsa bir kez kendiliğinden yeniden bağlanılır; 10 dakika
  içinde yine kapanırsa "Bağlantı koptu" denir.
- `StartAsync` iptal edilebilir: başlatılmış süreç durdurulur ve `OperationCanceledException` fırlatılır.
- **Çakışmalar** (`DetectConflicts`): eski `GoodbyeDPI` servisi (GoodbyeDPI-Turkey/DNSChanger),
  `DNSChangerApp_Startup` görevi, başka bir `goodbyedpi.exe`. "Düzelt" bunları kaldırır. Sürücüyü biz
  tutuyorsak `sc stop WinDivert` **yapılmaz**, çünkü kullanımdaki sürücüyü durdurmak bağlantıyı koparır.

---

## 8. Bağlantı, test ve durumlar (MainViewModel)

`ConnectCoreAsync(profile)`:

1. `AppSettings.BuildHostList(catalog)` = etkin paketlerin alan adları + özel siteler (tekrarsız). Liste boşsa
   motor durdurulur.
2. Durum `Busy`, etkin satırlar "Deneniyor".
3. Motor başlatılır, ardından `ConnectivityTester.TestPacksAsync` her paketin `test` adresine paralel istek atar.
   Yanıt kodu önemsizdir (403/429 da erişim demektir). Bağlantı sıfırlama, zaman aşımı ya da sertifika hatası
   "kapalı" sayılır. Sonuçlar geldikçe satırlara yazılır ve `Progress` artar (kapının çerçevesi dolar). Her testte yeni `SocketsHttpHandler` kullanılır ki eski bağlantı yeniden kullanılmasın.
4. Hepsi açıksa `On` ("Bağlı"), bazıları kapalıysa `Warning` ("Kısmen açık"; ana düğme "Çözüm bul" olur ve Otomatik bul'u başlatır),
   istisna olursa `Error` ("Bağlanamadı" + açıklama).

**Durumlar:** `Off`, `Busy`, `On`, `Warning`, `Error`, `Paused`. Arayüz renkleri `StateOn`, `StateBusy`… bayraklarıyla
stil sınıfları üzerinden seçilir. `IsConnected` = `On` ya da `Warning`. Motor testler sürerken kapandıysa durum
`Error` olur.

**Eşzamanlılık ve iptal:** Tüm motor işlemleri `_gate` (`SemaphoreSlim(1)`) ile sıraya girer (`RunAsync`). Süren işlem
`_operation` ile iptal edilebilir:

- *Bağlantıyı kes*, *Ara ver* ve *Çıkış* (`StopAsync`) süren işlemi iptal eder, sırada bekleyenleri atlatır
  (`_stopRequests`) ve sırası gelince durdurur. Bir dakikalık Otomatik bul beklenmez.
- Bağlanırken ana düğme *İptal* olur ve durdurur. Otomatik bul iptal edilirse, öncesinde bağlıysa eski yöntemle
  yeniden bağlanılır.
- `SaveAndReconnect()` ayarı kaydeder, 1,5 sn bekler ve o sırada başka değişiklik gelmediyse bir kez yeniden
  bağlanır (`_changeVersion`). Art arda açılan sitelerin her biri motoru yeniden başlatmaz.

**Güvenli DNS sınaması:** Bağlanmadan önce `SecureDns.FindAsync` sunuculara doğrudan (IP ile, DNS'e ihtiyaç duymadan)
gerçek bir A sorgusu gönderir ve yanıt veren ilkini seçer; sonuç 1 dakika önbellekte tutulur. Kullanılan sunucu
çalıştığı sürece değiştirilmez: Yandex düzeldi diye AdGuard bırakılıp bağlantı kesilmez. Hiçbiri yanıt vermiyorsa ve
internet varsa (`IsOnlineAsync`: 1.1.1.1/8.8.8.8:443'e TCP) motor bu bağlantıda **DNS yönlendirmesi olmadan** başlatılır
ve bilgi bandı gösterilir. Yönlendirme açık kalsaydı hiçbir site açılmazdı. İnternet hiç yokken karar verilmez.

**Denetimler** (`TickAsync`, 15 saniyede bir): ekrandaki süreleri yeniler, geçici durdurmanın bitişini izler (saat
karşılaştırmasıyla; süre uykuda da işler) ve bağlıyken 5 dakikada bir, ağ adresi değişince (10 sn oturma payıyla) ve
uykudan uyanınca `HealthCheckAsync`'i çalıştırır. Kullanıcı o anda bir işlem yapıyorsa o tur atlanır.

1. İnternet yoksa hiçbir şey yapılmaz.
2. Başka bir ağa geçildiyse ve orada doğrulanmış başka bir yöntem varsa onunla yeniden bağlanılır.
3. Kullanılan DNS sunucusu 5 sn arayla iki kez yanıt vermediyse ya da yönlendirme kapalıyken bir sunucu düzeldiyse
   yeniden bağlanılır.
4. Yalnızca **daha önce açık olan** paketler yeniden test edilir; kapalı çıkan 5 sn sonra bir kez daha denenir. Yine
   kapalıysa aynı yöntemle yeniden bağlanılır, o da yetmezse Otomatik bul çalışır. Baştan beri açılmayan paketler yok
   sayılır; ölü bir özel site her 5 dakikada motoru yeniden başlatmasın.
5. Hiçbir paket açık değilse hepsi motora dokunmadan yeniden test edilir; geçici bir kesintiden sonra ekran "Siteler
   açılmıyor"da takılı kalmaz.

**Bildirimler** (`Announce`): yalnızca kullanıcı bir şey yapmadan durum bozulunca ve düzelince, her sorun için bir kez.
Pencere öndeyse çıkmaz. Avalonia'da karşılığı olmadığı için `TrayBalloon`, Avalonia'nın tepsi ikonunun kimliğini
reflection ile okur; Avalonia yükseltilince `HelperTests` alan adlarını denetler.

**Ağa göre yöntem:** `NetworkIdentity` Windows'un ağa verdiği GUID'i okur (SSID konum izni istediği için kullanılmaz).
`NetworkMethods` ağ → doğrulanmış yöntem eşlemesidir (en fazla 50). İlk kez görülen ağda son yöntemle bağlanılır ve
açmazsa Otomatik bul çalışır. Kimlik günlüğe, sorun bildirimine ve ayar yedeğine yazılmaz.

**Ağdaki ilk bağlantı** (`ConfirmProfileAsync`): bu ağda doğrulanmış yöntem yokken (ağ okunamıyorsa `ProfileConfirmed`
false iken) kullanıcı bağlandığında (anahtar ya da
açılışta otomatik bağlanma) varsayılan yöntem etkin paketlerin hepsini açmazsa Otomatik bul kendiliğinden bir
kez çalışır. Seçilen yöntem değiştiyse bilgi bandı gösterilir. Sonuç ne olursa olsun yöntem doğrulanmış
sayılır; Otomatik bul her bağlanışta tekrar çalışmaz. İstisnalar: motor hiç başlamadıysa ya da hiçbir site
açılmadı ve internet yoksa karar verilmez (bir sonraki bağlantıda tekrar bakılır). Kullanıcının elle yöntem
seçmesi ve Otomatik bul da yöntemi doğrulanmış sayar. Güncelleyen kullanıcıda önceden doğrulanmış yöntem, ilk
görülen ağın yöntemi sayılır (`AdoptFirstNetwork`).

**Otomatik bul** (karar mantığı `MethodFinder`): Bütün profilleri sırayla dener, en çok paketi açanı seçer, tamamı
açılınca durur. Seçimi kaydeder; döngü tam başarı olmadan bittiyse motoru en iyi profille yeniden başlatır.
Arama sürerken ana ekranda her yöntem küçük bir kapıdır (`Steps`). Denenen her yöntem Ayarlar > Bağlantı'da açılan ve
açılmayan sitelerle listelenir (`Attempts`).

- **Hiçbiri site açmadıysa mevcut yöntem korunur.** Eskiden listenin ilki (Standart) kaydediliyor, internet ya da
  motor sorununda çalışan yöntem kayboluyordu.
- Eşitlikte mevcut yöntem tercih edilir.
- Motor başlatılamazsa (`-1`) arama durur; sorun yöntemde değildir. Mevcut yöntem korunur (henüz denenmemiş olabilir)
  ve `ProfileConfirmed` değişmez.

**Açılışta bağlanma:** `StartupAsync`, "Açılışta otomatik bağlan" açıksa ya da `--connect` verildiyse ağ
bağdaştırıcısının hazır olmasını 30 sn'ye kadar bekleyip bağlanır. Ayar dosyası hiç yoksa (ilk kurulum) site seçme
ekranı gösterilir ve kullanıcı *Bağlan*'a basana kadar bağlanılmaz.

---

## 9. Site paketleri

### packs.json

```json
{
  "revision": 4,
  "packs": [
    { "id": "discord", "name": "Discord", "category": "Sohbet", "default": true,
      "test": "https://discord.com/api/v9/gateway",
      "domains": ["discord.com", "discord.gg", "..."] }
  ]
}
```

- `revision`: Uygulama yalnızca elindekinden **büyük** revizyonu kabul eder. Dosya değişince mutlaka artırılır.
- `test`: https olmalı ve **engelli alan adının kendisine** işaret etmeli; açık bir adres seçilirse test her
  zaman "açık" der.
- `default`: true ise yeni kullanıcılarda açık gelir.
- `pin` (isteğe bağlı, en fazla 10, paketin alan adlarından biri olmalı): UDP DNS ile çözülmeyen adlar. Bağlanınca
  ve her sağlık denetiminde DoH ile (`1.1.1.1`, olmazsa `8.8.8.8`, IP üzerinden) çözülüp hosts dosyasının
  `# >>> EngelsizDPI` … `# <<< EngelsizDPI` bölümüne yazılır; bağlantı kesilince/kaldırılınca bölüm silinir
  (`DnsPins`). Örnek: `tr.rbxcdn.com` (Roblox avatar resimleri) Yandex dahil bütün UDP sunucularında boş dönüyor.
- Doğrulama (`SitePacks.Parse`): en fazla 200 paket, paket başına en fazla 100 alan adı, tekrar eden id yok,
  geçerli DNS adları. Bozuk JSON reddedilir, eldeki liste kullanılmaya devam eder.

### Akış

- Açılışta: `%AppData%` önbelleği ile exe'ye gömülü kopyadan **revizyonu büyük olan** yüklenir.
- Açılıştan 5 sn sonra ve 6 saatte bir: `raw.githubusercontent.com/<repo>/main/packs/packs.json`, olmazsa
  `cdn.jsdelivr.net/gh/<repo>@main/...`. Daha yeniyse önbelleğe yazılır ve `SitePacks.Changed` tetiklenir.
  Bağlıysa ve host listesi değiştiyse yeniden bağlanılır.
- **Yeni site eklemek sürüm gerektirmez:** `packs.json`'ı değiştir, revizyonu artır, `main`'e push et.
  jsDelivr önbelleği birkaç saat gecikebilir.
- Gömülü kopya derleme anında `packs/packs.json`'dan alınır. `Bundled_copy_matches_repo_file` testi
  bunu doğrular.

### Kullanıcı seçimleri (AppSettings)

Yalnızca **varsayılandan farklı** seçim saklanır: `EnabledPacks` (varsayılanı kapalı olup açılanlar) ve
`DisabledPacks` (varsayılanı açık olup kapatılanlar). Böylece uzaktan eklenen yeni bir paket, kullanıcının
seçimlerini bozmadan kendi varsayılanıyla gelir. Katalogdan kaldırılan bir paketin id'si ayarlarda kalsa da
yok sayılır. `DisabledPacks == null`, bu alan eklenmeden önce kaydedilmiş eski ayar dosyası demektir; `Load`
onu eski anlamına göre dönüştürür.

### Arayüzde

- **Ana ekran** en son eklenenler önde olmak üzere üç açık siteyi gösterir (`HomePacks`); hepsi *Bütün siteler* ile açılan
  **Siteler** sayfasındadır. Hepsi anahtarla açılıp kapatılır. Eklenen site ayrıca silinebilir ve *Geri al* ile döner.
- Ekleme formu (`AddSiteForm`) hem *Site ekle* kutusunda hem Siteler sayfasındadır; aynı zamanda arar. Hazır bir sitenin
  adı ya da adresi yazılırsa özel site oluşmaz, hazır paket açılır (`PickSite`). Birden fazla adres yapıştırılabilir (`SiteInput`: boşluk, virgül, satır;
  `https://www.X.com/yol` → `x.com`). Toplu ekleme tek yeniden bağlanma yapar.
- Tek site eklenince ve bağlıysa `SiteScanner` sitenin HTML'indeki mutlak URL'lerden kayıtlı alan adlarını çıkarır (en
  fazla 30), DNS'te çözülen ama HTTPS bağlantısı kurulamayanları önerir. "Herkese öner" GitHub'da doldurulmuş form açar.

---

## 10. Güncelleme

`UpdateService` + `UpdateViewModel`.

1. **Denetim:** `GET api.github.com/repos/<repo>/releases/latest` (20 sn zaman aşımı). Etiket `vX.Y.Z` mevcut sürümden büyükse ve
   `EngelsizDPI.exe` varlığı ile SHA-256 (GitHub'ın `digest` alanı ya da `EngelsizDPI.exe.sha256` dosyası)
   bulunuyorsa güncelleme var demektir. Doğrulanamayan dosya asla kurulmaz.
   **Yedek yol:** API hata verirse (kimliksiz istek sınırı IP başına saatte 60; aynı IP'yi paylaşan çok
   kullanıcıda dolabilir) `github.com/<repo>/releases/latest` adresinin `.../releases/tag/vX.Y.Z` yönlendirmesinden
   sürüm okunur. İndirme ve `.sha256` adresleri `releases/download/<etiket>/` kalıbından üretilir
   (`ParseLatestRedirect`). Bu yolda GitHub'ın `digest` alanı olmadığı için `.sha256` dosyası şarttır; CI her
   sürümde yükler.
2. **Ne zaman:** Açılıştan 15 sn sonra ve 6 saatte bir arka planda; ayrıca Ayarlar > Genel'deki
   *Denetle* düğmesiyle elle.
3. **Kullanıcıya sorma kuralı:**
   - Elle denetim **asla indirmez**. "vX mevcut" bandı çıkar: *Şimdi yükle* / *Sonra* / *Neler yeni?*.
     "Sonra" denirse tepsi menüsünde "vX güncellemesini yükle" kalır.
   - Arka plan denetimi: "Güncellemeleri indir" açıksa sessizce indirir ve "kurulmaya hazır" der. Kurulum bir
     sonraki açılışta ya da kullanıcı "Şimdi kur" deyince yapılır. Kapalıysa yalnızca haber verir.
   - Uygulama hiçbir zaman kullanıcı bir şey yapmadan çalışırken yeniden başlamaz (Discord görüşmesi kopmasın).
4. **İndirme:** `updates\EngelsizDPI-X.Y.Z.exe.part`'a akış hâlinde yazılır, hash doğrulanır.
   **Sürüm koruması:** indirilen exe'nin FileVersion'ı mevcut sürümden büyük değilse reddedilir. Etiket
   yükseltilip `<Version>` unutulursa sonsuz güncelleme döngüsü olmasın diye.
5. **Uygulama:** Motor durdurulur, çalışan exe `.old` olarak yeniden adlandırılır (Windows çalışan exe'nin
   silinmesine değil yeniden adlandırılmasına izin verir), yeni exe kopyalanır, `--updated` (+ bağlıysa
   `--connect`, pencere gizliyse `--tray`) ile başlatılır, eski süreç kapanır. Kopyalama başarısız olursa eski
   exe geri konur. `.old` ve eski indirmeler `CleanupAsync` ile silinir.
6. **Atlanan sürüm:** `StartupHealth`'in bozuk saydığı sürüm (`skipped-version`) denetimde ve bekleyen
   güncellemelerde yok sayılır. Ondan daha yeni bir sürüm çıkınca normal güncellenir.
7. `CanSelfUpdate` yalnızca **tek dosyalık yayınlanmış** exe'de doğrudur (`Assembly.Location` boş).
   `dotnet run` ile çalışırken bin klasörüne yazılmaz. `CanCheck` için `Repo` gerekir; derlemede
   `GitHubRepo` MSBuild özelliğinden `AssemblyMetadata` olarak gömülür (varsayılan `Claymore222/EngelsizDPI`,
   CI'da `$GITHUB_REPOSITORY`).

### 10.1 Bozuk sürümden kurtulma (StartupHealth)

Yayınlanan bir sürüm açılışta çöküyorsa kendini güncelleyemez. Bu yüzden kurulu kopya her açılışta
`Program Files\EngelsizDPI\startup-state` dosyasına `sürüm deneme-sayısı` yazar. Uygulama 10 sn sorunsuz
çalışınca ya da düzgün kapanınca (tepsiden Çıkış, güncelleme için yeniden başlatma) dosya silinir. Dosyadaki
sayı, üst üste sağlıklı bitmeyen açılışları gösterir.

- **Otomatik geri dönüş:** Sayı 2'ye ulaşmışsa (üçüncü açılış denemesinde) ve güncellemeden kalan
  `EngelsizDPI.exe.old` daha eski bir sürümse, `.old` exe'nin yerine konur. Bozuk sürüm atlananlara yazılır ve
  önceki sürüm başlatılır. `.old`, bu yüzden açılış sağlıklı sayılana kadar silinmez (`CleanupAsync`
  güncelleme denetimleri başlarken, yani sağlıklı açılıştan sonra çalışır).
- **Elle kurtulma:** Kullanıcı Releases'ten **eski** bir exe indirip açarsa, kurulu sürüm bozuk sayıldığı için
  `Installer.Decide` `InstallAndLaunch` der ve eski sürüm onun üzerine kurulur. Normalde eski exe kurulu
  (yeni) kopyayı açar.
- **Sınır:** Uygulama `Program.Main`'in bu noktasına gelmeden çöküyorsa (eksik çalışma zamanı, statik
  başlatma hatası) sayaç artmaz; o durumda tek çare daha yüksek numaralı bir düzeltme yayınlamaktır.

---

## 11. Arayüz

- **Tek pencere** (`MainWindow`), 420 birim genişlik; yalnızca yüksekliği değiştirilebilir. Başlık çubuğu bizimdir
  (`ExtendClientAreaToDecorationsHint`; sürüklenen alan `ElementRole="TitleBar"`, düğmeler `User`). Kapatma düğmesi pencereyi gizler (`AllowClose` false); çıkış
  tepsi menüsünden yapılır (`ShutdownMode.OnExplicitShutdown`). Windows kapanırken pencere kapanışı engellemez.
- **Ana ekran hep görünür:** kapı sahnesi, durum, ana düğme, bantlar (hata, çakışma, bilgi, güncelleme) ve siteler.
  *Ayarlar* ya da *Bütün siteler* pencereyi 940'a genişletir ve sağda **yan paneli** açar (`PanelPage`: Siteler, Genel,
  Bağlantı, Yedekleme, Yardım). Aynı düğme ya da Esc kapatır; geri düğmesi yoktur. Ekranın sağında yer yoksa pencere sola
  kayar ve kapanınca yerine döner. Sütun genişlikleri sabittir ki genişlerken ana ekran titremesin.
- **Kapı sahnesi** (`Views/DoorScene.cs`): durum göstergesi. Kapalı = kapı kapalı; bağlanıyor = aralanır, siteler denendikçe
  çerçeve dolar; bağlı = kanatlar açılır, güneş doğar; kısmen açık = yarım açık; hata = kapanıp kısaca sallanır. Kare
  yalnızca hareket varken çizilir (bağlanırken saniyede ~30); pencere gizliyken ve durum otururken işlemci harcanmaz.
  Windows'ta "Animasyon efektleri" kapalıysa animasyon oynatılmaz (`Motion`).
- **Hatalar** (`ErrorHelp`): ekranda tek cümle; adımlar ve hata kodu "Ne yapmalıyım?" ile açılır.
- **Sorunu bul** (`Diagnosis`): internet, DNS, motor, çakışan program ve siteleri ölçer, hiçbir şeyi değiştirmez.
- **Ayar yedeği** (`SettingsBackup`): geri yüklenen dosya doğrulanır; geçersizse mevcut ayarlar değişmez. Yöntem başka
  bir hattan gelmiş olabileceği için ilk bağlantıda yeniden doğrulanır.
- **Sorun bildir** (`ProblemReport`): GitHub'da `sorun-bildirimi.yml` formunu açar; "Durum bilgisi" alanı
  önceden doldurulur. İçerik: uygulama ve Windows sürümü, durum, yöntem, güvenli DNS durumu, hazır paketlerin
  test sonuçları, son GoodbyeDPI çıktısı ve çakışma. Form herkese açık olduğu için kullanıcının eklediği sitelerin
  **adları değil sayısı** yazılır ve yollardaki Windows kullanıcı adı silinir. Günlük dosyası otomatik eklenmez;
  form, kullanıcının isterse sürükleyip bırakabileceğini (ve içinde site adları olduğunu) söyler. Kullanıcı
  göndermeden önce her şeyi görür.
- **Logo** (`Views/LogoMark.cs`): mürdüm karo, kırık beyaz zemin çizgisi, kapı. Karo ve zemin hep aynıdır, durum
  **yalnızca kapının renginden** okunur (bağlı turuncu, bağlanıyor sarı, kısmen açık/hata kırmızı, kapalı gri; `Logo*Brush`).
- **İkonlar aynı çizimden üretilir:** ekran görüntüsü aracı `ikon-*.png` ve `logo.png` kaydeder; `Assets/app.ico`
  (16–256 px) ve `docs/images/logo.png` bunlardan yapılır. Logo değişirse ikisi de yenilenmeli.
- **Tepsi:** logo, kapının rengi durumu gösterir. Menü: Göster, Bağlan/Bağlantıyı kes, Ara ver, Şimdi test et,
  Yöntem (+ Otomatik bul), güncelleme (varsa), Çıkış.
- **Tema:** `App.axaml` → `ThemeDictionaries` (Dark/Light). Pencerede sabit renk yoktur; her şey
  `DynamicResource` ile gelir. Sistem / Açık / Koyu seçimi `AppTheme.Apply`.

| Anahtar | Koyu | Açık |
|---|---|---|
| Zemin `BgBrush` | `#1D1220` | `#FFF7F0` |
| Kart `CardBrush` | `#2D1D31` | `#FFFFFF` |
| Vurgu / bağlı `AccentBrush` | `#FF9D6C` | `#C24A22` |
| Bağlanıyor `BusyBrush` | `#F3C98B` | `#A8690F` |
| Hata `ErrorBrush` | `#FF7D8A` | `#B3264A` |
| Pasif metin `MutedBrush` | `#C4ABBA` | `#7A5F6D` |

Sahnenin renkleri `Scene*` anahtarlarındadır; `On` ile bitenler bağlıyken kullanılır.

**Tasarım kuralları:** Palet "Gün batımı". Vurgu ana düğmede, *Site ekle*'de, açık anahtarlarda, seçili sayfada ve "Açık"
yazısında; bir ekranda tek dolu vurgu düğmesi olur. Köşeler yuvarlak, düğmeler hap biçiminde. Vurgulu düğme sınıfı
`primary`'dir; `accent` adına Fluent teması kendi rengini verir. Yeşil yok (proje sahibi "yapay/AI duruyor" buluyor), neon
ve parıltı yok. Alttan açılan pencere, geri düğmesi gibi telefon kalıpları yok. Tüm metinler Türkçe.

- **Linkler** `Shell.OpenUrl` ile `explorer.exe` üzerinden açılır. Uygulama yönetici olduğu için doğrudan
  başlatılan tarayıcı da yönetici olurdu. Günlük Notepad ile açılır.
- **Ekran görüntüsü aracı** (`tools/Screenshot`): Avalonia Headless ile pencereyi farklı durumlarda, iki
  temada da, ve tepsi ikonlarını PNG olarak kaydeder. Motor
  çalıştırılmaz, yönetici gerekmez. Arayüz değişikliğinden sonra mutlaka çalıştırıp bakın. İkinci değer `koyu` ya da `acik`
  verilirse yalnızca o tema çekilir. Başlık çubuğu ve genişleme burada görünmez; gerçek pencerede denenmeli.
- **README görselleri** (`docs/images/ekran-*.png`) aynı araçtaki `readme-*` görüntüleridir; sürüm
  yazısı için araç `-p:Version=X.Y.Z` ile çalıştırılır. Arayüz belirgin değişirse yenilenmeli.

---

## 12. Ayarlar (`settings.json`)

| Alan | Varsayılan | Anlam |
|---|---|---|
| `ProfileId` | `standard` | Seçili yöntem |
| `ProfileConfirmed` | false | Yöntem bu bilgisayarda doğrulandı mı (ilk bağlantıda Otomatik bul için) |
| `EnabledPacks` / `DisabledPacks` | `[]` | Varsayılandan farklı paket seçimleri |
| `CustomDomains` | `[]` | Kullanıcının eklediği alan adları |
| `NetworkMethods` | `{}` | Ağ kimliği → o ağda doğrulanmış yöntem (en fazla 50) |
| `RememberNetworks` | true | Her ağ için ayrı yöntem |
| `Notifications` | true | Bağlantı kopunca/düzelince Windows bildirimi |
| `DisabledCustomDomains` | `[]` | Eklenmiş ama kapatılmış siteler (`CustomDomains`'te de dururlar) |
| `DnsRedirect` | true | Güvenli DNS (Yandex:1253, yedek AdGuard:5353) |
| `AllSites` | false | Filtresiz mod: `--blacklist` verilmez, yöntem tüm bağlantılara uygulanır |
| `ConnectOnLaunch` | true | Açılışta bağlan |
| `AutoUpdate` | true | Arka planda indir, sonraki açılışta kur |
| `Theme` | `system` | `system` / `light` / `dark` |

"Windows açılınca başlat" ayarda değil, `EngelsizDPI\Autostart-<SID>` görevinin varlığında tutulur. Dosya önce `.tmp`'ye
yazılıp yerine konur, yarım kalmaz. Bozuk dosya `settings.json.bozuk` olarak saklanır ve varsayılanlarla açılır.

---

## 13. Yayın süreci

1. Değişiklik `main`'e commit edilir (testler geçmeli).
2. `vX.Y.Z` etiketi gönderilir (öncekinden büyük olmalı).
3. `release.yml`: test → `dotnet publish -c Release -r win-x64 -p:Version=X.Y.Z -p:GitHubRepo=<repo>` →
   `EngelsizDPI.exe.sha256` → GitHub Release (`EngelsizDPI.exe` + `.sha256`, otomatik sürüm notları).
4. Kullanıcılardaki uygulamalar en geç 6 saat içinde görür.

`csproj`'daki `<Version>1.0.0</Version>` yalnızca yerel derleme için bir yer tutucudur; gerçek sürüm etiketten
gelir. Release taslak (draft) ya da ön sürüm (pre-release) olmamalı; `/releases/latest` onları görmez.
Yalnızca `packs.json` değişikliği için sürüm gerekmez.

---

## 14. Geliştirme

```bash
dotnet build src/EngelsizDPI
dotnet test --project tests/EngelsizDPI.Tests                 # MTP: --project şart
dotnet run --project tools/Screenshot -- <klasör>             # arayüz PNG'leri, yönetici gerekmez
dotnet run --project src/EngelsizDPI                          # UAC ister, motoru gerçekten çalıştırır
dotnet publish src/EngelsizDPI -c Release -r win-x64 -o publish   # tek dosya exe
```

- Tek dosya/self-contained ayarları yalnızca `-r` verilince uygulanır. Aksi hâlde test projesi uygulama
  projesine başvuramaz (NETSDK1151).
- Yayın derlemesi önce başlatıcıyı Native AOT ile derler; Visual Studio'nun "C++ ile masaüstü geliştirme" bileşeni
  gerekir. Geliştirme derlemesinde başlatıcı yoktur, uygulama onsuz da çalışır.
- Proje klasörü taşınamıyor ya da yeniden adlandırılamıyorsa `dotnet build-server shutdown` çalıştırın.
- **Test kapsamı:** kurulum kararı (`Installer.Decide`, bozuk kurulu sürüm dahil), açılış sağlığı sayacı ve
  atlanan sürüm (`StartupHealth`), DNS sorgu paketi ve yanıt doğrulama, yerel sahte sunucuyla DNS sınaması
  (`SecureDns`), sürüm yönlendirmesi ayrıştırma (`ParseLatestRedirect`), sürüm ayrıştırma, release ayrıştırma, checksum, exe
  değiştirme (açıkken dahil), paket ayrıştırma ve doğrulama, paket seçimi saklama, host listesi, tarayıcı
  alan adı çıkarma, `IsCovered`, `SiteInput`, Otomatik bul kararı (`MethodFinder`), filtre denetiminin kararı ve
  WinDivert kaydının okunması (`WinDivertHandles`), araç yolları ve kaldırma komutu; bağlanma akışı motor ve ağ
  taklitleriyle (`ConnectionTests`: iptal, durdurma, yedek DNS, kendini onarma, bildirim, ağa göre yöntem), site listesi,
  hata açıklamaları, ayar yedeği. Gerçek motor, görevler, kurulum ve başlatıcı için otomatik test **yoktur**; elle denenir.
- Bağlantıyı yönetici olmadan ölçmek için `ConnectivityTester.CanReachAsync`'i çağıran küçük bir konsol
  programı ya da `curl -sv https://alanadi/` yeterlidir.
