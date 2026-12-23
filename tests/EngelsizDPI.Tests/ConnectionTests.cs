using EngelsizDPI.Core;
using EngelsizDPI.ViewModels;

namespace EngelsizDPI.Tests;

/// <summary>Bağlanma, iptal, durdurma ve kendini onarma; motor ve ağ taklitleriyle.</summary>
public sealed class ConnectionTests
{
    private readonly FakeEngine _engine = new();
    private readonly FakeServices _net = new();
    private readonly AppSettings _settings = new() { DisabledPacks = [], ProfileConfirmed = true };
    private readonly List<string> _notifications = [];

    private MainViewModel Create()
    {
        var vm = new MainViewModel(_engine, _settings, _net, action => action());
        vm.NotificationRequested += (title, _) => _notifications.Add(title);
        return vm;
    }

    private async Task<MainViewModel> CreateConnected()
    {
        var vm = Create();
        await vm.ConnectAsync();
        Assert.Equal(ConnectionState.On, vm.State);
        return vm;
    }

    [Fact]
    public async Task Connect_starts_engine_and_shows_open_sites()
    {
        var vm = await CreateConnected();
        Assert.Equal("Yandex", Assert.Single(_engine.Starts).Dns!.Name);
        Assert.All(vm.VisiblePacks, p => Assert.True(p.IsOpen));
        Assert.False(vm.IsBusy);
        Assert.Equal("Bağlantıyı kes", vm.ToggleLabel);
    }

    [Fact]
    public async Task Backup_dns_is_used_when_first_one_is_down()
    {
        _net.WorkingDns.RemoveAll(s => s.Name == "Yandex");
        var vm = await CreateConnected();
        Assert.Equal("AdGuard", _engine.Starts[0].Dns!.Name);

        // Asıl sunucu düzelse de çalışan yedek bırakılmaz; bağlantı boşuna kesilmez.
        _net.WorkingDns.AddRange(SecureDns.Servers);
        await vm.HealthCheckAsync("test");
        Assert.Single(_engine.Starts);
    }

    [Fact]
    public async Task Normal_dns_is_used_when_every_server_is_down()
    {
        _net.WorkingDns.Clear();
        var vm = await CreateConnected();
        Assert.Null(_engine.Starts[0].Dns);
        Assert.True(vm.HasNotice);

        _net.WorkingDns.AddRange(SecureDns.Servers);
        await vm.HealthCheckAsync("test");
        Assert.NotNull(_engine.Starts[^1].Dns);
        Assert.False(vm.HasNotice);
    }

    [Fact]
    public async Task Connecting_can_be_cancelled()
    {
        _net.HoldTests = new();
        var vm = Create();
        var connecting = vm.ConnectAsync();
        Assert.Equal("İptal", vm.ToggleLabel);

        await vm.ToggleCommand.ExecuteAsync(null);
        await connecting;
        Assert.Equal(ConnectionState.Off, vm.State);
        Assert.False(_engine.IsRunning);
        Assert.False(vm.IsBusy);
        Assert.False(vm.HasHelp); // İptal hata gibi gösterilmez.
        Assert.All(vm.Packs, p => Assert.Equal(PackStatus.None, p.Status));
    }

    [Fact]
    public async Task Exit_does_not_wait_for_a_running_search()
    {
        var vm = await CreateConnected();
        _net.HoldTests = new();
        var search = vm.AutoFindCommand.ExecuteAsync(null);
        await vm.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await search;
        Assert.Equal(ConnectionState.Off, vm.State);
        Assert.False(_engine.IsRunning);
    }

    [Fact]
    public async Task Cancelling_search_restores_the_previous_connection()
    {
        var vm = await CreateConnected();
        var before = vm.SelectedProfile;
        _net.Result = _ => SiteResult.Reset;
        _net.OnTest = () => { if (_engine.Starts.Count == 3) _net.HoldTests = new(); };

        var search = vm.AutoFindCommand.ExecuteAsync(null);
        Assert.True(vm.IsSearching);
        (_net.OnTest, _net.HoldTests, _net.Result) = (null, null, _ => SiteResult.Open);
        await vm.ToggleCommand.ExecuteAsync(null);
        await search;

        Assert.Equal(ConnectionState.On, vm.State);
        Assert.Equal(before, vm.SelectedProfile);
        Assert.Equal(before, _engine.Starts[^1].Profile);
        Assert.Equal(before.Id, _settings.ProfileId);
        Assert.False(vm.IsSearching);
    }

