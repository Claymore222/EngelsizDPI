using System.Net.Sockets;
using System.Reflection;
using System.Security.Authentication;
using EngelsizDPI.Core;

namespace EngelsizDPI.Tests;

public sealed class HelperTests
{
    [Theory]
    [InlineData(0, null)]
    [InlineData(5, "5 dakika")]
    [InlineData(60, "1 saat")]
    [InlineData(134, "2 saat 14 dakika")]
    [InlineData(60 * 24 * 3 + 120, "3 gün 2 saat")]
    public void Duration_is_readable(int minutes, string? expected) =>
        Assert.Equal(expected, TimeText.Duration(TimeSpan.FromMinutes(minutes)));

    [Theory]
    [InlineData(0, "Az önce bağlandı")]
    [InlineData(5, "5 dakikadır açık")]
    [InlineData(60, "1 saattir açık")]
    [InlineData(60 * 24, "1 gündür açık")]
    public void Open_time_uses_correct_suffix(int minutes, string expected) =>
        Assert.Equal(expected, TimeText.OpenFor(TimeSpan.FromMinutes(minutes)));

    [Fact]
    public void Remaining_time_never_shows_zero() => Assert.Equal("1 dakika sonra", TimeText.In(TimeSpan.FromSeconds(3)));

    public static TheoryData<Exception, SiteResult> Errors => new()
    {
        { new HttpRequestException("x", new IOException("x", new SocketException((int)SocketError.ConnectionReset))), SiteResult.Reset },
        { new HttpRequestException(HttpRequestError.NameResolutionError), SiteResult.NameNotFound },
        { new TaskCanceledException("x", new TimeoutException()), SiteResult.Timeout },
        { new HttpRequestException("x", new AuthenticationException("x")), SiteResult.BadCertificate },
        { new AuthenticationException("x", new IOException("x", new SocketException((int)SocketError.ConnectionReset))), SiteResult.Reset },
        { new InvalidOperationException(), SiteResult.Failed },
    };

    [Theory]
    [MemberData(nameof(Errors), DisableDiscoveryEnumeration = true)]
    public void Site_errors_are_classified(Exception error, SiteResult expected) => Assert.Equal(expected, ConnectivityTester.Classify(error));

    [Fact]
    public async Task Dns_search_prefers_the_current_server()
    {
        var servers = SecureDns.Servers;
        Assert.Equal(servers[1], await SecureDns.FindAsync(servers, servers[1], _ => Task.FromResult(true)));
        Assert.Equal(servers[0], await SecureDns.FindAsync(servers, null, _ => Task.FromResult(true)));
        Assert.Equal(servers[1], await SecureDns.FindAsync(servers, servers[0], s => Task.FromResult(s == servers[1])));
        Assert.Null(await SecureDns.FindAsync(servers, null, _ => Task.FromResult(false)));
    }

    [Fact]
    public void Every_driver_error_has_steps()
    {
        foreach (var code in new[] { 2, 5, 577, 654, 1058, 1275, 1753, ErrorHelp.FilterInUse, 99999 })
        {
            var help = ErrorHelp.ForDriver(code);
            Assert.NotEmpty(help.Title);
            Assert.True(help.Steps.Count >= 2, $"kod {code}");
        }
        Assert.Contains("0x8032000A", ErrorHelp.ForDriver(-2144206838).Detail); // Günlükteki "Error opening filter" değeri
        Assert.Contains("yeniden başlatın", ErrorHelp.ForDriver(-2144206838).StepsText);
    }

    [Fact]
    public void Diagnosis_stops_at_missing_internet()
    {
        var items = Diagnosis.Explain(new(false, true, null, false, null, null, []));
        Assert.True(Assert.Single(items).IsProblem);
    }

