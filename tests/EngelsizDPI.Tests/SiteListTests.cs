using EngelsizDPI.Core;
using EngelsizDPI.ViewModels;
using EngelsizDPI.Views;

namespace EngelsizDPI.Tests;

public sealed class SiteListTests
{
    private readonly FakeEngine _engine = new();
    private readonly AppSettings _settings = new() { DisabledPacks = [], ProfileConfirmed = true };

    private MainViewModel Create() => new(_engine, _settings, new FakeServices(), action => action());

    [Fact]
    public void Several_addresses_can_be_pasted_at_once()
    {
        var r = SiteInput.Parse("https://www.reddit.com/r/x, ornek.com\nornek.com;  a.b.org\t!!!");
        Assert.Equal(["reddit.com", "ornek.com", "a.b.org"], r.Domains);
        Assert.Equal(["!!!"], r.Invalid);
        Assert.Equal("a.com b.com", AddSiteForm.OneLine("a.com\r\nb.com\n"));
    }

    [Fact]
    public async Task Batch_is_added_with_one_reconnect()
    {
        var vm = Create();
        await vm.ConnectAsync();
        vm.SiteQuery = "ornek1.com ornek2.com";
        await vm.AddSitesCommand.ExecuteAsync(null);
        Assert.Equal(["ornek1.com", "ornek2.com"], _settings.CustomDomains);
        Assert.Equal(2, _engine.Starts.Count);
        Assert.Contains("ornek2.com", _engine.Starts[1].Hosts);
        Assert.Equal("2 site eklendi.", vm.AddMessage);
        Assert.Equal("", vm.SiteQuery);
    }

    [Fact]
    public async Task Invalid_input_is_explained_and_nothing_is_added()
    {
        var vm = Create();
        vm.SiteQuery = "ornek.com yanlis";
        await vm.AddSitesCommand.ExecuteAsync(null);
        Assert.True(vm.AddFailed);
        Assert.Contains("yanlis", vm.AddMessage);
        Assert.Empty(_settings.CustomDomains);
        Assert.Equal("ornek.com yanlis", vm.SiteQuery); // Yazdığı kaybolmasın.
    }

    [Fact]
    public async Task Already_open_site_is_not_added_again()
    {
        var vm = Create();
        vm.SiteQuery = "discord.com";
        await vm.AddSitesCommand.ExecuteAsync(null);
        Assert.Empty(_settings.CustomDomains);
        Assert.Contains("zaten açık", vm.AddMessage);
    }

    [Fact]
    public void Removed_site_can_be_brought_back()
    {
        _settings.CustomDomains.Add("ornek.com");
        var vm = Create();
        vm.RemoveSiteCommand.Execute(vm.Packs.Single(p => p.IsCustom));
        Assert.Empty(_settings.CustomDomains);
        Assert.True(vm.CanUndo);

        vm.UndoRemoveCommand.Execute(null);
        Assert.Equal(["ornek.com"], _settings.CustomDomains);
        Assert.Contains(vm.OpenSites, p => p.Name == "ornek.com");
        Assert.False(vm.CanUndo);
    }

    [Fact]
    public void Search_filters_both_lists()
    {
        var vm = Create();
        vm.SiteQuery = "disc";
        Assert.Equal("Discord", Assert.Single(vm.OpenSites).Name);
        Assert.Empty(vm.ReadySites);
        Assert.Equal(2, vm.VisiblePacks.Count); // Ana sayfa aramadan etkilenmez.
        vm.SiteQuery = "yokboylebirsite";
        Assert.True(vm.NoSiteMatches);
    }

    [Fact]
    public void Turning_a_site_on_moves_it_to_open_sites()
    {
        var vm = Create();
        var item = vm.ReadySites[0];
        item.Enabled = true;
        Assert.Contains(item, vm.OpenSites);
        Assert.DoesNotContain(item, vm.ReadySites);
        Assert.Contains(item, vm.VisiblePacks);
    }

    [Fact]
    public void Custom_sites_are_not_named_in_the_log() => Assert.Equal("özel site", PackItem.Custom("ornek.com").LogName);