    [Fact]
    public async Task Search_lists_every_tried_method_and_marks_the_chosen_one()
    {
        var vm = await CreateConnected();
        _net.Result = _ => _engine.Starts[^1].Profile == vm.Profiles[2] ? SiteResult.Open : SiteResult.Reset;
        await vm.AutoFindCommand.ExecuteAsync(null);

        Assert.Equal(3, vm.Attempts.Count);
        Assert.Equal(vm.Profiles[2].Id, Assert.Single(vm.Attempts, a => a.Chosen).Id);
        Assert.StartsWith("Açılmadı: ", vm.Attempts[0].Sites);
        Assert.Equal(vm.Profiles[2], vm.SelectedProfile);
    }

    [Fact]
    public async Task Engine_error_shows_help()
    {
        _engine.StartError = ErrorHelp.ForDriver(1275);
        var vm = Create();
        await vm.ConnectAsync();
        Assert.Equal(ConnectionState.Error, vm.State);
        Assert.Contains("1275", vm.Help!.Detail);
        Assert.NotEmpty(vm.Help.Steps);
        Assert.Equal("Tekrar dene", vm.ToggleLabel);
        Assert.Empty(_notifications); // Kullanıcı ekranda gördü.
    }

    [Fact]
    public async Task Engine_that_dies_during_tests_is_not_reported_as_connected()
    {
        _net.OnTest = _engine.Die;
        var vm = Create();
        await vm.ConnectAsync();
        Assert.Equal(ConnectionState.Error, vm.State);
    }

    [Fact]
    public async Task Crash_is_recovered_once_then_reported()
    {
        var vm = await CreateConnected();
        _engine.Crash();
        Assert.Equal(ConnectionState.On, vm.State);
        Assert.Equal(2, _engine.Starts.Count);
        Assert.Empty(_notifications);

        _engine.Crash();
        Assert.Equal(ConnectionState.Error, vm.State);
        Assert.Equal(2, _engine.Starts.Count);
        Assert.Equal(["Bağlantı koptu"], _notifications);
    }

    [Fact]
    public async Task Crash_long_after_the_last_one_is_recovered_again()
    {
        var vm = await CreateConnected();
        _engine.Crash();
        _net.UtcNow += TimeSpan.FromMinutes(11);
        _engine.Crash();
        Assert.Equal(ConnectionState.On, vm.State);
        Assert.Equal(3, _engine.Starts.Count);
    }

    [Fact]
    public async Task One_failed_test_does_not_restart_the_engine()
    {
        var vm = await CreateConnected();
        var failOnce = true;
        _net.Result = _ => failOnce ? SiteResult.Timeout : SiteResult.Open;
        _net.OnTest = () => failOnce = _net.Tests < 3; // 1: bağlanma, 2: ilk denetim, 3: yeniden deneme
        await vm.HealthCheckAsync("test");
        Assert.Single(_engine.Starts);
        Assert.Contains(TimeSpan.FromSeconds(5), _net.Delays);
        Assert.Equal(ConnectionState.On, vm.State);
    }

    [Fact]
    public async Task Lost_sites_are_reported_once_and_recovery_too()
    {
        var vm = await CreateConnected();
        _net.Result = _ => SiteResult.Reset;
        await vm.HealthCheckAsync("test");
        Assert.Equal(ConnectionState.Warning, vm.State);
        await vm.HealthCheckAsync("test");
        Assert.Equal(["Siteler açılmıyor"], _notifications);

        _net.Result = _ => SiteResult.Open;
        await vm.HealthCheckAsync("test");
        Assert.Equal(ConnectionState.On, vm.State);
        Assert.Equal(["Siteler açılmıyor", "Bağlantı düzeldi"], _notifications);
    }

    [Fact]
    public async Task Notifications_can_be_turned_off()
    {
        var vm = await CreateConnected();
        vm.Notifications = false;
        _net.Result = _ => SiteResult.Reset;
        await vm.HealthCheckAsync("test");
        Assert.Empty(_notifications);
    }

    [Fact]
    public async Task Nothing_changes_while_offline()
    {
        var vm = await CreateConnected();
        (_net.Online, _net.Result) = (false, _ => SiteResult.Failed);
        await vm.HealthCheckAsync("test");
        Assert.Single(_engine.Starts);
        Assert.Equal(ConnectionState.On, vm.State);
    }

    [Fact]
    public async Task Pause_stops_and_resumes_on_time()
    {
        var vm = await CreateConnected();
        await vm.PauseCommand.ExecuteAsync("15");
        Assert.Equal(ConnectionState.Paused, vm.State);
        Assert.False(_engine.IsRunning);
        Assert.Equal("15 dakika sonra kendiliğinden açılacak", vm.StatusDetail);

        _net.UtcNow += TimeSpan.FromMinutes(14);
        await vm.TickAsync();
        Assert.Equal(ConnectionState.Paused, vm.State);
        Assert.Equal("1 dakika sonra kendiliğinden açılacak", vm.StatusDetail);

        _net.UtcNow += TimeSpan.FromMinutes(1);
        await vm.TickAsync();
        Assert.Equal(ConnectionState.On, vm.State);
    }

