using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NucleoDrive.Ipc;

namespace NucleoDrive.App.Services;

/// <summary>Tray icon (StatusNotifierItem on Linux) mirroring the daemon status. Port of tray.py.</summary>
public sealed class TrayController : IDisposable
{
    private readonly IDaemonControl _daemon;
    private readonly TrayIcon _icon;
    private readonly NativeMenuItem _status = new() { IsEnabled = false };
    private readonly NativeMenuItem _lastSync = new() { IsEnabled = false };
    private readonly NativeMenuItem _syncNow = new("Sync now");
    private readonly NativeMenuItem _pause = new("Pause");
    private readonly NativeMenuItem _openSync = new("Open sync folder");
    private readonly NativeMenuItem _review = new("Review deletions…");
    private readonly NativeMenuItem _update = new();
    private readonly DispatcherTimer _clock;

    public TrayController(Application app, IDaemonControl daemon, Action showWindow, Action quit, Action<string> openFolder, Action showAbout,
        Action showSettings, Action showSync)
    {
        _daemon = daemon;
        _review.Click += (_, _) => showSync();
        _update.Click += (_, _) => showSettings();
        _openSync.Click += (_, _) =>
        {
            if (_daemon.Status.Sync is { LocalRoot.Length: > 0 } sync)
                openFolder(sync.LocalRoot);
        };
        var open = new NativeMenuItem("Open NucleoDrive");
        var settingsItem = new NativeMenuItem("Settings");
        settingsItem.Click += (_, _) => showSettings();
        var aboutItem = new NativeMenuItem("About NucleoDrive");
        aboutItem.Click += (_, _) => showAbout();
        var quitItem = new NativeMenuItem("Quit");
        open.Click += (_, _) => showWindow();
        quitItem.Click += (_, _) => quit();
        _syncNow.Click += async (_, _) => await Try(daemon.SyncNowAsync);
        _pause.Click += async (_, _) => await Try(TrayState.Menu(daemon.Status).PauseLabel == "Resume" ? daemon.ResumeAsync : daemon.PauseAsync);

        _icon = new TrayIcon
        {
            Icon = StatusIcons.For(DaemonState.Stopped),
            ToolTipText = "NucleoDrive",
            Menu = new NativeMenu { _status, _lastSync, new NativeMenuItemSeparator(), _syncNow, _pause, _openSync, open, settingsItem, new NativeMenuItemSeparator(), aboutItem, quitItem },
        };
        _icon.Clicked += (_, _) => showWindow();
        TrayIcon.SetIcons(app, [_icon]);

        daemon.StatusChanged += s => Dispatcher.UIThread.Post(() => Update(s));
        _clock = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => Update(_daemon.Status));
        _clock.Start();
        Update(daemon.Status);
    }

    private DaemonState? _shown;

    private void Update(DaemonStatus s)
    {
        var (state, message, last) = TrayState.Combine(s);
        if (_shown != state)
        {
            _icon.Icon = StatusIcons.For(state);
            _shown = state;
        }
        var tip = $"NucleoDrive – {message}";
        _icon.ToolTipText = tip.Length > 120 ? tip[..120] : tip;
        _status.Header = message.Length > 80 ? message[..80] + "…" : message;
        _lastSync.Header = "Last sync: " + Units.Ago(last);
        _openSync.IsEnabled = s.Sync is { Folders.Count: > 0 };
        var menu = TrayState.Menu(s);
        _syncNow.IsEnabled = menu.SyncNowEnabled;
        _pause.IsEnabled = menu.PauseEnabled;
        _pause.Header = menu.PauseLabel;

        // right under the status lines; added and removed rather than hidden (not every tray honours "visible")
        var items = _icon.Menu!.Items;
        if (menu.ReviewDeletions is { } label)
        {
            _review.Header = label;
            if (!items.Contains(_review))
                items.Insert(items.IndexOf(_lastSync) + 1, _review);
        }
        else
        {
            items.Remove(_review);
        }
    }

    /// <summary>"Update to NucleoDrive x.y.z…" above Settings while a newer version is out; null removes it.</summary>
    public void SetUpdate(string? label)
    {
        var items = _icon.Menu!.Items;
        if (label is null)
        {
            items.Remove(_update);
            return;
        }
        _update.Header = label;
        if (!items.Contains(_update))
            items.Insert(items.Count - 2, _update); // above About and Quit
    }

    private static async Task Try(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (DaemonException)
        {
            // the status (and icon) already show why
        }
    }

    public void Dispose()
    {
        _clock.Stop();
        _icon.Dispose();
    }
}

