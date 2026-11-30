param([Parameter(Mandatory)][string]$Candidate)
$ErrorActionPreference = 'Stop'
$Candidate = (Resolve-Path -LiteralPath $Candidate).Path
$profile = Join-Path $env:TEMP ('PinPure-audit-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $profile | Out-Null
$fixture = Join-Path $profile 'PureRef.exe'
$fixtureSource = @"
using System;
using System.Windows.Forms;

internal static class TestBoard
{
    [STAThread]
    private static void Main()
    {
        Application.Run(new Form { Text = "PinPure audit board", Width = 400, Height = 320,
            StartPosition = FormStartPosition.CenterScreen });
    }
}
"@
Add-Type -TypeDefinition $fixtureSource -ReferencedAssemblies 'System.Windows.Forms.dll' -OutputAssembly $fixture -OutputType WindowsApplication
[IO.File]::WriteAllText((Join-Path $profile 'PureRef.path'), $fixture)
$previous = $env:PINPURE_PREVIEW_PROFILE
$env:PINPURE_PREVIEW_PROFILE = $profile
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public static class PinPureProcessAudit
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Startup {
        public int Size;
        private IntPtr Reserved, Desktop, Title;
        private int X, Y, SizeX, SizeY, CountX, CountY, FillAttribute, Flags;
        private short ShowWindow, Reserved2Length;
        private IntPtr Reserved2, StandardInput, StandardOutput, StandardError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string path, StringBuilder command, IntPtr pa, IntPtr ta, bool inherit,
        int flags, IntPtr env, string directory, ref Startup startup, out ProcessInfo info);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WaitForDebugEvent(IntPtr debugEvent, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ContinueDebugEvent(int pid, int tid, uint status);
    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(IntPtr process, int exit);
    [DllImport("kernel32.dll")]
    private static extern bool DebugActiveProcessStop(int pid);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder image, ref int size);

    public sealed class Launch
    {
        public int Id { get; set; }
        public string Image { get; set; }
    }

    public static Launch[] Record(string executable, string arguments, int duration)
    {
        if (IntPtr.Size != 8) throw new PlatformNotSupportedException("Use x64 Windows PowerShell.");
        var startup = new Startup { Size = Marshal.SizeOf(typeof(Startup)) };
        ProcessInfo process;
        // DEBUG_PROCESS follows process creation even when a child exits before polling would see it.
        if (!CreateProcess(executable, new StringBuilder("\"" + executable + "\" " + arguments),
                IntPtr.Zero, IntPtr.Zero, false, 1, IntPtr.Zero, null, ref startup, out process))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        var list = new List<Launch>();
        var active = new Dictionary<int, IntPtr>();
        var buffer = Marshal.AllocHGlobal(256);
        try
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < duration)
            {
                if (!WaitForDebugEvent(buffer, 100)) continue;
                int code = Marshal.ReadInt32(buffer), pid = Marshal.ReadInt32(buffer, 4), tid = Marshal.ReadInt32(buffer, 8);
                uint status = 0x00010002;
                if (code == 3)
                {
                    IntPtr file = Marshal.ReadIntPtr(buffer, 16), handle = Marshal.ReadIntPtr(buffer, 24);
                    if (file != IntPtr.Zero) CloseHandle(file);
                    active[pid] = handle;
                    var name = new StringBuilder(32768);
                    int length = name.Capacity;
                    list.Add(new Launch { Id = pid, Image = QueryFullProcessImageName(handle, 0, name, ref length) ? name.ToString() : null });
                }
                if (code == 5) active.Remove(pid);
                if (code == 6)
                {
                    IntPtr file = Marshal.ReadIntPtr(buffer, 16);
                    if (file != IntPtr.Zero) CloseHandle(file);
                }
                if (code == 1)
                {
                    int exception = Marshal.ReadInt32(buffer, 16);
                    if (exception != unchecked((int)0x80000003) && exception != unchecked((int)0x80000004)) status = 0x80010001;
                }
                if (!ContinueDebugEvent(pid, tid, status)) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (active.Count == 0 && list.Count > 0) break;
            }
            return list.ToArray();
        }
        finally
        {
            // These process handles came from the isolated candidate's own debug session.
            foreach (var child in active) TerminateProcess(child.Value, 0);
            foreach (var child in active) DebugActiveProcessStop(child.Key);
            Marshal.FreeHGlobal(buffer);
            CloseHandle(process.Process);
            CloseHandle(process.Thread);
        }
    }
}
'@
try {
    $manual = [PinPureProcessAudit]::Record($Candidate, '', 8000)
    $shortcut = Join-Path $profile 'PureRef Pinterest Portable Auto-start.lnk'
    if (!(Test-Path -LiteralPath $shortcut)) { throw 'PinPure did not register the isolated Startup shortcut.' }
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut($shortcut)
    if ($link.TargetPath -ne $Candidate -or $link.Arguments -ne '--watch') { throw 'Startup shortcut does not target the native watcher.' }

    # Run the target and arguments exactly as stored in the Startup shortcut.
    if (@($manual | Where-Object Image -eq $fixture).Count -ne 1) { throw "Manual launch did not start the stand-in PureRef executable." }
    foreach ($event in $manual) {
        $process = Get-Process -Id $event.Id -ErrorAction SilentlyContinue
        if ($process) { $null = $process.WaitForExit(3000); $process.Dispose() }
    }
    $board = Start-Process -FilePath $fixture -PassThru
    try {
        $watcher = [PinPureProcessAudit]::Record($link.TargetPath, $link.Arguments, 8000)
        $browserProfile = Join-Path $profile "browser"
        $browserReport = Join-Path $profile "browser.json"
        $arguments = '--comparison {0} "{1}" "{2}"' -f $board.Id, $browserProfile, $browserReport
        $browser = [PinPureProcessAudit]::Record($Candidate, $arguments, 18000)
        if (!(Test-Path -LiteralPath ($browserReport + ".close-board"))) {
            $detail = if (Test-Path -LiteralPath $browserReport) { Get-Content -Raw -LiteralPath $browserReport }
            throw "Offline WebView2 feature checks did not finish under the process trace. $detail"
        }
    }
    finally {
        $board.Refresh()
        if (!$board.HasExited) { $null = $board.CloseMainWindow() }
        $board.Dispose()
    }
    foreach ($name in 'manual', 'watcher', 'browser') {
        $events = switch ($name) { manual { $manual }; watcher { $watcher }; browser { $browser } }
        if (@($events | Where-Object { !$_.Image -or [IO.Path]::GetFileName($_.Image) -in 'powershell.exe','pwsh.exe' }).Count) {
            $events | Format-Table Id,Image | Out-Host
            throw "PowerShell or an unidentified process was observed during $name startup."
        }
        if ($name -ne 'browser' -and @($events | Where-Object Image -eq $Candidate).Count -lt 2) {
            $events | Format-Table Id,Image | Out-Host
            throw "$name did not launch both native PinPure processes."
        }
        if ($name -eq 'browser' -and !@($events | Where-Object { [IO.Path]::GetFileName($_.Image) -eq 'msedgewebview2.exe' }).Count) {
            throw "The browser run did not record WebView2 startup."
        }
        $events | Select-Object @{n='Scenario';e={$name}}, Id, Image
    }
} finally {
    $env:PINPURE_PREVIEW_PROFILE = $previous
}