    [Fact]
    public async Task Pause_without_end_waits_for_the_user_even_if_settings_change()
    {
        var vm = await CreateConnected();
        await vm.PauseCommand.ExecuteAsync("0");
        _net.UtcNow += TimeSpan.FromDays(3);
        await vm.TickAsync();
        vm.DnsRedirect = false;
        vm.Packs[0].Enabled = false;
        Assert.Equal(ConnectionState.Paused, vm.State);
        Assert.Single(_engine.Starts);
    }

    [Fact]
    public async Task Each_network_keeps_its_own_method()
    {
        _net.Network = "ev";
        var vm = await CreateConnected();
        var home = vm.SelectedProfile;
        Assert.Equal(home.Id, _settings.NetworkMethods["ev"]); // Eski sürümde doğrulanmış yöntem ilk ağa sayılır.

        // Telefon interneti: evdeki yöntem çalışmıyor, Otomatik bul başkasını buluyor.
        _net.Network = "telefon";
        _net.Result = _ => _engine.Starts[^1].Profile == vm.Profiles[1] ? SiteResult.Open : SiteResult.Reset;
        await vm.DisconnectAsync();
        await vm.ConnectAsync();
        Assert.Equal(vm.Profiles[1], vm.SelectedProfile);

        // Eve dönünce arama yapılmadan evdeki yönteme geçilir.
        (_net.Network, _net.Result) = ("ev", _ => SiteResult.Open);
        var starts = _engine.Starts.Count;
        await vm.HealthCheckAsync("ağ değişti");
        Assert.Equal(home, vm.SelectedProfile);
        Assert.Equal(starts + 1, _engine.Starts.Count);
        Assert.Equal(vm.Profiles[1].Id, _settings.NetworkMethods["telefon"]);
    }

    [Fact]
    public async Task Last_test_and_open_time_are_shown()
    {
        var vm = await CreateConnected();
        for (var i = 0; i < 12; i++) // 3 dakika, uygulamadaki gibi 15 saniyelik adımlarla
        {
            _net.UtcNow += TimeSpan.FromSeconds(15);
            await vm.TickAsync();
        }
        Assert.Equal("Son test: 3 dakika önce", vm.LastTestText);
        Assert.Equal("3 dakikadır açık", vm.StatusDetail);

        await vm.TestAllCommand.ExecuteAsync(null);
        Assert.Equal("Son test: az önce", vm.LastTestText);
        Assert.Single(_engine.Starts); // Test motora dokunmaz.
    }

    [Fact]
    public async Task Diagnosis_changes_nothing()
    {
        var vm = Create();
        _net.Result = _ => SiteResult.Reset;
        await vm.DiagnoseCommand.ExecuteAsync(null);
        Assert.True(vm.HasDiagnosis);
        Assert.False(vm.IsDiagnosing);
        Assert.Equal(ConnectionState.Off, vm.State);
        Assert.Empty(_engine.Starts);
    }

    [Fact]
    public async Task First_run_waits_for_the_user_to_pick_sites()
    {
        var vm = Create();
        vm.IsOnboarding = true;
        vm.CatalogPacks.First(p => !p.Enabled).Enabled = true;
        Assert.Empty(_engine.Starts);
        await vm.FinishOnboardingCommand.ExecuteAsync(null);
        Assert.False(vm.IsOnboarding);
        Assert.Single(_engine.Starts);
        Assert.Equal(3, vm.VisiblePacks.Count);
    }

    [Fact]
    public async Task Method_picked_while_disconnected_is_kept()
    {
        _net.Network = "ev";
        _settings.NetworkMethods["ev"] = Profiles.All[0].Id;
        var vm = Create();
        vm.SelectedProfile = vm.Profiles[1];
        await vm.ConnectAsync();
        Assert.Equal(vm.Profiles[1], vm.SelectedProfile);
        Assert.Equal(vm.Profiles[1], Assert.Single(_engine.Starts).Profile);
        Assert.Equal(vm.Profiles[1].Id, _settings.NetworkMethods["ev"]);
    }

    [Fact]
    public async Task Search_started_while_disconnected_is_remembered_for_the_network()
    {
        _net.Network = "ev";
        _settings.NetworkMethods["ev"] = Profiles.All[0].Id;
        var vm = Create();
        _net.Result = _ => _engine.Starts[^1].Profile == vm.Profiles[2] ? SiteResult.Open : SiteResult.Reset;
        await vm.AutoFindCommand.ExecuteAsync(null);
        var starts = _engine.Starts.Count;
        await vm.HealthCheckAsync("test");
        Assert.Equal(vm.Profiles[2], vm.SelectedProfile);
        Assert.Equal(starts, _engine.Starts.Count);
    }

