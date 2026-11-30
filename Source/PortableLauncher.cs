using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("PinPure")]
[assembly: AssemblyDescription("Portable Pinterest companion for PureRef")]
[assembly: AssemblyVersion("1.0.0.0")]

internal static class PortableLauncher
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PureRefPinterest", "PureRef.path");
    private static readonly string StartupShortcut = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), "PureRef Pinterest Portable Auto-start.lnk");
    private static readonly string AutoOpenDisabled = Path.Combine(
        Path.GetDirectoryName(SettingsPath), "PortableAutoOpen.disabled");
    private const string CompanionMutex = @"Local\PureRefPinterest.Companion";
    private static readonly string[] SdkFiles =
    {
        "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Wpf.dll",
        "WebView2Loader.dll", "LICENSE.txt", "NOTICE.txt"
    };

    [STAThread]
    private static int Main(string[] args)
    {
        bool selfTest = args.Length == 1 && args[0] == "--self-test";
        bool alreadyOpen = args.Length == 1 && args[0] == "--watch-active";
        bool watch = alreadyOpen || (args.Length == 1 && args[0] == "--watch");
        bool fromWatcher = args.Length == 1 && args[0] == "--from-watcher";

        string folder = Path.Combine(Path.GetTempPath(), "PureRefPinterest-" + Guid.NewGuid().ToString("N"));
        string sdk = Path.Combine(folder, "webview2");
        string script = Path.Combine(folder, "PureRef Pinterest.ps1");
        string aboutImage = Path.Combine(folder, "About.png");
        try
        {
            if (watch)
                return WatchPureRef(alreadyOpen);
            if (fromWatcher && !AutoOpenIsEnabled())
                return 0;

            string pureRef = ReadPath();
            if (!selfTest && !fromWatcher)
            {
                if (pureRef == null)
                {
                    pureRef = FindPureRef() ?? BrowseForPureRef();
                    if (pureRef == null)
                        return 0;
                    Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                    File.WriteAllText(SettingsPath, pureRef);
                }
                if (!PureRefIsRunning(pureRef))
                    Process.Start(new ProcessStartInfo(pureRef)
                        { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(pureRef) });
            }
            else if (!PureRefIsRunning(selfTest ? null : pureRef))
                return 1;

            Directory.CreateDirectory(sdk);
            Extract("companion", script);
            Extract("about", aboutImage);
            foreach (string file in SdkFiles)
                Extract(file, Path.Combine(sdk, file));

            string powershell = Path.Combine(Environment.SystemDirectory,
                @"WindowsPowerShell\v1.0\powershell.exe");
            var start = new ProcessStartInfo(powershell)
            {
                Arguments = "-NoProfile -STA -ExecutionPolicy Bypass -File \"" + script + "\" -Portable"
                            + (selfTest ? " -OfflineTest" : ""),
                WorkingDirectory = folder,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            start.EnvironmentVariables["PUREREF_PINTEREST_EXE"] = Application.ExecutablePath;
            using (Process child = Process.Start(start))
            {
                child.WaitForExit();
                if (child.ExitCode != 0 && !selfTest)
                    MessageBox.Show("The companion could not start. Check for the Microsoft Edge WebView2 Runtime.",
                                    "PinPure");
                return child.ExitCode;
            }
        }
        catch (Exception error)
        {
            if (!selfTest && !watch && !fromWatcher)
                MessageBox.Show("Could not start the companion.\n\n" + error.Message, "PinPure");
            return 1;
        }
        finally
        {
            try
            {
                File.Delete(script);
                File.Delete(aboutImage);
                if (Directory.Exists(sdk))
                {
                    foreach (string file in SdkFiles)
                        File.Delete(Path.Combine(sdk, file));
                    Directory.Delete(sdk);
                }
                if (Directory.Exists(folder))
                    Directory.Delete(folder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static bool IsPureRefPath(string path)
    {
        return !String.IsNullOrWhiteSpace(path) && File.Exists(path) &&
            String.Equals(Path.GetFileName(path), "PureRef.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadPath()
    {
        string path = File.Exists(SettingsPath) ? File.ReadAllText(SettingsPath).Trim() : null;
        return IsPureRefPath(path) ? path : null;
    }

    private static string FindPureRef()
    {
        foreach (Process process in Process.GetProcessesByName("PureRef"))
        {
            using (process)
            {
                try
                {
                    string path = process.MainModule.FileName;
                    if (IsPureRefPath(path))
                        return path;
                }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
            }
        }
        const string appPaths = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\PureRef.exe";
        foreach (RegistryKey root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            using (RegistryKey key = root.OpenSubKey(appPaths))
            {
                string path = key == null ? null : key.GetValue(null) as string;
                if (IsPureRefPath(path))
                    return path;
            }
        string standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PureRef", "PureRef.exe");
        return IsPureRefPath(standard) ? standard : null;
    }

    private static string BrowseForPureRef()
    {
        using (var dialog = new OpenFileDialog
        {
            Title = "Locate PureRef.exe",
            Filter = "PureRef (PureRef.exe)|PureRef.exe",
            CheckFileExists = true,
            FileName = "PureRef.exe"
        })
        {
            return dialog.ShowDialog() == DialogResult.OK && IsPureRefPath(dialog.FileName) ? dialog.FileName : null;
        }
    }

    private static bool PureRefIsRunning(string selectedPath)
    {
        foreach (Process process in Process.GetProcessesByName("PureRef"))
        {
            using (process)
            {
                if (selectedPath == null)
                    return true;
                try
                {
                    if (String.Equals(selectedPath, process.MainModule.FileName, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
            }
        }
        return false;
    }

    private static bool AutoOpenIsEnabled()
    {
        return !File.Exists(AutoOpenDisabled) && File.Exists(StartupShortcut);
    }

    private static int WatchPureRef(bool alreadyOpen)
    {
        // An earlier watcher can still be exiting after the checkbox was cleared.
        var wait = Stopwatch.StartNew();
        while (AutoOpenIsEnabled())
        {
            bool first;
            using (var singleton = new Mutex(false, @"Local\PureRefPinterest.PortableWatcher", out first))
            {
                if (first)
                    return WatchPureRefWindows(alreadyOpen);
            }
            if (!alreadyOpen || wait.ElapsedMilliseconds >= 2000)
                break;
            Thread.Sleep(100);
        }
        return 0;
    }

    private static int WatchPureRefWindows(bool alreadyOpen)
    {
        var previous = alreadyOpen && CompanionIsRunning()
            ? FindPureRefWindows(ReadPath()) : new HashSet<IntPtr>();
        while (AutoOpenIsEnabled())
        {
            string pureRef = ReadPath();
            var windows = FindPureRefWindows(pureRef);
            if (!windows.IsSubsetOf(previous) && !CompanionIsRunning() && AutoOpenIsEnabled())
            {
                try { using (Process started = Process.Start(Application.ExecutablePath, "--from-watcher")) { } }
                catch (System.ComponentModel.Win32Exception) { }
            }
            previous = windows;
            Thread.Sleep(600);
        }
        return 0;
    }

    private static bool CompanionIsRunning()
    {
        Mutex mutex;
        if (!Mutex.TryOpenExisting(CompanionMutex, out mutex))
            return false;
        mutex.Dispose();
        return true;
    }

    private delegate bool WindowCallback(IntPtr hwnd, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    private static HashSet<IntPtr> FindPureRefWindows(string selectedPath)
    {
        var windows = new HashSet<IntPtr>();
        if (selectedPath == null)
            return windows;

        var ids = new HashSet<uint>();
        foreach (Process process in Process.GetProcessesByName("PureRef"))
        {
            using (process)
            {
                try
                {
                    if (String.Equals(selectedPath, process.MainModule.FileName, StringComparison.OrdinalIgnoreCase))
                        ids.Add((uint)process.Id);
                }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
            }
        }
        if (ids.Count == 0)
            return windows;

        EnumWindows((hwnd, unused) =>
        {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            NativeRect rect;
            if (ids.Contains(pid) && IsWindowVisible(hwnd) && GetWindow(hwnd, 4) == IntPtr.Zero &&
                GetWindowRect(hwnd, out rect) && rect.Right - rect.Left >= 80 && rect.Bottom - rect.Top >= 80)
                windows.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    private static void Extract(string resourceName, string destination)
    {
        using (Stream input = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
        {
            if (input == null)
                throw new InvalidDataException("Missing bundled file: " + resourceName);
            using (FileStream output = File.Create(destination))
                input.CopyTo(output);
        }
    }
}
