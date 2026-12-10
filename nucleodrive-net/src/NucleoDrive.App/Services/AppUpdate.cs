using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using NucleoDrive.Sync;

namespace NucleoDrive.App.Services;

/// <summary>How this copy of NucleoDrive was installed, which decides how it can be updated.</summary>
public enum InstallKind
{
    /// <summary>An AppImage: NucleoDrive downloads the new one and puts it in place of this file.</summary>
    AppImage,
    /// <summary>The .deb (in /opt/nucleodrive, owned by root): updated with apt, so only a link to the download.</summary>
    Deb,
    /// <summary>install.sh, or a development build: only a link to the release.</summary>
    Other,
}

/// <summary>The latest published release on GitHub. <see cref="AppImageUrl"/> is null if it has no AppImage for this machine.</summary>
public sealed record AppRelease(Version Version, string Tag, Uri Page, string? AppImageName, Uri? AppImageUrl, Uri? ChecksumsUrl);

/// <summary>What the Settings page and the app need for NucleoDrive's own updates.</summary>
public interface IAppUpdater
{
    Version Current { get; }
    InstallKind Kind { get; }

    /// <summary>Whether <see cref="InstallAsync"/> can replace this copy (an AppImage in a folder you can write to).</summary>
    bool CanInstall { get; }

    /// <summary>Check GitHub on its own every so often. Saved in ~/.config/nucleodrive/update-check.</summary>
    bool AutoCheck { get; set; }

    /// <summary>The latest release if it's newer than <see cref="Current"/>, else null. Throws <see cref="AppUpdateException"/>.</summary>
    Task<AppRelease?> FindNewerAsync(CancellationToken ct = default);

    /// <summary>Downloads the release's AppImage, checks it against SHA256SUMS and puts it in place of the running one.
    /// The running app keeps going until it's restarted. Throws <see cref="AppUpdateException"/>.</summary>
    Task InstallAsync(AppRelease release, IProgress<string>? progress = null, CancellationToken ct = default);

    /// <summary>After <see cref="InstallAsync"/>: restarts the background service if it runs this AppImage, and starts
    /// the new version once this process has exited, as the tray app (<paramref name="trayMode"/>) and with its window
    /// open (<paramref name="showWindow"/>) as before. The caller then quits.</summary>
    Task RestartAsync(bool trayMode, bool showWindow);
}

public sealed class AppUpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>NucleoDrive's own updates, from the releases at github.com/m411s/nucleodrive. Only the API's "latest release"
/// counts (never drafts or pre-releases). An AppImage is replaced in place: the new file is downloaded next to it, checked
/// against the release's SHA256SUMS and renamed over it, so a failed or interrupted update leaves the old one untouched.</summary>
public sealed partial class AppUpdater : IAppUpdater
{
    public const string Repository = "m411s/nucleodrive";
    public const string ChecksumsName = "SHA256SUMS";
    public static readonly Uri LatestReleaseApi = new($"https://api.github.com/repos/{Repository}/releases/latest");
    public static readonly Uri ReleasesPage = new($"https://github.com/{Repository}/releases/latest");

    /// <summary>Starts the new version only after the old one has exited (otherwise it would just show the old one's window).</summary>
    public const string WaitForArgument = "--wait-for";

    private readonly HttpClient _http;
    private readonly string? _appImage;
    private readonly string _configDir;
    private readonly string _systemdUserDir;
    private readonly Func<string[], Task<int>> _systemctl;
    private readonly Action<string, IReadOnlyList<string>> _launch;

    public AppUpdater(HttpClient http, Version current, InstallKind kind, string? appImage, string configDir, string systemdUserDir,
        Func<string[], Task<int>>? systemctl = null, Action<string, IReadOnlyList<string>>? launch = null)
    {
        _http = http;
        Current = Normalized(current);
        Kind = kind;
        _appImage = appImage;
        _configDir = configDir;
        _systemdUserDir = systemdUserDir;
        _systemctl = systemctl ?? SystemctlAsync;
        _launch = launch ?? Launch;
    }

