using System.Text;
using EngelsizDPI.Core;

namespace EngelsizDPI.Tests;

public sealed class DnsPinsTests
{
    private const string UserHosts = "# kullanıcı\r\n127.0.0.1 ornek.local\r\n";

    [Fact]
    public void Block_is_added_replaced_and_removed_without_touching_user_lines()
    {
        var added = DnsPins.ReplaceBlock(UserHosts, [("1.2.3.4", "tr.rbxcdn.com")]);
        Assert.StartsWith(UserHosts, added);
        Assert.Equal([("1.2.3.4", "tr.rbxcdn.com")], DnsPins.ParseBlock(added));

        var replaced = DnsPins.ReplaceBlock(added, [("5.6.7.8", "tr.rbxcdn.com")]);
        Assert.Equal([("5.6.7.8", "tr.rbxcdn.com")], DnsPins.ParseBlock(replaced));
        Assert.DoesNotContain("1.2.3.4", replaced);

        Assert.Equal(UserHosts, DnsPins.ReplaceBlock(replaced, []));
    }

    [Fact]
    public void Removing_from_hosts_without_block_changes_nothing()
    {
        Assert.Equal(UserHosts, DnsPins.ReplaceBlock(UserHosts, []));
    }

    [Fact]
    public void Hosts_without_block_is_not_even_reformatted()
    {
        const string noNewline = "127.0.0.1 ornek.local\n\n\n# son";
        Assert.Same(noNewline, DnsPins.ReplaceBlock(noNewline, []));
    }

    [Fact]
    public void Missing_end_marker_does_not_delete_user_lines_after_the_block()
    {
        var broken = DnsPins.ReplaceBlock(UserHosts, [("1.2.3.4", "tr.rbxcdn.com")]).Replace(DnsPins.EndMarker, "# kullanıcının notu") +
                     "10.0.0.1 yazici.local\r\n";
        var cleaned = DnsPins.ReplaceBlock(broken, []);
        Assert.DoesNotContain("rbxcdn", cleaned);
        Assert.Contains("# kullanıcının notu", cleaned);
        Assert.Contains("10.0.0.1 yazici.local", cleaned);
    }

    /// <summary>v1.4.4 işareti UTF-8 yazıyordu; yeni sürüm bulmalı, eski sürüm de yenininkini bulabilmeli.</summary>
    [Fact]
    public void Block_written_by_older_version_is_found_and_ansi_bytes_survive()
    {
        byte[] userLine = [.. "# yaz"u8, 0xFD, .. "c"u8, 0xFD, .. "\r\n"u8]; // Windows-1254 "yazıcı"
        byte[] old = [.. userLine, .. "\r\n"u8, .. Encoding.UTF8.GetBytes(DnsPins.BeginMarker + "\r\n1.2.3.4 tr.rbxcdn.com\r\n" + DnsPins.EndMarker + "\r\n")];
        var text = Encoding.Latin1.GetString(old);
        Assert.Single(DnsPins.ParseBlock(text));
        Assert.Equal(userLine, Encoding.Latin1.GetBytes(DnsPins.ReplaceBlock(text, [])));

        var rewritten = Encoding.Latin1.GetBytes(DnsPins.ReplaceBlock(text, [("5.6.7.8", "tr.rbxcdn.com")]));
        Assert.Contains(DnsPins.BeginMarker, Encoding.UTF8.GetString(rewritten));
    }

    [Fact]
    public void Existing_ips_are_kept_while_still_valid()
    {
        Assert.Equal(["1.1.1.1", "2.2.2.2"], DnsPins.ChooseIps(["1.1.1.1", "2.2.2.2"], ["3.3.3.3", "2.2.2.2", "1.1.1.1"]));
        Assert.Equal(["3.3.3.3", "4.4.4.4"], DnsPins.ChooseIps(["1.1.1.1"], ["3.3.3.3", "4.4.4.4", "5.5.5.5"]));
        Assert.Equal(["1.1.1.1"], DnsPins.ChooseIps(["1.1.1.1"], [])); // Çözülemedi: eski kayıt korunur.
    }

    [Fact]
    public void Doh_answer_keeps_only_ipv4_a_records()
    {
        const string json = """
            {"Status":0,"Answer":[
              {"name":"tr.rbxcdn.com","type":5,"data":"trns1.rbxcdn.com."},
              {"name":"a1831.dscd.akamai.net","type":1,"data":"2.18.79.144"},
              {"name":"a1831.dscd.akamai.net","type":1,"data":"2.18.79.141"},
              {"name":"a1831.dscd.akamai.net","type":1,"data":"2.18.79.140"}]}
            """;
        Assert.Equal(["2.18.79.144", "2.18.79.141", "2.18.79.140"], DnsPins.ParseDohAnswer(json));
        Assert.Empty(DnsPins.ParseDohAnswer("""{"Status":2}"""));
    }

    [Fact]
    public void Pin_outside_pack_domains_is_rejected()
    {
        const string json = """
            {"revision":1,"packs":[{"id":"x","name":"X","test":"https://x.com/","domains":["x.com"],"pin":["microsoft.com"]}]}
            """;
        Assert.ThrowsAny<FormatException>(() => SitePacks.Parse(json));
    }
}