    [Fact]
    public void Diagnosis_explains_blocked_sites()
    {
        var items = Diagnosis.Explain(new(true, true, "Yandex", true, null, null, [("A", SiteResult.Open), ("B", SiteResult.Timeout)]));
        Assert.Contains("VPN", items.Single(i => i.Title == "B").Text);
        Assert.Equal("Sorun bulundu: B", Diagnosis.Summary(items));
        Assert.Equal("Her şey yolunda görünüyor", Diagnosis.Summary(items.Where(i => i.Title != "B").ToList()));
    }

    [Fact]
    public void Settings_survive_backup_and_restore()
    {
        var source = new AppSettings
        {
            CustomDomains = ["ornek.com", "kapali.com"], DisabledCustomDomains = ["kapali.com"], EnabledPacks = ["wattpad"], DisabledPacks = ["roblox"], DnsRedirect = false,
            Notifications = false, ProfileId = Profiles.All[2].Id, NetworkMethods = { ["ag"] = "x" }, Theme = AppTheme.Dark,
        };
        var json = SettingsBackup.Export(source);
        Assert.DoesNotContain("\"ag\"", json);

        var target = new AppSettings { CustomDomains = ["eski.com"] };
        SettingsBackup.Import(json, target);
        Assert.Equal(["ornek.com", "kapali.com"], target.CustomDomains);
        Assert.Equal(["kapali.com"], target.DisabledCustomDomains);
        Assert.Equal(["wattpad"], target.EnabledPacks);
        Assert.Equal(["roblox"], target.DisabledPacks);
        Assert.Equal(Profiles.All[2].Id, target.ProfileId);
        Assert.Equal(AppTheme.Dark, target.Theme);
        Assert.False(target.DnsRedirect || target.Notifications || target.ProfileConfirmed);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("bozuk")]
    [InlineData("null")]
    [InlineData("""{"Kind":"EngelsizDPI ayar yedeği","Sites":["ornek.com","a b\n--evil"]}""")]
    [InlineData("""{"Kind":"EngelsizDPI ayar yedeği","Sites":[null]}""")]
    public void Bad_backup_changes_nothing(string json)
    {
        var target = new AppSettings { CustomDomains = ["eski.com"] };
        Assert.Throws<FormatException>(() => SettingsBackup.Import(json, target));
        Assert.Equal(["eski.com"], target.CustomDomains);
    }

    [Fact]
    public void Network_list_does_not_grow_forever()
    {
        var s = new AppSettings();
        for (var i = 0; i < 80; i++) s.ConfirmMethod($"ag{i}", Profiles.Default.Id);
        Assert.Equal(50, s.NetworkMethods.Count);
        Assert.True(s.IsMethodConfirmed("ag79"));
        Assert.False(s.IsMethodConfirmed("ag0"));
    }

    [Fact]
    public void Network_identity_can_be_read_without_error()
    {
        // İnternetsiz bir makinede null olabilir; COM tanımları yanlışsa çöker ya da hep null döner.
        var id = NetworkIdentity.Current();
        if (id is not null) Assert.Matches("^[0-9a-f]{32}(\\+[0-9a-f]{32})*$", id);
        Assert.Equal(id, NetworkIdentity.Current());
    }

    [Fact]
    public void Tray_notification_finds_avalonia_internals()
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic;
        if (!OperatingSystem.IsWindows()) return;
        Assert.NotNull(typeof(Avalonia.Controls.TrayIcon).GetField(TrayBalloon.ImplField, any));
        var win32 = Assembly.Load("Avalonia.Win32");
        Assert.NotNull(win32.GetType("Avalonia.Win32.TrayIconImpl")?.GetField(TrayBalloon.IdField, any));
        Assert.NotNull(TrayBalloon.PlatformInstance(win32)?.PropertyType.GetProperty("Handle", any | BindingFlags.Public));
        Assert.Equal("ab…", TrayBalloon.Shorten("abcd", 3));
    }

    [Fact]
    public void Custom_site_names_are_hidden_in_reports() =>
        Assert.Equal("özel site, Discord açılmadı.", ProblemReport.HideSites("ornek.com, Discord açılmadı.", ["ornek.com"]));
}
