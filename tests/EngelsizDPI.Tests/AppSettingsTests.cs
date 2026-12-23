using EngelsizDPI.Core;

namespace EngelsizDPI.Tests;

public sealed class AppSettingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("engelsizdpi-test").FullName;
    private string File_ => Path.Combine(_dir, "settings.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Settings_without_a_file_never_write_anywhere()
    {
        var settings = new AppSettings();
        Assert.Null(settings.FilePath);
        settings.Save(); // Kullanıcının gerçek ayar dosyasına dokunmamalı.
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Save_and_load_round_trip_leaves_no_partial_file()
    {
        var settings = AppSettings.Load(File_);
        Assert.True(settings.IsFirstRun);
        settings.CustomDomains.Add("ornek.com");
        settings.Save();
        settings.Save();

        var loaded = AppSettings.Load(File_);
        Assert.False(loaded.IsFirstRun);
        Assert.Equal(["ornek.com"], loaded.CustomDomains);
        Assert.Equal([File_], Directory.GetFiles(_dir));
        Assert.DoesNotContain("IsFirstRun", File.ReadAllText(File_));
        Assert.DoesNotContain("FilePath", File.ReadAllText(File_));
    }

    [Fact]
    public void Corrupt_file_is_kept_aside_and_defaults_are_used()
    {
        File.WriteAllText(File_, "{ \"CustomDomains\": [\"ornek.com\"");
        var settings = AppSettings.Load(File_);
        Assert.Empty(settings.CustomDomains);
        Assert.False(settings.IsFirstRun); // İlk açılış ekranı mevcut kullanıcıya gösterilmez.
        settings.Save();
        Assert.Contains("ornek.com", File.ReadAllText(File_ + ".bozuk"));
    }

    [Fact]
    public void Null_lists_in_file_do_not_crash()
    {
        File.WriteAllText(File_, "{ \"CustomDomains\": null, \"EnabledPacks\": null }");
        var settings = AppSettings.Load(File_);
        Assert.Empty(settings.CustomDomains);
        Assert.NotNull(settings.DisabledPacks);
    }

    [Fact]
    public void Locked_file_does_not_throw_on_save()
    {
        var settings = AppSettings.Load(File_);
        settings.Save();
        using var locked = new FileStream(File_, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        settings.Save();
    }

    [Fact]
    public void Private_log_text_does_not_contain_the_site_name()
    {
        var error = new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known. (gizli.com:443)");
        Assert.DoesNotContain("gizli", Log.Private(error));
        Assert.Contains("NameResolutionError", Log.Private(error));
    }
}
