using System.Diagnostics;
using System.Runtime.Versioning;
using EngelsizDPI.Core;
using Xunit;

namespace EngelsizDPI.Tests;

[SupportedOSPlatform("windows")]
public class SystemToolsTests
{
    [Fact]
    public void Tools_are_absolute_and_exist()
    {
        foreach (var tool in new[] { SystemTools.Schtasks, SystemTools.Sc, SystemTools.Cmd, SystemTools.Ping, SystemTools.Explorer })
        {
            Assert.True(Path.IsPathFullyQualified(tool), tool);
            Assert.True(File.Exists(tool), tool);
        }
    }

    /// <summary>Kaldırma komutu gerçekten çalıştırılır: boşluklu ve Türkçe karakterli bir klasörü silebilmeli.</summary>
    [Fact]
    public async Task Delayed_delete_removes_directory()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"EngelsizDPI Test ş {Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir, "alt klasör"));
        await File.WriteAllTextAsync(Path.Combine(dir, "alt klasör", "dosya.txt"), "x", TestContext.Current.CancellationToken);

        using var process = Process.Start(Installer.DelayedDelete(dir))!;
        await process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.False(Directory.Exists(dir));
    }
}