    [Fact]
    public async Task Added_site_can_be_turned_off_without_deleting()
    {
        _settings.CustomDomains.Add("ornek.com");
        var vm = Create();
        await vm.ConnectAsync();
        var item = vm.Packs.Single(p => p.IsCustom);
        item.Enabled = false;
        Assert.Equal(["ornek.com"], _settings.CustomDomains);
        Assert.DoesNotContain("ornek.com", _engine.Starts[^1].Hosts);
        Assert.Contains(item, vm.ReadySites);

        vm.RebuildPacks(); // Yeniden açılışta da kapalı kalmalı.
        Assert.False(vm.Packs.Single(p => p.IsCustom).Enabled);

        vm.SiteQuery = "ornek.com ornek2.com"; // Yeniden yazınca açılır, ikinci kez eklenmez.
        await vm.AddSitesCommand.ExecuteAsync(null);
        Assert.Equal(["ornek.com", "ornek2.com"], _settings.CustomDomains);
        Assert.Contains("ornek.com", _engine.Starts[^1].Hosts);
        Assert.All(vm.Packs.Where(p => p.IsCustom), p => Assert.True(p.Enabled));
    }

    [Fact]
    public async Task Removing_a_turned_off_site_keeps_the_connection()
    {
        _settings.CustomDomains.Add("ornek.com");
        _settings.SetCustomEnabled("ornek.com", false);
        var vm = Create();
        await vm.ConnectAsync();
        vm.RemoveSiteCommand.Execute(vm.Packs.Single(p => p.IsCustom));
        Assert.Empty(_settings.DisabledCustomDomains);
        vm.UndoRemoveCommand.Execute(null);
        Assert.False(vm.Packs.Single(p => p.IsCustom).Enabled);
        Assert.Single(_engine.Starts);
    }

    [Fact]
    public async Task New_site_comes_first_on_home_and_the_list_stays_short()
    {
        _settings.CustomDomains.AddRange(["eski1.com", "eski2.com"]);
        var vm = Create();
        Assert.Equal("eski2.com", vm.HomePacks[0].Name); // Yeniden açılışta da en son eklenen önde.
        vm.SiteQuery = "yeni.com";
        await vm.AddSitesCommand.ExecuteAsync(null);
        Assert.Equal("yeni.com", vm.HomePacks[0].Name);
        Assert.Equal(3, vm.HomePacks.Count);
        Assert.Equal("yeni.com eklendi, Bağlan'a basınca açılacak", vm.StatusDetail);

        var ready = vm.ReadySites[0];
        vm.PickSiteCommand.Execute(ready);
        Assert.Same(ready, vm.HomePacks[0]);
    }

    [Theory]
    [InlineData("wattp")] // Tek eşleşme: adının yazılması yeter.
    [InlineData("https://www.wattpad.com/story/1")] // Adres hazır pakete ait: ayrı bir özel site oluşmaz.
    public async Task Ready_site_is_picked_by_name_or_address(string typed)
    {
        var vm = Create();
        vm.SiteQuery = typed;
        await vm.AddSitesCommand.ExecuteAsync(null);
        Assert.True(vm.Packs.Single(p => p.Pack.Id == "wattpad").Enabled);
        Assert.Empty(_settings.CustomDomains);
        Assert.False(vm.AddFailed);
    }

    [Fact]
    public async Task Add_box_tells_what_will_happen()
    {
        var vm = Create();
        vm.SiteQuery = "https://ornek.com/x";
        Assert.Equal("ornek.com eklenecek", vm.AddHint);
        Assert.False(vm.HasChips);
        vm.SiteQuery = "";
        Assert.True(vm.HasChips);
        await vm.AddSitesCommand.ExecuteAsync(null);
        Assert.Equal("Önce sitenin adresini yazın", vm.AddHint);
        vm.ResetAddForm();
        Assert.False(vm.AddFailed);
    }

    [Fact]
    public void Leftover_text_does_not_hide_sites_on_another_page()
    {
        var vm = Create();
        vm.OpenPageCommand.Execute("Sites");
        vm.SiteQuery = "yokboylebirsite";
        vm.TogglePanelCommand.Execute(null);
        Assert.False(vm.PanelOpen);
        Assert.True(vm.OnSites); // Kapanırken içi boşalmaz.
        Assert.True(vm.HasOpenSites);
        vm.TogglePanelCommand.Execute(null);
        Assert.True(vm.OnGeneral);
    }
}
