using EngelsizDPI.Core;
using Xunit;

namespace EngelsizDPI.Tests;

public class MethodFinderTests
{
    private static readonly IReadOnlyList<BypassProfile> Methods = Profiles.All;

    /// <summary>Her yöntem için verilen puanı döner; hangi yöntemlerin denendiğini de kaydeder.</summary>
    private static async Task<(MethodSearchResult Result, int Tried)> Find(string current, int siteCount, params int[] scores)
    {
        var tried = 0;
        var result = await MethodFinder.FindAsync(Methods, Profiles.ById(current), siteCount, i =>
        {
            tried++;
            return Task.FromResult(scores[i]);
        });
        return (result, tried);
    }

    [Fact]
    public async Task Stops_at_first_method_that_opens_everything()
    {
        var (result, tried) = await Find("standard", 2, 1, 2, 2, 2, 2);
        Assert.Equal("ttl3", result.Choice.Id);
        Assert.Equal(2, tried);
        Assert.True(result.AnyOpened);
        Assert.False(result.NeedsReconnect); // Motor zaten onunla çalışıyor.
    }

    [Fact]
    public async Task Picks_best_partial_method_and_reconnects_with_it()
    {
        var (result, tried) = await Find("standard", 3, 0, 1, 2, 1, 0);
        Assert.Equal("mode5", result.Choice.Id);
        Assert.Equal(5, tried);
        Assert.True(result.NeedsReconnect);
    }

    /// <summary>28 Ekim'deki hata: bütün yöntemler 0 alınca çalışan Alternatif 2 yerine Standart kaydedilmişti.</summary>
    [Fact]
    public async Task Keeps_current_method_when_nothing_opens()
    {
        var (result, _) = await Find("mode5", 2, 0, 0, 0, 0, 0);
        Assert.Equal("mode5", result.Choice.Id);
        Assert.False(result.AnyOpened);
        Assert.False(result.EngineFailed);
        Assert.True(result.NeedsReconnect);
    }

    [Fact]
    public async Task Does_not_reconnect_when_kept_method_was_tried_last()
    {
        var (result, _) = await Find("mode7", 2, 0, 0, 0, 0, 0);
        Assert.Equal("mode7", result.Choice.Id);
        Assert.False(result.NeedsReconnect);
    }

    [Theory]
    [InlineData("mode5", "mode5")]
    [InlineData("standard", "standard")]
    [InlineData("mode7", "standard")] // Mevcut yöntem eşitliğe girmiyorsa sıradaki ilk en iyi seçilir.
    public async Task Prefers_current_method_on_tie(string current, string expected)
    {
        var (result, _) = await Find(current, 2, 1, 1, 1, 1, 0);
        Assert.Equal(expected, result.Choice.Id);
    }

    [Fact]
    public async Task Engine_failure_stops_search_and_keeps_current_method()
    {
        var (result, tried) = await Find("mode5", 2, -1, 2, 2, 2, 2);
        Assert.Equal("mode5", result.Choice.Id);
        Assert.Equal(1, tried);
        Assert.True(result.EngineFailed);
        Assert.False(result.NeedsReconnect);
    }

    /// <summary>Arama yarıda kaldıysa mevcut yöntem hiç denenmemiş olabilir; kısmen açan bir başkası onu ezmemeli.</summary>
    [Theory]
    [InlineData("mode5", 2, 1, -1)]
    [InlineData("standard", 3, 0, 1, -1)]
    public async Task Engine_failure_midway_keeps_current_method_and_retries_it(string current, int expectedTries, params int[] scores)
    {
        var (result, tried) = await Find(current, 2, scores);
        Assert.Equal(current, result.Choice.Id);
        Assert.Equal(expectedTries, tried);
        Assert.True(result.EngineFailed);
        Assert.True(result.NeedsReconnect);
    }
}