    public static AppUpdater ForCurrentProcess(HttpClient http, NucleoDrivePaths paths)
    {
        var appImage = Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } a ? a : null;
        var kind = appImage is not null ? InstallKind.AppImage
            : Environment.ProcessPath?.StartsWith("/opt/nucleodrive/", StringComparison.Ordinal) == true ? InstallKind.Deb
            : InstallKind.Other;
        var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } c ? c
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        var version = typeof(AppUpdater).Assembly.GetName().Version ?? new Version(0, 0, 0);
        return new AppUpdater(http, version, kind, appImage, paths.ConfigDir, Path.Combine(configHome, "systemd", "user"));
    }

    public Version Current { get; }
    public InstallKind Kind { get; }

    public bool CanInstall
    {
        get
        {
            if (Kind != InstallKind.AppImage || _appImage is null || AppImageArch() is null)
                return false;
            var dir = Path.GetDirectoryName(_appImage);
            // access(2) on the folder: the new file is created there and renamed over the old one.
            return dir is not null && File.Exists(_appImage) && Access(dir, W_OK | X_OK) == 0;
        }
    }

    private string UpdateCheckFile => Path.Combine(_configDir, "update-check");

    public bool AutoCheck
    {
        get
        {
            try
            {
                return File.ReadAllText(UpdateCheckFile).Trim() != "off";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return true; // not set: on
            }
        }
        set
        {
            NucleoDrivePaths.EnsurePrivateDir(_configDir);
            File.WriteAllText(UpdateCheckFile, value ? "on\n" : "off\n");
        }
    }

    public async Task<AppRelease?> FindNewerAsync(CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var response = await _http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null; // nothing released yet
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var release = Parse(json.RootElement, AppImageArch());
            return release is not null && release.Version > Current ? release : null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new AppUpdateException("Couldn't reach GitHub: " + FirstLine(e.Message), e);
        }
    }

    /// <summary>A release from the GitHub API, or null for a draft, a pre-release or a tag that isn't a version.</summary>
    public static AppRelease? Parse(JsonElement release, string? arch)
    {
        if (Flag(release, "draft") || Flag(release, "prerelease") ||
            !release.TryGetProperty("tag_name", out var tagElement) || tagElement.GetString() is not { } tag ||
            ParseTag(tag) is not { } version)
            return null;
        var page = release.TryGetProperty("html_url", out var html) && Uri.TryCreate(html.GetString(), UriKind.Absolute, out var p) &&
                   p.Scheme == Uri.UriSchemeHttps && p.Host == "github.com"
            ? p
            : ReleasesPage;
        var assets = new Dictionary<string, Uri>(StringComparer.Ordinal);
        if (release.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var asset in list.EnumerateArray())
                if (asset.TryGetProperty("name", out var name) && name.GetString() is { } n &&
                    asset.TryGetProperty("browser_download_url", out var url) &&
                    Uri.TryCreate(url.GetString(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                    assets[n] = uri;
        // package.sh names it nucleodrive-<version>-<arch>.AppImage, with the tag's version.
        var appImageName = arch is null ? null : $"nucleodrive-{tag[1..]}-{arch}.AppImage";
        var appImageUrl = appImageName is null ? null : assets.GetValueOrDefault(appImageName);
        return new AppRelease(version, tag, page, appImageUrl is null ? null : appImageName, appImageUrl, assets.GetValueOrDefault(ChecksumsName));
    }

    /// <summary>"v1.2.3" → 1.2.3. Tags with a suffix (v1.0.0-beta.1) are pre-releases and don't count.</summary>
    public static Version? ParseTag(string tag) =>
        tag.Length > 1 && tag[0] == 'v' && Version.TryParse(tag[1..], out var v) && v.Build >= 0 && v.Revision < 0 ? v : null;

    /// <summary>The hash for <paramref name="file"/> from a sha256sum listing.</summary>
    public static string? FindHash(string checksums, string file)
    {
        foreach (var line in checksums.Split('\n'))
        {
            var parts = line.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[1].TrimStart('*') == file && parts[0].Length == 64 && parts[0].All(char.IsAsciiHexDigit))
                return parts[0].ToLowerInvariant();
        }
        return null;
    }

    public async Task InstallAsync(AppRelease release, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (!CanInstall || _appImage is null)
            throw new AppUpdateException("This copy of NucleoDrive can't update itself. Download the new version from GitHub.");
        if (release.AppImageUrl is null || release.AppImageName is null)
            throw new AppUpdateException($"NucleoDrive {release.Version.ToString(3)} has no AppImage for this computer.");
        if (release.ChecksumsUrl is null)
            throw new AppUpdateException($"The release has no {ChecksumsName}, so the download can't be checked.");

        var download = _appImage + ".download";
        try
        {
            progress?.Report("Checking the release…");
            var expected = FindHash(await _http.GetStringAsync(release.ChecksumsUrl, ct), release.AppImageName)
                           ?? throw new AppUpdateException($"{ChecksumsName} doesn't list {release.AppImageName}.");

            progress?.Report($"Downloading NucleoDrive {release.Version.ToString(3)}…");
            string actual;
            await using (var file = new FileStream(download, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16, useAsync: true))
            {
                using var response = await _http.GetAsync(release.AppImageUrl, HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();
                await using (var body = await response.Content.ReadAsStreamAsync(ct))
                    await body.CopyToAsync(file, ct);
                file.Position = 0;
                actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct));
            }
            if (actual != expected)
                throw new AppUpdateException("The download doesn't match the release's checksum, so it wasn't installed.");

            File.SetUnixFileMode(download, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                           UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            // The running AppImage stays mounted from the old file, which lives on until it's closed.
            File.Move(download, _appImage, overwrite: true);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException ||
                                  e is TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new AppUpdateException("The update didn't complete: " + FirstLine(e.Message), e);
        }
        finally
        {
            try
            {
                File.Delete(download);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    public async Task RestartAsync(bool trayMode, bool showWindow)
    {
        if (_appImage is null)
            return;
        if (ServiceRunsThisAppImage())
            await _systemctl(["try-restart", StartupSettings.ServiceName]);
        List<string> args = [WaitForArgument, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        if (trayMode)
            args.Add("--tray");
        if (trayMode && showWindow)
            args.Add("--show");
        _launch(_appImage, args);
    }

    /// <summary>The user unit the AppImage writes (AppRun) runs <c>"$APPIMAGE" daemon</c>.</summary>
    private bool ServiceRunsThisAppImage()
    {
        try
        {
            return File.ReadAllText(Path.Combine(_systemdUserDir, StartupSettings.ServiceName)).Contains($"ExecStart=\"{_appImage}\" daemon");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>At startup: wait (up to 30 s) for the version that started this one to exit.</summary>
    public static void WaitForPreviousInstance(IReadOnlyList<string> args)
    {
        var i = args.ToList().IndexOf(WaitForArgument);
        if (i < 0 || i + 1 >= args.Count || !int.TryParse(args[i + 1], out var pid))
            return;
        try
        {
            using var previous = Process.GetProcessById(pid);
            previous.WaitForExit(TimeSpan.FromSeconds(30));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            // already gone
        }
    }

    /// <summary>The architecture in AppImage file names for this machine, or null if there's no AppImage for it.</summary>
    public static string? AppImageArch() => RuntimeInformation.OSArchitecture switch
    {
        Architecture.X64 => "x86_64",
        Architecture.Arm64 => "aarch64",
        _ => null,
    };

    private static void Launch(string file, IReadOnlyList<string> args)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var a in args)
            start.ArgumentList.Add(a);
        // AppRun put this AppImage's mount in front of XDG_DATA_DIRS; the new one adds its own.
        if (WithoutMount(Environment.GetEnvironmentVariable("XDG_DATA_DIRS"), Environment.GetEnvironmentVariable("APPDIR")) is { } dirs)
            start.Environment["XDG_DATA_DIRS"] = dirs;
        try
        {
            Process.Start(start)?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new AppUpdateException("Couldn't start the new version: " + e.Message, e);
        }
    }

    /// <summary><paramref name="dataDirs"/> without the entries inside <paramref name="mount"/>, or null if there's nothing to remove.</summary>
    public static string? WithoutMount(string? dataDirs, string? mount)
    {
        if (string.IsNullOrEmpty(dataDirs) || string.IsNullOrEmpty(mount))
            return null;
        var prefix = mount.TrimEnd('/') + "/";
        var kept = dataDirs.Split(':').Where(d => d != mount && !d.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        return kept.Length == dataDirs.Split(':').Length ? null : string.Join(':', kept);
    }

    /// <summary>
    /// First thing at startup: files this process inherited stay open for it, but aren't passed on to programs it
    /// starts. The AppImage runtime hands its children a handle on its mount (fd 1023); passed on, it would keep
    /// the mount, and the old runtime, alive after an update restarts NucleoDrive, or after xdg-open starts a browser.
    /// </summary>
    public static void KeepInheritedFilesToThisProcess()
    {
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries("/proc/self/fd"))
                if (int.TryParse(Path.GetFileName(entry), out var fd) && fd > 2)
                {
                    var flags = Fcntl(fd, F_GETFD, 0);
                    if (flags >= 0 && (flags & FD_CLOEXEC) == 0)
                        Fcntl(fd, F_SETFD, flags | FD_CLOEXEC);
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // no /proc: nothing to do
        }
    }

    private const int F_GETFD = 1, F_SETFD = 2, FD_CLOEXEC = 1;

    [LibraryImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    private static partial int Fcntl(int fd, int cmd, int arg);

    private static async Task<int> SystemctlAsync(string[] args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("systemctl", ["--user", .. args])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            await Task.WhenAll(p.StandardOutput.ReadToEndAsync(timeout.Token), p.StandardError.ReadToEndAsync(timeout.Token));
            await p.WaitForExitAsync(timeout.Token);
            return p.ExitCode;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            return -1;
        }
    }

    private static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>0.3.1 and 0.3.1.0 are the same version.</summary>
    private static Version Normalized(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    private static string FirstLine(string s) => s.Split('\n', 2)[0].Trim();

    private const int W_OK = 2, X_OK = 1;

    [LibraryImport("libc", EntryPoint = "access", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Access(string path, int mode);
}
