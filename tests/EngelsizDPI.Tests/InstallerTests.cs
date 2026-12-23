using EngelsizDPI.Core;

namespace EngelsizDPI.Tests;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class InstallerTests
{
    private const string Installed = @"C:\Program Files\EngelsizDPI\EngelsizDPI.exe";
    private const string Downloaded = @"C:\Users\x\Downloads\EngelsizDPI.exe";
    private static readonly Version V1 = new(1, 0, 0), V2 = new(1, 1, 0);

    [Fact]
    public void Development_build_never_installs() =>
        Assert.Equal(LaunchAction.RunHere, Installer.Decide(false, Downloaded, Installed, V2, null));

    [Fact]
    public void Running_from_install_dir_runs_normally() =>
        Assert.Equal(LaunchAction.RunHere, Installer.Decide(true, Installed, Installed, V1, V1));

    [Fact]
    public void Install_dir_comparison_ignores_case() =>
        Assert.Equal(LaunchAction.RunHere,
            Installer.Decide(true, @"c:\program files\engelsizdpi\ENGELSIZDPI.EXE", Installed, V1, V1));

    [Fact]
    public void First_run_installs() =>
        Assert.Equal(LaunchAction.InstallAndLaunch, Installer.Decide(true, Downloaded, Installed, V1, null));

    [Fact]
    public void Newer_download_upgrades_installed_copy() =>
        Assert.Equal(LaunchAction.InstallAndLaunch, Installer.Decide(true, Downloaded, Installed, V2, V1));

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(1, 1, 0)]
    public void Same_or_older_download_opens_installed_copy(int major, int minor, int build) =>
        Assert.Equal(LaunchAction.LaunchInstalled,
            Installer.Decide(true, Downloaded, Installed, new Version(major, minor, build), V2));

    [Fact]
    public void Older_download_replaces_broken_installed_copy() =>
        Assert.Equal(LaunchAction.InstallAndLaunch,
            Installer.Decide(true, Downloaded, Installed, V1, V2, installedBroken: true));

    [Fact]
    public void Task_command_is_read_from_xml()
    {
        const string xml = @"<Exec><Command>C:\Program Files\A &amp; B\x.exe</Command><Arguments>--tray</Arguments></Exec>";
        Assert.Equal(@"C:\Program Files\A & B\x.exe", AutoStart.ReadCommand(xml));
        Assert.Null(AutoStart.ReadCommand("<Exec></Exec>"));
    }

    [Fact]
    public void Launcher_is_only_rewritten_when_it_changed()
    {
        var path = Path.Combine(Path.GetTempPath(), $"engelsizdpi-test-{Guid.NewGuid():N}.exe");
        try
        {
            AppLauncher.WriteIfChanged(path, [1, 2]);
            // Aynı içerik: başka bir süreç dosyayı kilitlese bile hata olmaz çünkü yazılmaz.
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read)) AppLauncher.WriteIfChanged(path, [1, 2]);
            AppLauncher.WriteIfChanged(path, [3]);
            Assert.Equal([3], File.ReadAllBytes(path));
            Assert.False(File.Exists(path + ".new"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Autostart_is_refused_when_not_installed() =>
        Assert.Throws<InvalidOperationException>(() => AutoStart.CheckCanEnable(isInstalled: false));
}