    [Fact]
    public async Task List_refresh_during_tests_does_not_lose_results()
    {
        _net.HoldTests = new();
        var vm = Create();
        var connecting = vm.ConnectAsync();
        vm.RebuildPacks(); // Arka planda yeni site listesi geldi.
        Assert.All(vm.VisiblePacks, p => Assert.True(p.IsTesting));
        _net.HoldTests.SetResult();
        await connecting;
        Assert.Equal(ConnectionState.On, vm.State);
        Assert.All(vm.VisiblePacks, p => Assert.True(p.IsOpen));
    }

    [Fact]
    public async Task Site_added_while_connecting_is_applied()
    {
        _net.HoldTests = new();
        var vm = Create();
        var connecting = vm.ConnectAsync();
        vm.SiteQuery = "ornek1.com ornek2.com";
        var adding = vm.AddSitesCommand.ExecuteAsync(null);
        _net.HoldTests.SetResult();
        await Task.WhenAll(connecting, adding);
        Assert.Contains("ornek1.com", _engine.Starts[^1].Hosts);
        Assert.Equal(ConnectionState.On, vm.State);
    }

    [Fact]
    public async Task Changes_made_by_the_user_are_not_notified()
    {
        var vm = await CreateConnected();
        _net.Result = p => p.Id.StartsWith("custom:") ? SiteResult.Timeout : SiteResult.Open;
        vm.SiteQuery = "ornek1.com ornek2.com";
        await vm.AddSitesCommand.ExecuteAsync(null);
        Assert.Equal(ConnectionState.Warning, vm.State);
        await vm.HealthCheckAsync("test");

        foreach (var site in vm.Packs.Where(p => p.IsCustom).ToList()) vm.RemoveSiteCommand.Execute(site);
        Assert.Equal(ConnectionState.On, vm.State);
        await vm.HealthCheckAsync("test");
        Assert.Empty(_notifications);
    }

    [Fact]
    public async Task Main_button_offers_a_solution_and_search_can_be_cancelled()
    {
        _net.Result = p => p.Id == "roblox" ? SiteResult.Reset : SiteResult.Open;
        var vm = Create();
        await vm.ConnectAsync();
        Assert.Equal(ConnectionState.Warning, vm.State);
        Assert.True(vm.SomeOpen);
        Assert.Equal("Çözüm bul", vm.MainLabel);
        Assert.Equal("Bağlantıyı kes", vm.ToggleLabel); // Tepsi menüsü ve ikinci düğme.

        _net.HoldTests = new();
        var searching = vm.MainCommand.ExecuteAsync(null);
        Assert.True(vm.IsSearching);
        Assert.Equal("Çözüm aranıyor", vm.StatusText);
        Assert.True(vm.Steps[0].Trying);
        Assert.True(vm.MainCommand.CanExecute(null)); // Aynı düğme artık "İptal".
        Assert.Equal("İptal", vm.MainLabel);

        var cancelling = vm.MainCommand.ExecuteAsync(null);
        _net.HoldTests.TrySetResult();
        await Task.WhenAll(searching, cancelling);
        Assert.False(vm.IsSearching);
        Assert.Equal(ConnectionState.Warning, vm.State); // Önceki bağlantı geri gelir.
    }

    [Fact]
    public async Task Progress_grows_while_sites_are_tested()
    {
        var vm = Create();
        List<double> seen = [];
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Progress)) seen.Add(vm.Progress); };
        await vm.ConnectAsync();
        var busy = seen.Where(p => p > 0).ToList();
        Assert.Equal(busy.Order(), busy);
        Assert.Equal(1, busy[^1], 3);
    }

    [Fact]
    public async Task Impatient_clicks_start_a_single_search()
    {
        _net.Result = p => p.Id == "roblox" ? SiteResult.Reset : SiteResult.Open;
        var vm = Create();
        await vm.ConnectAsync();
        var before = _engine.Starts.Count;

        _net.HoldTests = new();
        var testing = vm.TestAllCommand.ExecuteAsync(null); // Sırayı tutar; arama beklemek zorunda.
        var first = vm.MainCommand.ExecuteAsync(null);
        var second = vm.MainCommand.ExecuteAsync(null);
        _net.HoldTests.SetResult();
        await Task.WhenAll(testing, first, second);
        // Tek arama: her yöntem bir kez, en iyisi son değilse bir de onunla yeniden bağlanma.
        Assert.InRange(_engine.Starts.Count - before, Profiles.All.Count, Profiles.All.Count + 1);
    }
}