/// <summary>Tray icons per state: the icons install.sh generates (app icon + status dot, in
/// $XDG_DATA_HOME/nucleodrive/icons), or, if they're missing, a drawn coloured disc with a white cloud.</summary>
public static class StatusIcons
{
    private static readonly Dictionary<DaemonState, WindowIcon> Cache = [];

    public static string IconDir => Path.Combine(
        Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } d ? d
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share"),
        "nucleodrive", "icons");

    /// <summary>Where to look for icons: the user's folder (install.sh), then $XDG_DATA_DIRS
    /// (/usr/share/nucleodrive/icons from the .deb, or inside the AppImage).</summary>
    public static IEnumerable<string> IconDirs()
    {
        yield return IconDir;
        var dirs = Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } x ? x : "/usr/local/share:/usr/share";
        foreach (var dir in dirs.Split(':', StringSplitOptions.RemoveEmptyEntries))
            yield return Path.Combine(dir, "nucleodrive", "icons");
    }

    private static WindowIcon? Find(string file) => IconDirs().Select(d => Load(Path.Combine(d, file))).FirstOrDefault(i => i is not null);

    /// <summary>File name stem for a state: synced = idle, attention = sign in / confirm deletions.</summary>
    public static string NameFor(DaemonState state) => state switch
    {
        DaemonState.Idle => "idle",
        DaemonState.Syncing or DaemonState.Starting => "syncing",
        DaemonState.Paused => "paused",
        DaemonState.Error => "error",
        DaemonState.Login => "attention",
        _ => "stopped",
    };

    /// <summary>The app icon install.sh prepared (Proton's badge, if downloaded), or null.</summary>
    public static WindowIcon? InstalledAppIcon() => Find("app-256.png");

    /// <summary>The window icon: the installed one, else NucleoDrive's own; null without an image backend.</summary>
    public static WindowIcon? InstalledAppIconSafe()
    {
        try
        {
            return InstalledAppIcon() ?? new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://nucleodrive/Assets/nucleodrive.png")));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static WindowIcon? Load(string file)
    {
        try
        {
            return File.Exists(file) ? new WindowIcon(file) : null;
        }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    public static Color ColorFor(DaemonState state) => Color.Parse(state switch
    {
        DaemonState.Idle => "#3ba55d",
        DaemonState.Syncing or DaemonState.Starting => "#4a7fe0",
        DaemonState.Paused => "#9aa0a6",
        DaemonState.Error => "#d9534f",
        DaemonState.Login => "#e0a030",
        _ => "#5f6368", // not running
    });

    public static WindowIcon For(DaemonState state)
    {
        if (Cache.TryGetValue(state, out var icon))
            return icon;
        if (Find($"tray-{NameFor(state)}.png") is { } installed)
            return Cache[state] = installed;
        var color = new SolidColorBrush(ColorFor(state));
        var bmp = new RenderTargetBitmap(new PixelSize(64, 64));
        using (var ctx = bmp.CreateDrawingContext())
        {
            ctx.DrawEllipse(color, null, new Rect(4, 4, 56, 56));
            ctx.DrawGeometry(Brushes.White, null, Cloud); // NucleoDrive's cloud, as in the app icon
        }
        return Cache[state] = new WindowIcon(bmp);
    }

    /// <summary>The app icon's cloud, scaled into a 64×64 disc.</summary>
    private static readonly Geometry Cloud = StreamGeometry.Parse(
        "M21 43 C15 43 11 39 11 34 C11 29 15 26 19 25.5 C20.5 19 26 15 32 15 C38.5 15 43.5 19 44.5 25 " +
        "C49 25.5 53 29 53 34 C53 39 49 43 44 43 Z");
}
