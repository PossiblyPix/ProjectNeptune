// Project Neptune launcher: the page's messages go to the launcher or the save manager.
// Messages to the page are built as JsonObject, which needs no reflection (Native AOT).
using System.Text.Json.Nodes;

namespace Neptune;

sealed class App
{
    public const string Title = "Project Neptune VI";
    public const string Page = "index.html";

    readonly IDesktopHost host;
    readonly bool test;
    readonly SaveManager saves;
    readonly Launch launch;

    // the launcher's own settings and browser data, apart from the save manager's
    public string ProfileDirectory { get; }

    public App(IDesktopHost host, bool test, string? saveDirectory)
    {
        this.host = host;
        this.test = test;
        var local = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? AppPaths.LocalData
            : (Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } x ? x
               : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share"));
        ProfileDirectory = Path.Combine(local, "ProjectNeptune" + (test ? "-test" : ""));
        Directory.CreateDirectory(ProfileDirectory);
        saves = new SaveManager(host, test, saveDirectory);
        launch = new Launch(this, ProfileDirectory);
    }

    public void Post(JsonObject message) => host.Post(message.ToJsonString());
    // what processes print, without the color codes some of them write (shown as "[2m" text otherwise)
    static readonly System.Text.RegularExpressions.Regex Ansi = new(@"\x1B\[[0-9;?]*[A-Za-z]");
    public void Out(string text, string? kind = null) => Post(new JsonObject { ["type"] = "out", ["text"] = Ansi.Replace(text, ""), ["kind"] = kind });
    public IDesktopHost Host => host;

    public void OnMessage(string raw)
    {
        JsonObject m;
        try { m = JsonNode.Parse(raw)!.AsObject(); } catch { return; }
        var cmd = (string?)m["cmd"] ?? "";
        try
        {
            switch (cmd)
            {
                case "init":
                    Post(new JsonObject { ["type"] = "app", ["title"] = Title, ["test"] = test, ["os"] = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux", ["frame"] = host.CustomFrame,
                        ["release"] = launch.ReleaseInfo() });
                    launch.SendSettings();
                    return;
            }
            if (cmd.StartsWith("win.")) { host.Window(cmd[4..]); return; }
            if (cmd.StartsWith("launch.")) { launch.OnMessage(cmd[7..], m); return; }
        }
        catch (Exception e) { Out($"\n{e.Message}\n", "bad"); return; }
        saves.OnMessage(raw);
    }

    public Launch Launcher => launch;
}

// Where the launcher's own files are. Windows and Linux: beside the executable. macOS, started from its .app:
// the page, the icon and the starter saves are the bundle's resources, and "beside the launcher" (a release's
// victory.exe, a source tree's build) means beside the .app.
static class AppPaths
{
    static readonly string exeDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
    public static readonly bool MacBundle = OperatingSystem.IsMacOS() && exeDir.EndsWith(".app/Contents/MacOS", StringComparison.Ordinal);
    // ui, saves, team-saves, neptune.ico
    public static readonly string Resources = MacBundle ? Path.GetFullPath(Path.Combine(exeDir, "..", "Resources")) : exeDir;
    // the folder the launcher is in, as a release is laid out: victory.exe beside it
    public static readonly string Home = MacBundle ? Path.GetFullPath(Path.Combine(exeDir, "..", "..", "..")) : exeDir;
    // the player's own data folder, as %LOCALAPPDATA% is on Windows (macOS: ~/Library/Application Support)
    public static string LocalData => OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support")
        : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
}
