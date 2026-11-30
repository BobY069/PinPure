using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace PinPure;

internal static class AutoLaunch
{
    private const string WatcherMutex = @"Local\PureRefPinterest.PortableWatcher";
    private static string StartupLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "PureRef Pinterest Portable Auto-start.lnk");

    public static bool Install(bool replaceExisting = false)
    {
        string executable = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot find PinPure.exe.");
        var shellType = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(StartupLink);
            try
            {
                if (File.Exists(StartupLink))
                {
                    bool sameTarget = string.Equals((string)link.TargetPath, executable, StringComparison.OrdinalIgnoreCase);
                    if (!sameTarget && !replaceExisting) return false;
                    if (sameTarget && (string)link.Arguments == "--watch") return true;
                }
                link.TargetPath = executable;
                link.Arguments = "--watch";
                link.WorkingDirectory = Path.GetDirectoryName(executable)!;
                link.Save();
                return true;
            }
            finally { Marshal.FinalReleaseComObject((object)link); }
        }
        finally { Marshal.FinalReleaseComObject((object)shell); }
    }

    public static void StartWatcher() => Program.Launch(Environment.ProcessPath!, "--watch-active")?.Dispose();
    public static void Uninstall() => File.Delete(StartupLink);
    public static bool IsInstalled() => File.Exists(StartupLink);

    public static int Watch(SettingsStore settings, bool retry)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        do
        {
            using var instance = new Mutex(false, WatcherMutex, out bool first);
            if (first)
            {
                WatchWindows(settings);
                return 0;
            }
            if (!retry || !settings.AutoOpen || !IsInstalled()) return 0;
            Thread.Sleep(100);
        } while (DateTime.UtcNow < deadline);
        return 0;
    }

    private static void WatchWindows(SettingsStore settings)
    {
        nint previous = 0;
        while (settings.AutoOpen && IsInstalled())
        {
            nint current = DockController.FindTarget(settings.PureRefPath)?.Handle ?? 0;
            if (current != 0 && current != previous)
            {
                if (Mutex.TryOpenExisting(SettingsStore.CompanionMutex, out var companion))
                    companion.Dispose();
                else
                {
                    try { using var process = Program.Launch(Environment.ProcessPath!, "--from-watcher"); }
                    catch (Win32Exception) { current = 0; }
                }
            }
            previous = current;
            Thread.Sleep(600);
        }
    }
}
