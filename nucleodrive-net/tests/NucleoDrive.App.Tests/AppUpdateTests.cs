using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NucleoDrive.App.Services;
using NucleoDrive.App.ViewModels;
using NucleoDrive.Cli;
using NucleoDrive.Tests;

namespace NucleoDrive.App.Tests;

public sealed class AppUpdaterTests : IDisposable
{
    private readonly TempDir _tmp = new();
    private readonly StubHandler _handler = new();
    private readonly List<string[]> _systemctl = [];
    private readonly List<(string File, IReadOnlyList<string> Args)> _launched = [];
    private static readonly byte[] NewAppImage = Encoding.ASCII.GetBytes("\x7f" + "ELF new AppImage");

    private string AppImage => Path.Combine(_tmp.Path, "Applications", "nucleodrive-0.3.1-x86_64.AppImage");
    private string Config => Path.Combine(_tmp.Path, "config");
    private string Units => Path.Combine(_tmp.Path, "systemd");

    public AppUpdaterTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(AppImage)!);
        File.WriteAllText(AppImage, "old AppImage");
    }

    public void Dispose() => _tmp.Dispose();

    private AppUpdater Updater(InstallKind kind = InstallKind.AppImage, string current = "0.3.1") =>
        new(new HttpClient(_handler), Version.Parse(current), kind, kind == InstallKind.AppImage ? AppImage : null, Config, Units,
            args =>
            {
                _systemctl.Add(args);
                return Task.FromResult(0);
            },
            (file, args) => _launched.Add((file, args)));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Arch => AppUpdater.AppImageArch()!;

    private void Publish(string tag, bool prerelease = false, string? checksums = null, bool withAppImage = true)
    {
        var name = $"nucleodrive-{tag[1..]}-{Arch}.AppImage";
        var assets = new List<object>
        {
            new { name = $"nucleodrive_{tag[1..]}_amd64.deb", browser_download_url = $"https://github.com/m411s/nucleodrive/releases/download/{tag}/x.deb" },
            new { name = "SHA256SUMS", browser_download_url = $"https://github.com/m411s/nucleodrive/releases/download/{tag}/SHA256SUMS" },
        };
        if (withAppImage)
            assets.Add(new { name, browser_download_url = $"https://github.com/m411s/nucleodrive/releases/download/{tag}/{name}" });
        _handler.Files["/repos/m411s/nucleodrive/releases/latest"] = JsonSerializer.SerializeToUtf8Bytes(new
        {
            tag_name = tag,
            draft = false,
            prerelease,
            html_url = $"https://github.com/m411s/nucleodrive/releases/tag/{tag}",
            assets,
        });
        _handler.Files[$"/m411s/nucleodrive/releases/download/{tag}/SHA256SUMS"] = Encoding.ASCII.GetBytes(
            checksums ?? $"{Convert.ToHexStringLower(SHA256.HashData(NewAppImage))}  {name}\n{new string('0', 64)}  nucleodrive_{tag[1..]}_amd64.deb\n");
        _handler.Files[$"/m411s/nucleodrive/releases/download/{tag}/{name}"] = NewAppImage;
    }

    [Fact]
    public async Task Finds_a_newer_release_and_its_appimage()
    {
        Publish("v0.4.0");
        var release = await Updater().FindNewerAsync(Ct);
        Assert.NotNull(release);
        Assert.Equal(new Version(0, 4, 0), release.Version);
        Assert.Equal($"nucleodrive-0.4.0-{Arch}.AppImage", release.AppImageName);
        Assert.NotNull(release.ChecksumsUrl);
        Assert.Equal("https://github.com/m411s/nucleodrive/releases/tag/v0.4.0", release.Page.AbsoluteUri);
        Assert.Contains(_handler.Requests, r => r.Contains("api.github.com"));
    }

    [Theory]
    [InlineData("v0.3.1")] // same version
    [InlineData("v0.3.0")] // older
    [InlineData("release-1")] // not a version
    public async Task Nothing_newer(string tag)
    {
        Publish(tag);
        Assert.Null(await Updater().FindNewerAsync(Ct));
    }

    [Fact]
    public async Task Ignores_prereleases_and_a_repository_without_releases()
    {
        Publish("v0.5.0", prerelease: true);
        Assert.Null(await Updater().FindNewerAsync(Ct));
        _handler.Files.Clear(); // 404
        Assert.Null(await Updater().FindNewerAsync(Ct));
    }

    [Fact]
    public async Task Network_errors_are_reported_as_update_errors()
    {
        _handler.Fail = true;
        var e = await Assert.ThrowsAsync<AppUpdateException>(() => Updater().FindNewerAsync(Ct));
        Assert.StartsWith("Couldn't reach GitHub", e.Message);
    }

    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("v1.0.0-beta.1", null)]
    [InlineData("1.2.3", null)]
    [InlineData("v1.2", null)]
    [InlineData("v1.2.3.4", null)]
    public void Parses_tags(string tag, string? expected) => Assert.Equal(expected, AppUpdater.ParseTag(tag)?.ToString());

    [Fact]
    public void Finds_hashes_in_sha256sums()
    {
        var sums = $"{new string('a', 64)}  one.deb\n{new string('B', 64)} *two.AppImage\nnot a line\n";
        Assert.Equal(new string('b', 64), AppUpdater.FindHash(sums, "two.AppImage"));
        Assert.Equal(new string('a', 64), AppUpdater.FindHash(sums, "one.deb"));
        Assert.Null(AppUpdater.FindHash(sums, "three"));
        Assert.Null(AppUpdater.FindHash("xyz  four", "four"));
    }

    [Fact]
    public async Task Replaces_the_appimage_after_checking_it()
    {
        Publish("v0.4.0");
        var updater = Updater();
        Assert.True(updater.CanInstall);
        var release = (await updater.FindNewerAsync(Ct))!;
        var progress = new List<string>();
        await updater.InstallAsync(release, new SyncProgress(progress.Add), Ct);

        Assert.Equal(NewAppImage, File.ReadAllBytes(AppImage));
        Assert.True(File.GetUnixFileMode(AppImage).HasFlag(UnixFileMode.UserExecute));
        Assert.False(File.Exists(AppImage + ".download"));
        Assert.Contains(progress, p => p.Contains("Downloading NucleoDrive 0.4.0"));
    }

    [Fact]
    public async Task A_download_that_doesnt_match_the_checksum_leaves_the_old_appimage()
    {
        Publish("v0.4.0", checksums: $"{new string('f', 64)}  nucleodrive-0.4.0-{Arch}.AppImage\n");
        var updater = Updater();
        var release = (await updater.FindNewerAsync(Ct))!;
        var e = await Assert.ThrowsAsync<AppUpdateException>(() => updater.InstallAsync(release, ct: Ct));
        Assert.Contains("checksum", e.Message);
        Assert.Equal("old AppImage", File.ReadAllText(AppImage));
        Assert.False(File.Exists(AppImage + ".download"));
    }

    [Fact]
    public async Task Refuses_without_checksums_or_an_appimage_for_this_machine()
    {
        Publish("v0.4.0", checksums: "nothing useful");
        var updater = Updater();
        await Assert.ThrowsAsync<AppUpdateException>(async () => await updater.InstallAsync((await updater.FindNewerAsync(Ct))!, ct: Ct));

        Publish("v0.4.0", withAppImage: false);
        var release = (await updater.FindNewerAsync(Ct))!;
        Assert.Null(release.AppImageUrl);
        await Assert.ThrowsAsync<AppUpdateException>(() => updater.InstallAsync(release, ct: Ct));
        Assert.Equal("old AppImage", File.ReadAllText(AppImage));
    }

    [Fact]
    public void Only_an_appimage_can_update_itself()
    {
        Assert.False(Updater(InstallKind.Deb).CanInstall);
        Assert.False(Updater(InstallKind.Other).CanInstall);
        File.Delete(AppImage);
        Assert.False(Updater().CanInstall);
    }

    [Fact]
    public async Task Restart_restarts_the_appimage_service_and_starts_the_new_version()
    {
        await Updater().RestartAsync(trayMode: true, showWindow: true);
        Assert.Empty(_systemctl); // no unit pointing at this AppImage (e.g. the .deb's service, or none)
        var (file, args) = Assert.Single(_launched);
        Assert.Equal(AppImage, file);
        Assert.Equal([AppUpdater.WaitForArgument, Environment.ProcessId.ToString(), "--tray", "--show"], args);

        Directory.CreateDirectory(Units);
        File.WriteAllText(Path.Combine(Units, "nucleodrive.service"), $"[Service]\nExecStart=\"{AppImage}\" daemon\n");
        _launched.Clear();
        await Updater().RestartAsync(trayMode: false, showWindow: true);
        Assert.Equal(["try-restart", "nucleodrive.service"], Assert.Single(_systemctl));
        Assert.Equal([AppUpdater.WaitForArgument, Environment.ProcessId.ToString()], Assert.Single(_launched).Args);
    }

    [Fact]
    public void Automatic_checks_are_on_until_switched_off()
    {
        var updater = Updater();
        Assert.True(updater.AutoCheck);
        updater.AutoCheck = false;
        Assert.False(Updater().AutoCheck);
        Assert.Equal("off", File.ReadAllText(Path.Combine(Config, "update-check")).Trim());
        updater.AutoCheck = true;
        Assert.True(Updater().AutoCheck);
    }

    [Fact]
    public void Waiting_for_a_process_that_is_gone_returns_at_once()
    {
        var started = DateTime.UtcNow;
        AppUpdater.WaitForPreviousInstance(["--tray", AppUpdater.WaitForArgument, "999999999"]);
        AppUpdater.WaitForPreviousInstance([AppUpdater.WaitForArgument]);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Drops_the_old_mount_from_xdg_data_dirs()
    {
        Assert.Equal("/tmp/.mount_new/usr/share:/usr/local/share:/usr/share",
            AppUpdater.WithoutMount("/tmp/.mount_new/usr/share:/tmp/.mount_old/usr/share:/usr/local/share:/usr/share", "/tmp/.mount_old"));
        Assert.Null(AppUpdater.WithoutMount("/usr/share", "/tmp/.mount_old"));
        Assert.Null(AppUpdater.WithoutMount(null, "/tmp/.mount_old"));
        Assert.Null(AppUpdater.WithoutMount("/usr/share", null));
        Assert.Equal("/tmp/.mount_old2/x:/usr/share", AppUpdater.WithoutMount("/tmp/.mount_old2/x:/usr/share:/tmp/.mount_old/usr/share", "/tmp/.mount_old"));
    }

    [Fact]
    public void Inherited_files_are_not_passed_on()
    {
        // An fd opened without O_CLOEXEC, as the AppImage runtime does, then looked for in a child shell.
        var path = Path.Combine(_tmp.Path, "marker");
        File.WriteAllText(path, "x");
        var fd = Open(path, 0);
        Assert.True(fd > 2);
        try
        {
            Assert.Equal("open", InChild(fd)); // passed on before
            AppUpdater.KeepInheritedFilesToThisProcess();
            Assert.Equal("closed", InChild(fd));
            Assert.Equal("x", File.ReadAllText($"/proc/self/fd/{fd}")); // still open here
        }
        finally
        {
            Close(fd);
        }
    }

    private static string InChild(int fd)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("sh", ["-c", $"test -e /proc/self/fd/{fd} && echo open || echo closed"])
            { RedirectStandardOutput = true })!;
        var output = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit();
        return output;
    }

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "open")]
    private static extern int Open(string path, int flags);

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "close")]
    private static extern int Close(int fd);

    /// <summary>Reports synchronously (Progress&lt;T&gt; posts to a thread pool without a synchronization context).</summary>
    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public Dictionary<string, byte[]> Files { get; } = [];
        public List<string> Requests { get; } = [];
        public bool Fail { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!.AbsoluteUri);
            if (Fail)
                throw new HttpRequestException("Name or service not known");
            return Task.FromResult(Files.TryGetValue(request.RequestUri!.AbsolutePath, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}

public sealed class AppUpdateSettingsTests
{
    private sealed class FakeUpdater : IAppUpdater
    {
        public Version Current { get; } = new(0, 3, 1);
        public InstallKind Kind { get; set; } = InstallKind.AppImage;
        public bool CanInstall { get; set; } = true;
        public bool AutoCheck { get; set; } = true;
        public AppRelease? Latest { get; set; }
        public bool Fail { get; set; }
        public int Checks { get; private set; }
        public List<AppRelease> Installed { get; } = [];

        public Task<AppRelease?> FindNewerAsync(CancellationToken ct = default)
        {
            Checks++;
            return Fail ? Task.FromException<AppRelease?>(new AppUpdateException("Couldn't reach GitHub: offline")) : Task.FromResult(Latest);
        }

        public Task InstallAsync(AppRelease release, IProgress<string>? progress = null, CancellationToken ct = default)
        {
            Installed.Add(release);
            return Task.CompletedTask;
        }

        public Task RestartAsync(bool trayMode, bool showWindow) => Task.CompletedTask;
    }

    private static readonly AppRelease Release = new(new Version(0, 4, 0), "v0.4.0", new Uri("https://github.com/m411s/nucleodrive/releases/tag/v0.4.0"),
        "nucleodrive-0.4.0-x86_64.AppImage", new Uri("https://github.com/x.AppImage"), new Uri("https://github.com/SHA256SUMS"));

    private readonly FakeUpdater _updater = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeToaster _toast = new();

    private SettingsViewModel Vm() =>
        new(null!, new DriveClientProvider(() => throw new DriveException("no CLI")), null!, new FakeDaemon(), _dialogs, _toast, updater: _updater);

    [Fact]
    public async Task Checking_by_hand_says_when_youre_up_to_date()
    {
        var vm = Vm();
        Assert.True(vm.HasUpdater);
        Assert.Equal("Check for updates", vm.AppUpdateLabel);
        await vm.AppUpdateCommand.ExecuteAsync(null);
        Assert.Equal("Version 0.3.1 (latest).", vm.AppUpdateStatus);

        _updater.Fail = true;
        await vm.AppUpdateCommand.ExecuteAsync(null);
        Assert.Contains("offline", vm.AppUpdateStatus);
    }

    [Fact]
    public async Task An_appimage_updates_and_restarts_after_asking()
    {
        _updater.Latest = Release;
        var vm = Vm();
        var restarted = 0;
        vm.RestartApp = () =>
        {
            restarted++;
            return Task.CompletedTask;
        };
        await vm.CheckForAppUpdateAsync(manual: false);
        Assert.Equal("Update to 0.4.0", vm.AppUpdateLabel);
        Assert.Equal("Version 0.3.1; 0.4.0 is available.", vm.AppUpdateStatus);

        _dialogs.ConfirmAnswer = false;
        await vm.AppUpdateCommand.ExecuteAsync(null);
        Assert.Empty(_updater.Installed);

        _dialogs.ConfirmAnswer = true;
        await vm.AppUpdateCommand.ExecuteAsync(null);
        Assert.Equal([Release], _updater.Installed);
        Assert.Equal(1, restarted);
    }

    [Fact]
    public async Task The_deb_links_to_the_release()
    {
        _updater.Kind = InstallKind.Deb;
        _updater.CanInstall = false;
        _updater.Latest = Release;
        var vm = Vm();
        string? opened = null;
        vm.OpenUrl = u => opened = u;
        await vm.CheckForAppUpdateAsync(manual: false);
        Assert.Equal("Download 0.4.0", vm.AppUpdateLabel);
        Assert.Contains("install it with apt", vm.AppUpdateStatus);
        await vm.AppUpdateCommand.ExecuteAsync(null);
        Assert.Equal(Release.Page.AbsoluteUri, opened);
        Assert.Empty(_updater.Installed);
    }

    [Fact]
    public async Task Automatic_checks_can_be_switched_off()
    {
        var vm = Vm();
        vm.AutoCheckUpdates = false;
        Assert.False(_updater.AutoCheck);
        Assert.Contains("Automatic update checks are off", vm.AppUpdateStatus);
        await vm.CheckForAppUpdateAsync(manual: false);
        Assert.Equal(0, _updater.Checks);
        await vm.CheckForAppUpdateAsync(manual: true); // "Check for updates" still works
        Assert.Equal(1, _updater.Checks);
    }

    [Fact]
    public void Without_an_updater_the_card_is_hidden() =>
        Assert.False(new SettingsViewModel(null!, new DriveClientProvider(() => null!), null!, new FakeDaemon(), new FakeDialogs(), new FakeToaster()).HasUpdater);
}
