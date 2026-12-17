using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace PinPure;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args is ["--self-test"]) return ParityCheck.Run();
            if (args is ["--comparison", var pid, var profile, var report])
            {
                _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                return ParityCheck.Compare(int.Parse(pid), profile, report);
            }
            var settings = SettingsStore.ForRuntime();
            if (args is ["--watch"] or ["--watch-active"]) return AutoLaunch.Watch(settings, args[0] == "--watch-active");
            bool fromWatcher = args is ["--from-watcher"];
            if (fromWatcher && !settings.AutoOpen) return 0;

            using var instance = new Mutex(false, settings.CompanionMutex, out bool first);
            if (!first) return 0;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            PureRefDock.SetCurrentProcessExplicitAppUserModelID("PureRefPinterest.Companion");

            if (!fromWatcher)
            {
                string? path = settings.PureRefPath ?? FindPureRef() ?? BrowseForPureRef();
                if (path == null) return 0;
                settings.SavePureRef(path);
                if (!PureRefIsRunning(path)) LaunchExecutable(path)?.Dispose();
                if (settings.AutoOpen)
                {
                    try { if (AutoLaunch.Install(settings)) AutoLaunch.StartWatcher(); }
                    catch (Exception error) { Trace.TraceWarning("Could not start the PureRef watcher. {0}", error.Message); }
                }
            }
            using var panel = new PanelWindow(settings);
            panel.Closed += (_, _) => app.Shutdown();
            panel.Start();
            return app.Run();
        }
        catch (Exception error)
        {
            // Keep only the latest failure's call stack, without messages or URLs.
            try
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "PinPure-last-error.log"),
                    $"{DateTime.UtcNow:O} {error.GetType().Name}\n{error.GetBaseException().StackTrace}");
            }
            catch (Exception logError) when (logError is IOException or UnauthorizedAccessException) { }
            MessageBox.Show(error.Message, "PinPure", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }

    internal static Process? LaunchExecutable(string path, string arguments = "") =>
        Process.Start(new ProcessStartInfo(path, arguments) { UseShellExecute = false });

    internal static Process? Launch(string path, string arguments = "") =>
        Process.Start(new ProcessStartInfo(path, arguments) { UseShellExecute = true });

    internal static string? BrowseForPureRef(Window? owner = null, string? current = null)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Locate PureRef.exe", Filter = "PureRef executable (PureRef.exe)|PureRef.exe",
            FileName = "PureRef.exe", InitialDirectory = Path.GetDirectoryName(current) ?? ""
        };
        bool? result = owner == null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        if (result != true) return null;
        return SettingsStore.IsPureRef(dialog.FileName) ? dialog.FileName :
            throw new ArgumentException("Choose the PureRef.exe file.");
    }

    private static bool PureRefIsRunning(string selectedPath)
    {
        bool running = false;
        foreach (var process in Process.GetProcessesByName("PureRef"))
        {
            using (process)
            {
                try { running |= string.Equals(process.MainModule?.FileName, selectedPath, StringComparison.OrdinalIgnoreCase); }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
            }
        }
        return running;
    }

    private static string? FindPureRef()
    {
        foreach (var process in Process.GetProcessesByName("PureRef"))
        {
            using (process)
            {
                try { if (process.MainModule?.FileName is { } path && SettingsStore.IsPureRef(path)) return path; }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
            }
        }
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\PureRef.exe");
            if (key?.GetValue(null) is string path && SettingsStore.IsPureRef(path)) return path;
        }
        var standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PureRef", "PureRef.exe");
        return SettingsStore.IsPureRef(standard) ? standard : null;
    }
}
