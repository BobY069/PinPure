param([switch]$Test, [switch]$Inspect, [switch]$OfflineTest, [switch]$Portable)

$ErrorActionPreference = 'Stop'
if ($OfflineTest) { $Test = $true }
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Drawing, System.Net.Http
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class PureRefDock {
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MonitorInfo { public int Size; public Rect Bounds, Work; public int Flags; }
    public delegate bool WindowCallback(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint="SetWindowLongW")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("shell32.dll", CharSet=CharSet.Unicode)] public static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    public static bool IsLeftButtonDown() { return (GetAsyncKeyState(1) & 0x8000) != 0; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileInfo {
        public IntPtr Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attributes, out FileInfo info, uint size, uint flags);

    public static IntPtr GetSmallFileIcon(string path) {
        FileInfo info;
        return SHGetFileInfo(path, 0, out info, (uint)Marshal.SizeOf(typeof(FileInfo)), 0x101) == IntPtr.Zero
            ? IntPtr.Zero : info.Icon;
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int size);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int size);

    public static IntPtr Find(uint targetPid) {
        IntPtr best = IntPtr.Zero;
        long area = 0;
        EnumWindows((hwnd, data) => {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid != targetPid || !IsWindowVisible(hwnd) || GetWindow(hwnd, 4) != IntPtr.Zero) return true;
            Rect rect;
            if (!GetWindowRect(hwnd, out rect)) return true;
            long size = (long)(rect.Right - rect.Left) * (rect.Bottom - rect.Top);
            if (size > area) { best = hwnd; area = size; }
            return true;
        }, IntPtr.Zero);
        return best;
    }

    public static bool IsFromProcess(IntPtr hwnd, uint expected) {
        uint pid;
        GetWindowThreadProcessId(hwnd, out pid);
        return hwnd != IntPtr.Zero && pid == expected;
    }

    public static bool IsTopmost(IntPtr hwnd) {
        return (GetWindowLong(hwnd, -20) & 0x8) != 0;
    }

    public static void SetToolWindow(IntPtr hwnd) {
        const int ToolWindow = 0x80, AppWindow = 0x40000;
        int style = GetWindowLong(hwnd, -20);
        SetWindowLong(hwnd, -20, (style | ToolWindow) & ~AppWindow);
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x37);
    }

    public static bool IsToolWindow(IntPtr hwnd) {
        const int ToolWindow = 0x80, AppWindow = 0x40000;
        return (GetWindowLong(hwnd, -20) & (ToolWindow | AppWindow)) == ToolWindow;
    }

    public static bool IsSwitcherWindow(IntPtr hwnd) {
        const int ToolWindow = 0x80, AppWindow = 0x40000;
        return (GetWindowLong(hwnd, -20) & (ToolWindow | AppWindow)) == AppWindow
            && GetWindow(hwnd, 4) == IntPtr.Zero;
    }

    [ComImport, Guid("56FDF342-FD6D-11D0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface TaskbarList {
        [PreserveSig] int HrInit();
        [PreserveSig] int AddTab(IntPtr window);
        [PreserveSig] int DeleteTab(IntPtr window);
        [PreserveSig] int ActivateTab(IntPtr window);
        [PreserveSig] int SetActiveAlt(IntPtr window);
    }

    public static int RemoveTaskbarButton(IntPtr hwnd) {
        var clsid = new Guid("56FDF344-FD6D-11D0-958A-006097C9A090");
        TaskbarList taskbar = (TaskbarList)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid));
        try {
            int result = taskbar.HrInit();
            return result < 0 ? result : taskbar.DeleteTab(hwnd);
        } finally { Marshal.ReleaseComObject(taskbar); }
    }

    public static bool IsAbove(IntPtr upper, IntPtr lower) {
        for (IntPtr hwnd = GetWindow(lower, 3); hwnd != IntPtr.Zero; hwnd = GetWindow(hwnd, 3)) {
            if (hwnd == upper) return true;
        }
        return false;
    }

    public static void SuppressBorder(IntPtr hwnd) {
        uint none = 0xFFFFFFFE;
        DwmSetWindowAttribute(hwnd, 34, ref none, sizeof(uint));
    }

    public static Rect WorkArea(IntPtr hwnd) {
        var info = new MonitorInfo();
        info.Size = Marshal.SizeOf(typeof(MonitorInfo));
        GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info);
        return info.Work;
    }

    public static string ClassName(IntPtr hwnd) {
        var name = new System.Text.StringBuilder(256);
        GetClassName(hwnd, name, name.Capacity);
        return name.ToString();
    }

    public sealed class LocationWatcher : IDisposable {
        const uint LocationChange = 0x800B;
        delegate void WinEventProc(IntPtr hook, uint kind, IntPtr hwnd, int objectId, int childId, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventProc callback, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        readonly IntPtr window;
        readonly Action follow;
        readonly WinEventProc callback;
        IntPtr hook;
        bool busy;

        public LocationWatcher(IntPtr window, uint pid, Action follow) {
            this.window = window;
            this.follow = follow;
            callback = OnLocationChanged;
            hook = SetWinEventHook(LocationChange, LocationChange, IntPtr.Zero, callback, pid, 0, 0);
        }

        public bool Active { get { return hook != IntPtr.Zero; } }

        void OnLocationChanged(IntPtr ignored, uint kind, IntPtr hwnd, int objectId, int childId, uint thread, uint time) {
            if (!Active || busy || hwnd != window || objectId != 0 || childId != 0) return;
            busy = true;
            try { follow(); }
            finally { busy = false; }
        }

        public void Dispose() {
            if (!Active) return;
            UnhookWinEvent(hook);
            hook = IntPtr.Zero;
        }
    }
}
'@

function Find-PureRef {
    foreach ($process in (Get-Process -Name PureRef -ErrorAction SilentlyContinue | Sort-Object Id -Descending)) {
        $handle = [PureRefDock]::Find($process.Id)
        if ($handle -ne [IntPtr]::Zero) { return @{ Handle = $handle; Id = $process.Id } }
    }
}

if ($Inspect) {
    $target = Find-PureRef
    if (!$target) { throw 'No visible PureRef window was found.' }
    $rect = [PureRefDock+Rect]::new()
    [void][PureRefDock]::GetWindowRect($target.Handle, [ref]$rect)
    [pscustomobject]@{ Id = $target.Id; Class = [PureRefDock]::ClassName($target.Handle); Left = $rect.Left; Top = $rect.Top; Right = $rect.Right; Bottom = $rect.Bottom }
    return
}

$instance = $null
if (!$Test) {
    $firstInstance = $false
    $instance = [Threading.Mutex]::new($false, 'Local\PureRefPinterest.Companion', [ref]$firstInstance)
    if (!$firstInstance) { $instance.Dispose(); return }
}
[void][PureRefDock]::SetCurrentProcessExplicitAppUserModelID('PureRefPinterest.Companion')
$sdk = Join-Path $PSScriptRoot 'webview2'
foreach ($assembly in 'Core', 'Wpf') {
    Add-Type -Path (Join-Path $sdk "Microsoft.Web.WebView2.$assembly.dll")
}
$profileRoot = Join-Path $env:LOCALAPPDATA 'PureRefPinterest'
$cache = Join-Path $profileRoot 'Images'
[void][IO.Directory]::CreateDirectory($cache)

[xml]$layout = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Title="PinPure"
        Width="312" Height="640" MinWidth="28" MinHeight="28" WindowStyle="None" ResizeMode="NoResize"
        Background="#15171B" Foreground="#E8E9EC" ShowActivated="False" ShowInTaskbar="False" Topmost="True"
        FontFamily="Segoe UI">
  <Window.Resources>
    <Style x:Key="KeyboardFocusOutline">
      <Setter Property="Control.Template">
        <Setter.Value>
          <ControlTemplate>
            <Border BorderBrush="#8294AD" BorderThickness="1" CornerRadius="5"/>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style x:Key="DockOptionsMenu" TargetType="ContextMenu">
      <Setter Property="Foreground" Value="#E8E9EC"/>
      <Setter Property="FontFamily" Value="Segoe UI"/>
      <Setter Property="FontSize" Value="12"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="ContextMenu">
            <Border Background="#20242A" BorderBrush="#414955" BorderThickness="1" CornerRadius="9" Padding="5" MinWidth="202">
              <StackPanel IsItemsHost="True" KeyboardNavigation.DirectionalNavigation="Cycle"/>
            </Border>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style x:Key="DockOption" TargetType="MenuItem">
      <Setter Property="Foreground" Value="#E8E9EC"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="MenuItem">
            <Grid x:Name="OptionRow" Background="Transparent" MinHeight="27">
              <Border x:Name="OptionHighlight" Background="#334052" CornerRadius="5" Opacity="0" IsHitTestVisible="False"/>
              <Border Padding="9,5">
              <Grid>
                <Grid.ColumnDefinitions>
                  <ColumnDefinition Width="21"/>
                  <ColumnDefinition Width="*"/>
                </Grid.ColumnDefinitions>
                <Border x:Name="CheckOutline" Width="13" Height="13" BorderThickness="1" CornerRadius="4"
                        BorderBrush="#738298" VerticalAlignment="Center" HorizontalAlignment="Left" Visibility="Hidden">
                  <TextBlock x:Name="CheckMark" Text="&#x2713;" FontSize="9" Foreground="#DAE7F8"
                             HorizontalAlignment="Center" VerticalAlignment="Center" Visibility="Hidden"/>
                </Border>
                <ContentPresenter Grid.Column="1" ContentSource="Header" VerticalAlignment="Center" RecognizesAccessKey="True"/>
              </Grid>
              </Border>
            </Grid>
            <ControlTemplate.Triggers>
              <Trigger Property="IsHighlighted" Value="True">
                <Trigger.EnterActions>
                  <BeginStoryboard>
                    <Storyboard><DoubleAnimation Storyboard.TargetName="OptionHighlight" Storyboard.TargetProperty="Opacity" To="1" Duration="0:0:0.08"/></Storyboard>
                  </BeginStoryboard>
                </Trigger.EnterActions>
                <Trigger.ExitActions>
                  <BeginStoryboard>
                    <Storyboard><DoubleAnimation Storyboard.TargetName="OptionHighlight" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.07"/></Storyboard>
                  </BeginStoryboard>
                </Trigger.ExitActions>
              </Trigger>
              <Trigger Property="IsCheckable" Value="True">
                <Setter TargetName="CheckOutline" Property="Visibility" Value="Visible"/>
              </Trigger>
              <Trigger Property="IsChecked" Value="True">
                <Setter TargetName="CheckOutline" Property="Background" Value="#4D6382"/>
                <Setter TargetName="CheckMark" Property="Visibility" Value="Visible"/>
              </Trigger>
              <Trigger Property="IsEnabled" Value="False">
                <Setter TargetName="OptionRow" Property="Opacity" Value=".48"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style TargetType="Thumb">
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Thumb">
            <Border Background="{TemplateBinding Background}"/>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style TargetType="Button">
      <Setter Property="Margin" Value="2"/>
      <Setter Property="Padding" Value="5,2"/>
      <Setter Property="FontSize" Value="11"/>
      <Setter Property="Background" Value="#23262C"/>
      <Setter Property="Foreground" Value="#E8E9EC"/>
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="FocusVisualStyle" Value="{StaticResource KeyboardFocusOutline}"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Border x:Name="ButtonFace" Background="{TemplateBinding Background}" CornerRadius="5"
                    BorderBrush="Transparent" BorderThickness="1">
              <Grid>
                <Border x:Name="ButtonHover" Background="#353941" CornerRadius="4" Opacity="0" IsHitTestVisible="False"/>
                <Border x:Name="ButtonPress" Background="#474C56" CornerRadius="4" Opacity="0" IsHitTestVisible="False"/>
                <Border Padding="{TemplateBinding Padding}">
                  <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" RecognizesAccessKey="True"/>
                </Border>
              </Grid>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True">
                <Trigger.EnterActions>
                  <BeginStoryboard>
                    <Storyboard><DoubleAnimation Storyboard.TargetName="ButtonHover" Storyboard.TargetProperty="Opacity" To="1" Duration="0:0:0.09"/></Storyboard>
                  </BeginStoryboard>
                </Trigger.EnterActions>
                <Trigger.ExitActions>
                  <BeginStoryboard>
                    <Storyboard><DoubleAnimation Storyboard.TargetName="ButtonHover" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.09"/></Storyboard>
                  </BeginStoryboard>
                </Trigger.ExitActions>
              </Trigger>
              <Trigger Property="IsPressed" Value="True">
                <Trigger.EnterActions>
                  <BeginStoryboard>
                    <Storyboard><DoubleAnimation Storyboard.TargetName="ButtonPress" Storyboard.TargetProperty="Opacity" To="1" Duration="0:0:0.04"/></Storyboard>
                  </BeginStoryboard>
                </Trigger.EnterActions>
                <Trigger.ExitActions>
                  <BeginStoryboard>
                    <Storyboard><DoubleAnimation Storyboard.TargetName="ButtonPress" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.07"/></Storyboard>
                  </BeginStoryboard>
                </Trigger.ExitActions>
              </Trigger>
              <Trigger Property="IsEnabled" Value="False">
                <Setter TargetName="ButtonFace" Property="Opacity" Value=".45"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
  </Window.Resources>
  <DockPanel>
    <Thumb Name="LeftGrip" DockPanel.Dock="Left" Width="5" Background="#30333B" Cursor="SizeWE"/>
    <Thumb Name="RightGrip" DockPanel.Dock="Right" Width="5" Background="#30333B" Cursor="SizeWE" Visibility="Collapsed"/>
    <Thumb Name="TopGrip" DockPanel.Dock="Top" Height="5" Background="#30333B" Cursor="SizeNS" Visibility="Collapsed"/>
    <Thumb Name="BottomGrip" DockPanel.Dock="Bottom" Height="5" Background="#30333B" Cursor="SizeNS" Visibility="Collapsed"/>
    <DockPanel Name="TopCornerStrip" DockPanel.Dock="Top" Height="10" Visibility="Collapsed">
      <Thumb Name="TopCorner" Width="14" HorizontalAlignment="Right" Background="#515660" Cursor="SizeNESW" ToolTip="Drag to resize width and height"/>
    </DockPanel>
    <DockPanel Name="BottomCornerStrip" DockPanel.Dock="Bottom" Height="10" Visibility="Collapsed">
      <Thumb Name="BottomCorner" Width="14" HorizontalAlignment="Right" Background="#515660" Cursor="SizeNWSE" ToolTip="Drag to resize width and height"/>
    </DockPanel>
    <StackPanel Name="DockControls" DockPanel.Dock="Top">
      <Button Name="CloseDock" Width="20" Height="20" Padding="0" Margin="3,3,3,0" Content="&#x00D7;"
              ToolTip="Close PinPure" AutomationProperties.Name="Close PinPure"/>
      <Button Name="Collapse" Width="20" Height="20" Padding="0" Margin="3" Content="&#x2212;"
              ToolTip="Hide Pinterest sidebar" AutomationProperties.Name="Hide Pinterest sidebar"/>
      <Button Name="AppLauncher" Width="20" Height="20" Padding="0" Margin="3,0,3,3"
              ToolTip="Open Deadlock" AutomationProperties.Name="Open Deadlock"/>
      <ScrollViewer Name="WebsiteList" MaxHeight="115" VerticalScrollBarVisibility="Hidden"
                    HorizontalScrollBarVisibility="Disabled" Visibility="Collapsed">
        <StackPanel Name="WebsiteButtons"/>
      </ScrollViewer>
    </StackPanel>
    <StackPanel Name="SidebarMenu" DockPanel.Dock="Top" Visibility="Collapsed">
      <DockPanel Margin="4">
        <Button Name="ClosePanel" DockPanel.Dock="Right" Content="X" ToolTip="Close sidebar"/>
      </DockPanel>
      <WrapPanel Name="Tools" Margin="4,0">
        <Button Name="Back" Content="Back"/>
        <Button Name="Home" Content="Pinterest"/>
        <Button Name="Stage" Content="Stage copied image"/>
        <Button Name="DragImage" Content="Drag into PureRef" IsEnabled="False" Cursor="SizeAll"/>
      </WrapPanel>
      <TextBlock Name="Status" Margin="8,2,8,8" TextWrapping="Wrap"/>
    </StackPanel>
    <DockPanel Name="LoadNotice" DockPanel.Dock="Top" Background="#23262C" Visibility="Collapsed">
      <Button Name="RetryPage" DockPanel.Dock="Right" Content="Reload" Visibility="Collapsed"/>
      <TextBlock Name="LoadText" Margin="6,5" TextWrapping="Wrap"/>
    </DockPanel>
    <ContentControl Name="BrowserHost" HorizontalContentAlignment="Stretch" VerticalContentAlignment="Stretch"/>
  </DockPanel>
</Window>
'@
$window = [Windows.Markup.XamlReader]::Load([Xml.XmlNodeReader]::new($layout))
$dockControls = $window.FindName('DockControls')
$collapseButton = $window.FindName('Collapse')
$closeDockButton = $window.FindName('CloseDock')
$appLauncherButton = $window.FindName('AppLauncher')
$websiteList = $window.FindName('WebsiteList')
$websiteButtons = $window.FindName('WebsiteButtons')
$buttonStyle = $window.FindResource([Windows.Controls.Button])
$collapseButton.Style = $buttonStyle
$closeDockButton.Style = $buttonStyle
$appLauncherButton.Style = $buttonStyle
$launcherApps = [Collections.Generic.List[object]]::new()
$shortcutFile = Join-Path $profileRoot 'Shortcuts.json'
$websiteFile = Join-Path $profileRoot 'Websites.json'
$savedWebsites = [Collections.Generic.List[Uri]]::new()
$pinterestPage = [Uri]::new('https://www.pinterest.com/')
if ($Test -and $Portable) { $shortcutFile = Join-Path $env:TEMP ("pure-ref-shortcuts-$([Guid]::NewGuid()).json") }
if ($Test -and $Portable) { $websiteFile = "$shortcutFile.websites" }
if (!$Portable) {
    $launcherApps.Add(@{ Name = 'Deadlock'; Executable = 'D:\SteamLibrary\steamapps\common\Deadlock\game\bin\win64\deadlock.exe'; Start = 'steam://rungameid/1422450' })
    $spotifyPath = Join-Path $env:APPDATA 'Spotify\Spotify.exe'
    $launcherApps.Add(@{ Name = 'Spotify'; Executable = $spotifyPath; Start = $spotifyPath })
} elseif (!$Test -and [IO.File]::Exists($shortcutFile)) {
    try {
        $savedPaths = [IO.File]::ReadAllText($shortcutFile) | ConvertFrom-Json
        foreach ($path in $savedPaths) {
            if ($path -is [string] -and ![string]::IsNullOrWhiteSpace($path)) {
                $launcherApps.Add(@{ Name = [IO.Path]::GetFileNameWithoutExtension($path); Executable = $path; Start = $path })
            }
        }
    } catch { Write-Warning "Could not load the saved shortcuts. $($_.Exception.Message)" }
}
$launcher = @{ Index = 0 }

function Read-FileIcon([string]$path) {
    if (![IO.File]::Exists($path)) { return }
    $icon = [PureRefDock]::GetSmallFileIcon($path)
    if ($icon -eq [IntPtr]::Zero) { return }
    try {
        $bitmap = [Windows.Interop.Imaging]::CreateBitmapSourceFromHIcon(
            $icon, [Windows.Int32Rect]::Empty, [Windows.Media.Imaging.BitmapSizeOptions]::FromWidthAndHeight(16, 16))
        $bitmap.Freeze()
        return $bitmap
    } finally { [void][PureRefDock]::DestroyIcon($icon) }
}

function Update-AppLauncher {
    $appLauncherButton.Visibility = if ($launcherApps.Count) { 'Visible' } else { 'Collapsed' }
    $baseHeight = if ($launcherApps.Count) { 74 } else { 50 }
    $controls.Height = $baseHeight + [Math]::Min(5, $savedWebsites.Count) * 23
    if (!$launcherApps.Count) { return }
    $app = $launcherApps[$launcher.Index]
    if (!$app.ContainsKey('Icon')) {
        try { $app.Icon = Read-FileIcon $app.Executable }
        catch { $app.Icon = $null }
    }
    if ($app.Icon) {
        $image = [Windows.Controls.Image]::new()
        $image.Source = $app.Icon
        $image.Width = 16
        $image.Height = 16
        $appLauncherButton.Content = $image
    } else {
        $appLauncherButton.Content = $app.Name.Substring(0, 1)
    }
    $appLauncherButton.ToolTip = "Open $($app.Name)`nRight-click to switch shortcuts"
    if ($Portable) { $appLauncherButton.ToolTip += "`nShift + right-click to remove this shortcut" }
    [Windows.Automation.AutomationProperties]::SetName($appLauncherButton, "Open $($app.Name)")
}
[void]$window.Content.Children.Remove($dockControls)
$controls = [Windows.Window]::new()
$controls.Title = $window.Title
$controls.WindowStyle = 'None'
$controls.ResizeMode = 'NoResize'
$controls.ShowActivated = $false
$controls.ShowInTaskbar = $true
$controls.Topmost = $true
$controls.Width = 28
$controls.Background = $window.Background
$controls.Content = $dockControls
Update-AppLauncher
$status = $window.FindName('Status')
$hostControl = $window.FindName('BrowserHost')
$loadNotice = $window.FindName('LoadNotice')
$loadText = $window.FindName('LoadText')
$retryPage = $window.FindName('RetryPage')
$dragButton = $window.FindName('DragImage')
$browser = [Microsoft.Web.WebView2.Wpf.WebView2]::new()
$browser.DefaultBackgroundColor = [Drawing.Color]::FromArgb(21, 23, 27)
$browser.ZoomFactor = 0.35
$settings = [Microsoft.Web.WebView2.Wpf.CoreWebView2CreationProperties]::new()
$settings.UserDataFolder = Join-Path $profileRoot 'Browser'
$browser.CreationProperties = $settings
$hostControl.Content = $browser
$hostControl.Visibility = 'Collapsed'
$window.Opacity = 0
$window.Left = -32000
$window.Top = -32000
$state = @{
    Width = $window.Width; Height = 260.0; SideHeight = $null; HorizontalWidth = $null
    Dock = 'Right'; Collapsed = $true; Panel = [IntPtr]::Zero; Target = $null
    LastBounds = ''; StagedFile = $null; DragStart = $null
    BrowserResult = $null; TestResult = $null; HiddenForTarget = $false; DarkModeTask = $null
    InactiveSince = $null; SuspendTask = $null; SuspendAttempted = $false; NextSearch = [datetime]::MinValue
    SleepVerified = $false; ActualDock = $null; DockOptions = @(); HiddenForSpace = $false
    Watcher = $null; LocationEvents = 0; LiveMove = $null; ControlBounds = ''; ControlsHandle = [IntPtr]::Zero; Closing = $false
    Attached = $false; MissingSince = $null; BrowserStarted = $false; RequestedPage = $pinterestPage
}
$leftGrip = $window.FindName('LeftGrip')
$rightGrip = $window.FindName('RightGrip')
$topGrip = $window.FindName('TopGrip')
$bottomGrip = $window.FindName('BottomGrip')
$grips = @{ Left = $leftGrip; Right = $rightGrip; Up = $topGrip; Down = $bottomGrip }
$topCorner = $window.FindName('TopCorner')
$bottomCorner = $window.FindName('BottomCorner')
$topCornerStrip = $window.FindName('TopCornerStrip')
$bottomCornerStrip = $window.FindName('BottomCornerStrip')
$sidebarMenu = $window.FindName('SidebarMenu')
$edgeMenu = [Windows.Controls.ContextMenu]::new()
$edgeMenu.Style = $window.FindResource('DockOptionsMenu')
$cycleItem = [Windows.Controls.MenuItem]::new()
$cycleItem.Header = 'Move Pinterest to next side'
$cycleItem.Add_Click({ Move-ToNextDock })
$pinterestNav = [Windows.Controls.MenuItem]::new()
$pinterestNav.Header = 'Show Pinterest navigation'
$pinterestNav.IsCheckable = $true
$pinterestNav.Add_Click({
    $core = $browser.CoreWebView2
    if (!$core) { return }
    $uri = [Uri]$core.Source
    if ($uri.Host -notmatch '(^|\.)pinterest\.com$') { return }
    $visible = ([bool]$pinterestNav.IsChecked).ToString().ToLowerInvariant()
    [void]$core.ExecuteScriptAsync("window.dispatchEvent(new CustomEvent('pureref-pinterest-navigation', {detail: $visible}));")
})
if ($Portable) {
    $pureRefPathFile = Join-Path $profileRoot 'PureRef.path'
    $portableStartupLink = Join-Path ([Environment]::GetFolderPath('Startup')) 'PureRef Pinterest Portable Auto-start.lnk'
    $autoOpenDisabledFile = Join-Path $profileRoot 'PortableAutoOpen.disabled'
    if ($Test) {
        $autoOpenDisabledFile = "$shortcutFile.disabled"
        $pureRefPathFile = "$shortcutFile.pureref"
    }
    function Get-SavedPureRefPath {
        if (![IO.File]::Exists($pureRefPathFile)) { return }
        $path = [IO.File]::ReadAllText($pureRefPathFile).Trim()
        if ([IO.File]::Exists($path) -and [IO.Path]::GetFileName($path) -ieq 'PureRef.exe') { return $path }
    }
    function Test-PortableAutoOpen {
        [bool](Get-SavedPureRefPath) -and ![IO.File]::Exists($autoOpenDisabledFile)
    }
    function Enable-PortableAutoOpen {
        if (!(Get-SavedPureRefPath)) { throw 'Find the PureRef path first. Choose Browse for PureRef... and select PureRef.exe.' }
        $executable = $env:PUREREF_PINTEREST_EXE
        if (![IO.File]::Exists($executable)) { throw 'Reopen the portable EXE from its new location first.' }
        $shell = New-Object -ComObject WScript.Shell
        $link = $shell.CreateShortcut($portableStartupLink)
        if (![IO.File]::Exists($portableStartupLink) -or $link.TargetPath -ine $executable -or $link.Arguments -ne '--watch') {
            $link.TargetPath = $executable
            $link.Arguments = '--watch'
            $link.WorkingDirectory = Split-Path -Parent $executable
            $link.Save()
        }
        [IO.File]::Delete($autoOpenDisabledFile)
        Start-Process -FilePath $executable -ArgumentList '--watch-active' -WindowStyle Hidden -ErrorAction Stop
    }

    function Add-PortableShortcut([string]$path) {
        $existing = -1
        for ($index = 0; $index -lt $launcherApps.Count; $index++) {
            if ($launcherApps[$index].Executable -ieq $path) { $existing = $index; break }
        }
        if ($existing -lt 0) {
            $paths = @($launcherApps | ForEach-Object { $_.Executable }) + $path
            [IO.File]::WriteAllText($shortcutFile, (ConvertTo-Json -InputObject $paths -Compress))
            $launcherApps.Add(@{ Name = [IO.Path]::GetFileNameWithoutExtension($path); Executable = $path; Start = $path })
            $existing = $launcherApps.Count - 1
        }
        $launcher.Index = $existing
        Update-AppLauncher
    }
    function Remove-SelectedPortableShortcut {
        if (!$launcherApps.Count) { return }
        $index = $launcher.Index
        try {
            $remaining = @(for ($i = 0; $i -lt $launcherApps.Count; $i++) {
                if ($i -ne $index) { $launcherApps[$i].Executable }
            })
            [IO.File]::WriteAllText($shortcutFile, (ConvertTo-Json -InputObject $remaining -Compress))
            $launcherApps.RemoveAt($index)
            $launcher.Index = [Math]::Max(0, [Math]::Min($index, $launcherApps.Count - 1))
            Update-AppLauncher
            Follow-PureRef
        } catch { [void][Windows.MessageBox]::Show($controls, $_.Exception.Message, 'PureRef Pinterest') }
    }
    $browsePureRef = [Windows.Controls.MenuItem]::new()
    $browsePureRef.Header = 'Browse for PureRef...'
    $browsePureRef.Add_Click({
        $dialog = [Microsoft.Win32.OpenFileDialog]::new()
        $dialog.Title = 'Locate PureRef.exe'
        $dialog.Filter = 'PureRef executable (PureRef.exe)|PureRef.exe'
        $dialog.FileName = 'PureRef.exe'
        if (Test-Path -LiteralPath $pureRefPathFile) {
            $saved = [IO.File]::ReadAllText($pureRefPathFile).Trim()
            if ([IO.File]::Exists($saved)) { $dialog.InitialDirectory = Split-Path -Parent $saved }
        }
        if ($dialog.ShowDialog($controls) -ne $true) { return }
        try {
            if ([IO.Path]::GetFileName($dialog.FileName) -ine 'PureRef.exe') { throw 'Choose the PureRef.exe file.' }
            [IO.File]::WriteAllText($pureRefPathFile, $dialog.FileName)
            $browsePureRef.ToolTip = $dialog.FileName
        } catch { [void][Windows.MessageBox]::Show($controls, $_.Exception.Message, 'PureRef Pinterest') }
    })
    $addShortcut = [Windows.Controls.MenuItem]::new()
    $addShortcut.Header = 'Add shortcut...'
    $addShortcut.Add_Click({
        $dialog = [Microsoft.Win32.OpenFileDialog]::new()
        $dialog.Title = 'Choose a file or app'
        $dialog.Filter = 'All files (*.*)|*.*'
        if ($dialog.ShowDialog($controls) -ne $true) { return }
        try {
            Add-PortableShortcut $dialog.FileName
            Follow-PureRef
        } catch { [void][Windows.MessageBox]::Show($controls, $_.Exception.Message, 'PureRef Pinterest') }
    })
    $addWebsite = [Windows.Controls.MenuItem]::new()
    $addWebsite.Header = 'Add website...'
    $addWebsite.Add_Click({ Show-AddWebsiteDialog })

    $autoOpen = [Windows.Controls.MenuItem]::new()
    $autoOpen.Header = 'Open with PureRef'
    $autoOpen.IsCheckable = $true
    $autoOpen.IsChecked = Test-PortableAutoOpen
    $autoOpen.Add_Click({
        try {
            if ($autoOpen.IsChecked) {
                Enable-PortableAutoOpen
            } else {
                [IO.File]::WriteAllText($autoOpenDisabledFile, 'disabled')
                [IO.File]::Delete($portableStartupLink)
            }
        } catch {
            $autoOpen.IsChecked = (Test-PortableAutoOpen) -and [IO.File]::Exists($portableStartupLink)
            [void][Windows.MessageBox]::Show($controls, $_.Exception.Message, 'PureRef Pinterest')
        }
    })
    if (!$Test -and $autoOpen.IsChecked) {
        try { Enable-PortableAutoOpen }
        catch { $autoOpen.IsChecked = $false; Write-Warning "Could not set up automatic launch. $($_.Exception.Message)" }
    }
}
$closeItem = [Windows.Controls.MenuItem]::new()
$closeItem.Header = 'Close sidebar'
$closeItem.Add_Click({ $window.Close() })
$aboutItem = [Windows.Controls.MenuItem]::new()
$aboutItem.Header = 'About'
$aboutItem.Add_Click({
    $dialog = New-AboutDialog
    $dialog.Owner = $controls
    [void]$dialog.ShowDialog()
})
$optionStyle = $window.FindResource('DockOption')
$optionsInOrder = @(if ($Portable) { $addShortcut; $addWebsite }; $cycleItem; $pinterestNav
    if ($Portable) { $autoOpen; $browsePureRef }
    $aboutItem; $closeItem
)
foreach ($item in $optionsInOrder) {
    $item.Style = $optionStyle
    [void]$edgeMenu.Items.Add($item)
}
$edgeMenu.Add_Opened({
    $cycleItem.IsEnabled = $state.DockOptions.Count -gt 1
    if ($Portable) {
        $saved = Get-SavedPureRefPath
        $autoOpen.IsChecked = (Test-PortableAutoOpen) -and [IO.File]::Exists($portableStartupLink)
        $browsePureRef.ToolTip = $saved
    }
})
foreach ($grip in $grips.Values) { $grip.ContextMenu = $edgeMenu }
$controls.Add_PreviewKeyDown({
    param($sender,$event)
    $toolsKey = [Windows.Input.ModifierKeys]::Control -bor [Windows.Input.ModifierKeys]::Shift
    if ($event.Key -eq 'T' -and [Windows.Input.Keyboard]::Modifiers -eq $toolsKey -and $window.IsVisible) {
        $sidebarMenu.Visibility = if ($sidebarMenu.IsVisible) { 'Collapsed' } else { 'Visible' }
        $event.Handled = $true
    }
})

$pinPreviewScript = @'
(() => {
    if (window.top !== window || !/(^|\.)pinterest\.com$/i.test(location.hostname)) return;
    let timer, active, preview;
    let heldPin;
    let requestedDrag = false;
    let blockOwnDrop = false;

    function isPinImage(image) {
        if (!(image instanceof HTMLImageElement)) return false;
        const source = image.currentSrc || image.src;
        return !!source && /(^|\.)pinimg\.com$/i.test(new URL(source, location.href).hostname);
    }

    function findPin(target) {
        if (isPinImage(target)) return target;
        const image = target?.closest?.('a')?.querySelector('img');
        return isPinImage(image) ? image : null;
    }

    function startFileDrag(image) {
        if (requestedDrag || !window.chrome?.webview) return;
        requestedDrag = true;
        blockOwnDrop = true;
        clearPreview();
        window.chrome.webview.postMessage({ action: 'drag-pin-file', url: image.currentSrc || image.src });
    }

    window.addEventListener('pointerdown', (event) => {
        requestedDrag = false;
        blockOwnDrop = false;
        heldPin = null;
        if (event.button !== 0 || event.pointerType !== 'mouse') return;
        const image = findPin(event.target);
        if (image) heldPin = { image, x: event.clientX, y: event.clientY };
    }, true);
    window.addEventListener('pointermove', (event) => {
        if (!heldPin || !(event.buttons & 1)) return;
        const threshold = 6 / (window.devicePixelRatio || 1);
        if (Math.hypot(event.clientX - heldPin.x, event.clientY - heldPin.y) >= threshold)
            startFileDrag(heldPin.image);
    }, true);
    window.addEventListener('pointerup', () => { heldPin = null; blockOwnDrop = false; }, true);
    window.addEventListener('pointercancel', () => { heldPin = null; }, true);
    window.addEventListener('pinpure-finish-file-drag', () => { blockOwnDrop = false; });
    for (const name of ['dragenter', 'dragover', 'drop']) {
        window.addEventListener(name, (event) => {
            if (!blockOwnDrop) return;
            event.stopImmediatePropagation();
            if (name === 'drop') event.preventDefault();
        }, true);
    }
    window.addEventListener('dragstart', (event) => {
        const image = heldPin?.image || findPin(event.target);
        if (!image || !window.chrome?.webview) return;
        event.preventDefault();
        event.stopImmediatePropagation();
        startFileDrag(image);
    }, true);
    window.addEventListener('click', (event) => {
        if (!requestedDrag || event.button !== 0) return;
        requestedDrag = false;
        event.preventDefault();
        event.stopImmediatePropagation();
    }, true);

    function hideScrollbars() {
        const style = document.createElement('style');
        style.textContent = `
            * { scrollbar-width: none !important; }
            *::-webkit-scrollbar { display: none !important; }
            html:not([data-pureref-show-nav]) :is(
                #VerticalNavContent,
                [data-test-id="vertical-nav"],
                [data-test-id="vertical-nav-container"],
                [data-test-id="mobile-nav"],
                [data-test-id="bottom-nav"],
                [data-test-id="global-navigation"]
            ) { display: none !important; }
        `;
        document.documentElement.append(style);
        window.addEventListener('pureref-pinterest-navigation', (event) => {
            document.documentElement.toggleAttribute('data-pureref-show-nav', event.detail === true);
        });
    }
    if (document.documentElement) hideScrollbars();
    else document.addEventListener('DOMContentLoaded', hideScrollbars, { once: true });

    function clearPreview() {
        clearTimeout(timer);
        preview?.remove();
        preview = null;
        active = null;
    }

    function showPreview(image) {
        if (active !== image || !image.isConnected) return;
        preview = document.createElement('img');
        preview.id = 'pureref-pin-preview';
        preview.src = image.currentSrc || image.src;
        preview.alt = '';
        preview.setAttribute('aria-hidden', 'true');
        preview.style.cssText = 'position:fixed;inset:8px;width:calc(100% - 16px);height:calc(100% - 16px);object-fit:contain;z-index:2147483647;background:#18191b;border-radius:6px;pointer-events:none;';
        document.documentElement.append(preview);
    }

    document.addEventListener('pointerover', (event) => {
        const image = event.target;
        if (!isPinImage(image) || image === active || image.getBoundingClientRect().width < 90) return;
        for (const element of [image, image.closest('a[title]')]) {
            if (element?.hasAttribute('title')) element.removeAttribute('title');
        }
        clearPreview();
        active = image;
        timer = setTimeout(() => showPreview(image), 550);
    }, true);
    document.addEventListener('pointerout', (event) => {
        if (event.target === active) clearPreview();
    }, true);
    for (const name of ['pointerdown', 'wheel', 'scroll', 'dragstart', 'contextmenu']) {
        document.addEventListener(name, clearPreview, { capture: true, passive: true });
    }
    document.addEventListener('keydown', (event) => { if (event.key === 'Escape') clearPreview(); }, true);
    window.addEventListener('blur', clearPreview);
})();
'@

function Save-StagedImage([Windows.Media.Imaging.BitmapSource]$bitmap) {
    $path = Join-Path $cache ([Guid]::NewGuid().ToString('N') + '.png')
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.File]::Create($path)
    try { $encoder.Save($stream) } finally { $stream.Dispose() }
    return $path
}

function New-ImageDrop([string]$path) {
    return [Windows.DataObject]::new([Windows.DataFormats]::FileDrop, [string[]]@($path))
}

function Save-PinImageBytes([byte[]]$bytes) {
    $stream = [IO.MemoryStream]::new($bytes, $false)
    try {
        $decoder = [Windows.Media.Imaging.BitmapDecoder]::Create(
            $stream, [Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,
            [Windows.Media.Imaging.BitmapCacheOption]::OnDemand)
        $frame = $decoder.Frames[0]
        if ([long]$frame.PixelWidth * [long]$frame.PixelHeight -gt 24000000) {
            throw 'This image is too large to stage for dragging.'
        }
        return (Save-StagedImage $frame)
    } finally { $stream.Dispose() }
}

function Start-PinImageDownload([string]$address) {
    if ($state.PinDownload -or $state.NativeDragging -or ![PureRefDock]::IsLeftButtonDown()) { return }
    $uri = $null
    if (![Uri]::TryCreate($address, [UriKind]::Absolute, [ref]$uri) -or
        $uri.Scheme -ne 'https' -or !$uri.IsDefaultPort -or $uri.UserInfo -or
        $uri.Host -notmatch '(^|\.)pinimg\.com$') { return }
    if (!$state.PinClient) {
        $handler = [Net.Http.HttpClientHandler]::new()
        $handler.UseCookies = $false
        $handler.AllowAutoRedirect = $false
        $state.PinClient = [Net.Http.HttpClient]::new($handler)
        $state.PinClient.Timeout = [TimeSpan]::FromSeconds(4)
        $state.PinClient.MaxResponseContentBufferSize = 20MB
    }
    $state.PinDownload = $state.PinClient.GetByteArrayAsync($uri)
}

function Complete-PinImageDrag {
    $download = $state.PinDownload
    if (!$download -or !$download.IsCompleted) { return }
    $state.PinDownload = $null
    $path = $null
    try {
        if ($download.Status -ne 'RanToCompletion' -or ![PureRefDock]::IsLeftButtonDown() -or !$window.IsVisible) { return }
        $path = Save-PinImageBytes $download.Result
        if (![PureRefDock]::IsLeftButtonDown()) { return }
        $state.NativeDragging = $true
        $effect = [Windows.DragDrop]::DoDragDrop($window, (New-ImageDrop $path), [Windows.DragDropEffects]::Copy)
        if ($effect -ne [Windows.DragDropEffects]::None) { $path = $null }
    } catch {
        $status.Text = 'Could not drag the pin. Copy the image and use Stage copied image.'
    } finally {
        $state.NativeDragging = $false
        if ($path) { [IO.File]::Delete($path) }
        if (!$state.Closing -and $browser.CoreWebView2) {
            [void]$browser.CoreWebView2.ExecuteScriptAsync("window.dispatchEvent(new Event('pinpure-finish-file-drag'));")
        }
    }
}

function Get-DockSpace($bounds, $area) {
    @{
        Left = [Math]::Max(0, [Math]::Min($area.Right, $bounds.Left) - $area.Left)
        Right = [Math]::Max(0, $area.Right - [Math]::Max($area.Left, $bounds.Right))
        Up = [Math]::Max(0, [Math]::Min($area.Bottom, $bounds.Top) - $area.Top)
        Down = [Math]::Max(0, $area.Bottom - [Math]::Max($area.Top, $bounds.Bottom))
    }
}

function Position-DockControls($bounds, $area, [double]$factor) {
    $width = [int](28 * $factor)
    $height = [int]($controls.Height * $factor)
    $left = [Math]::Max($area.Left, [Math]::Min($area.Right - $width, $bounds.Right))
    $top = [Math]::Max($area.Top, [Math]::Min($area.Bottom - $height, $bounds.Top))
    $signature = "$left,$top,$width,$height"
    if (!$controls.IsVisible) {
        $controls.Opacity = 0
        $controls.Show()
        $state.ControlsHandle = [Windows.Interop.WindowInteropHelper]::new($controls).Handle
        $state.ControlBounds = ''
    }
    if ($signature -ne $state.ControlBounds) {
        [void][PureRefDock]::SetWindowPos($state.ControlsHandle, [IntPtr]::new(-1), $left, $top, $width, $height, 0x0010)
        $state.ControlBounds = $signature
        $controls.Opacity = 1
    }
}

function Keep-DockControlsAbovePanel {
    if (!$controls.IsVisible -or !$window.IsVisible -or
        [PureRefDock]::IsAbove($state.ControlsHandle, $state.Panel)) { return }
    [void][PureRefDock]::SetWindowPos($state.Panel, $state.ControlsHandle, 0, 0, 0, 0, 0x0213)
}

function Set-PanelToggleHint([string]$action) {
    $collapseButton.ToolTip = "$action`nRight-click to change docking direction`nShift + right-click for options"
    [Windows.Automation.AutomationProperties]::SetName($collapseButton, $action)
}

function Follow-PureRef {
    if (!$state.Target -or ![PureRefDock]::IsFromProcess($state.Target.Handle, $state.Target.Id) -or
        ![PureRefDock]::IsWindowVisible($state.Target.Handle)) {
        if ($state.Watcher) { $state.Watcher.Dispose(); $state.Watcher = $null }
        $state.Target = $null
        $now = [datetime]::UtcNow
        if ($now -ge $state.NextSearch) {
            $searchDelay = if ($null -eq $state.SearchStarted -or ($now - $state.SearchStarted).TotalSeconds -lt 5) { 200 } else { 1000 }
            if ($null -eq $state.SearchStarted) { $state.SearchStarted = $now }
            $state.NextSearch = $now.AddMilliseconds($searchDelay)
            $state.Target = Find-PureRef
            if ($state.Target) {
                $state.Watcher = [PureRefDock+LocationWatcher]::new($state.Target.Handle, $state.Target.Id, [Action]{
                    try {
                        $state.LocationEvents++
                        Follow-PureRef
                    } catch { $state.MoveError = $_.Exception.Message }
                })
            }
        }
    }
    if (!$state.Target) {
        $state.LastBounds = ''
        if ($controls.IsVisible) { $controls.Hide() }
        $window.Visibility = 'Hidden'
        $now = [datetime]::UtcNow
        if ($null -eq $state.MissingSince) { $state.MissingSince = $now }
        $closeDelay = if ($state.Attached) { 1.5 } else { 15 }
        if (($now - $state.MissingSince).TotalSeconds -ge $closeDelay) {
            $state.ClosedWithPureRef = $state.Attached
            $window.Close()
        }
        $state.HiddenForTarget = $false
        $state.HiddenForSpace = $false
        $status.Text = 'Open a PureRef window to dock this sidebar.'
        return
    }

    $state.Attached = $true
    $state.MissingSince = $null
    $target = $state.Target.Handle
    if ([PureRefDock]::IsIconic($target)) {
        if (!$state.HiddenForTarget) { $window.Visibility = 'Hidden'; $state.HiddenForTarget = $true }
        if ($controls.IsVisible) { $controls.Hide() }
        return
    }
    $bounds = [PureRefDock+Rect]::new()
    if (![PureRefDock]::GetWindowRect($target, [ref]$bounds)) { return }
    $area = [PureRefDock]::WorkArea($target)
    $factor = [Math]::Max(1.0, [PureRefDock]::GetDpiForWindow($target) / 96.0)
    $tabSize = [int](28 * $factor)
    Position-DockControls $bounds $area $factor
    $space = Get-DockSpace $bounds $area
    $state.DockOptions = @(foreach ($direction in 'Right', 'Down', 'Left', 'Up') {
        $minimum = if ($direction -in 'Left', 'Right') { 180 } else { 120 }
        if ($space[$direction] -ge [int]($minimum * $factor)) { $direction }
    })
    $side = $state.Dock
    $options = $state.DockOptions
    $showTab = $state.Collapsed -or !$options.Count
    if ($side -notin $options) { $side = $options[0] }
    $state.ActualDock = $side
    $state.HiddenForTarget = $false
    $state.HiddenForSpace = !$options.Count
    $browserVisible = !$showTab
    if ($state.TabOnly -ne $showTab -or $state.HasDockRoom -ne [bool]$state.DockOptions.Count) {
        $hostControl.Visibility = if ($browserVisible) { 'Visible' } else { 'Collapsed' }
        if (!$browserVisible) { $sidebarMenu.Visibility = 'Collapsed' }
        $toggle = $collapseButton
        $toggle.Content = if ($browserVisible) { [string][char]0x2212 } else { '+' }
        $action = if (!$state.DockOptions.Count) { 'Make room beside PureRef to show Pinterest' } elseif ($state.Collapsed) { 'Show Pinterest sidebar' } else { 'Hide Pinterest sidebar' }
        Set-PanelToggleHint $action
        $state.TabOnly = $showTab
        $state.HasDockRoom = [bool]$state.DockOptions.Count
    }
    if ($showTab) {
        $hostControl.Visibility = 'Collapsed'
        $window.Visibility = 'Hidden'
        $state.LastBounds = ''
        return
    }
    $vertical = $side -in 'Up', 'Down'
    $left = [Math]::Max($area.Left, [Math]::Min($area.Right - $tabSize, $bounds.Left))
    $top = [Math]::Max($area.Top, [Math]::Min($area.Bottom - $tabSize, $bounds.Top))
    $width = [Math]::Min([int]($state.Width * $factor), $space[$side])
    $height = [Math]::Max([int](120 * $factor), [Math]::Min($area.Bottom, $bounds.Bottom) - $top)
    if ($null -ne $state.SideHeight) { $height = [int]($state.SideHeight * $factor) }
    if ($vertical) {
        $width = [Math]::Max([int](180 * $factor), [Math]::Min($area.Right, $bounds.Right) - $left)
        if ($null -ne $state.HorizontalWidth) { $width = [int]($state.HorizontalWidth * $factor) }
        $height = [Math]::Min([int]($state.Height * $factor), $space[$side])
    }
    $width = [Math]::Min($width, $area.Right - $area.Left)
    $height = [Math]::Min($height, $area.Bottom - $area.Top)
    switch ($side) {
        'Left' { $left = [Math]::Min($area.Right, $bounds.Left) - $width }
        'Right' { $left = [Math]::Max($area.Left, $bounds.Right) }
        'Up' { $top = [Math]::Min($area.Bottom, $bounds.Top) - $height }
        'Down' { $top = [Math]::Max($area.Top, $bounds.Bottom) }
    }
    $left = [Math]::Max($area.Left, [Math]::Min($area.Right - $width, $left))
    $top = [Math]::Max($area.Top, [Math]::Min($area.Bottom - $height, $top))
    $signature = "$left,$top,$width,$height,$side"
    if ($signature -ne $state.LastBounds) {
        foreach ($name in $grips.Keys) {
            $grips[$name].Visibility = if ($browserVisible -and $name -eq $side) { 'Visible' } else { 'Collapsed' }
        }
        $topCornerStrip.Visibility = if ($side -eq 'Up') { 'Visible' } else { 'Collapsed' }
        $bottomCornerStrip.Visibility = if ($side -eq 'Up') { 'Collapsed' } else { 'Visible' }
        $bottomCorner.HorizontalAlignment = if ($side -eq 'Left') { 'Left' } else { 'Right' }
        $bottomCorner.Cursor = if ($side -eq 'Left') { [Windows.Input.Cursors]::SizeNESW } else { [Windows.Input.Cursors]::SizeNWSE }
        [void][PureRefDock]::SetWindowPos($state.Panel, $state.ControlsHandle, $left, $top, $width, $height, 0x0210)
        $state.LastBounds = $signature
    }
    $window.Opacity = 1
    if (!$window.IsVisible) {
        $window.Visibility = 'Visible'
        [void]$window.Dispatcher.BeginInvoke([Windows.Threading.DispatcherPriority]::Loaded, [Action]{
            Keep-DockControlsAbovePanel
        })
    }
    Keep-DockControlsAbovePanel
    if (!$state.BrowserStarted) {
        $state.BrowserStarted = $true
        [void]$window.Dispatcher.BeginInvoke([Windows.Threading.DispatcherPriority]::Loaded, [Action]{
            if (!$state.Closing) { Open-BrowserPage $state.RequestedPage }
        })
    } elseif ($state.PagePending) {
        $state.PagePending = $false
        Open-BrowserPage $state.RequestedPage
    }
}

function Open-BrowserPage([uri]$url) {
    $state.RequestedPage = $url
    $state.BrowserResult = $null
    $state.PageStartedAt = [datetime]::UtcNow
    $loadText.Text = "Loading $($url.Host)..."
    $loadNotice.Visibility = 'Visible'
    $retryPage.Visibility = 'Collapsed'
    $source = if ($OfflineTest) {
        $html = [Uri]::EscapeDataString("<title>Browser test</title><p>$($url.Host)</p>")
        [Uri]::new("data:text/html,$html")
    } else { $url }
    if ($browser.CoreWebView2) { $browser.CoreWebView2.Navigate($source.AbsoluteUri) }
    else { $browser.Source = $source }
}

function ConvertTo-WebsiteUrl([string]$text) {
    $text = $text.Trim()
    if (!$text -or $text -match '\s') { return }
    if ($text -notmatch '^[A-Za-z][A-Za-z0-9+.-]*://') { $text = "https://$text" }
    $url = $null
    if ([Uri]::TryCreate($text, [UriKind]::Absolute, [ref]$url) -and
        $url.Scheme -in 'http', 'https' -and $url.Host -and !$url.UserInfo) { return $url }
}

function Save-Websites($sites) {
    $urls = @(foreach ($site in $sites) { $site.AbsoluteUri })
    [IO.File]::WriteAllText($websiteFile, (ConvertTo-Json -InputObject $urls -Compress))
}

function Select-Website([uri]$url) {
    if ($state.Target -and !$state.DockOptions.Count) { return }
    $started = $state.BrowserStarted
    $state.RequestedPage = $url
    $state.PagePending = $false
    if ($state.Collapsed) { Switch-PanelVisibility }
    if ($started) { Open-BrowserPage $url }
}

function Update-WebsiteButtons {
    $websiteButtons.Children.Clear()
    foreach ($url in $savedWebsites) {
        $button = [Windows.Controls.Button]::new()
        $button.Style = $buttonStyle
        $button.Width = 20
        $button.Height = 20
        $button.Margin = [Windows.Thickness]::new(3, 0, 3, 3)
        $button.Padding = [Windows.Thickness]::new(0)
        $button.Tag = $url
        $hostLabel = $url.Host -replace '^www\.', ''
        $button.Content = $hostLabel.Substring(0, 1).ToUpperInvariant()
        $button.ToolTip = "Open $($url.Host)`nRight-click to return to Pinterest`nShift + right-click to remove this website"
        [Windows.Automation.AutomationProperties]::SetName($button, "Open $($url.Host)")
        $button.Add_Click({ param($sender,$event) Select-Website $sender.Tag })
        $button.Add_PreviewMouseRightButtonUp({
            param($sender,$event)
            if ([Windows.Input.Keyboard]::Modifiers -band [Windows.Input.ModifierKeys]::Shift) {
                try { Remove-SavedWebsite $sender.Tag }
                catch { [void][Windows.MessageBox]::Show($controls, $_.Exception.Message, 'PureRef Pinterest') }
            } else { Select-Website $pinterestPage }
            $event.Handled = $true
        })
        [void]$websiteButtons.Children.Add($button)
    }
    $websiteList.Visibility = if ($savedWebsites.Count) { 'Visible' } else { 'Collapsed' }
    Update-AppLauncher
    Follow-PureRef
}

function Add-SavedWebsite([uri]$url) {
    if ($savedWebsites.Contains($url)) { return }
    $updated = @(foreach ($site in $savedWebsites) { $site }; $url)
    Save-Websites $updated
    $savedWebsites.Add($url)
    Update-WebsiteButtons
}

function Remove-SavedWebsite([uri]$url) {
    if (!$savedWebsites.Contains($url)) { return }
    Save-Websites @($savedWebsites | Where-Object { $_ -ne $url })
    [void]$savedWebsites.Remove($url)
    Update-WebsiteButtons
    if ($state.RequestedPage -eq $url) {
        if ($state.Collapsed) { $state.RequestedPage = $pinterestPage; $state.PagePending = $true }
        else { Select-Website $pinterestPage }
    }
}

function New-AboutDialog {
    [xml]$markup = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        Title="About" Width="260" SizeToContent="Height" WindowStartupLocation="CenterOwner"
        WindowStyle="None" AllowsTransparency="True" Background="Transparent" ResizeMode="NoResize"
        ShowInTaskbar="False" Foreground="#E8E9EC" FontFamily="Segoe UI">
  <Border Background="#20242A" BorderBrush="#414955" BorderThickness="1" CornerRadius="14" Padding="13">
    <StackPanel>
      <Button Name="CloseAbout" HorizontalAlignment="Right" Width="22" Height="22"
              Content="&#x00D7;" IsCancel="True" ToolTip="Close" AutomationProperties.Name="Close"/>
      <Border Width="100" Height="100" Background="#171A20" CornerRadius="14" HorizontalAlignment="Center">
        <Image Name="AboutPicture" Stretch="Uniform" Margin="7" AutomationProperties.Name="Mascot artwork"/>
      </Border>
      <TextBlock Text="i vibecode gng" FontSize="16" FontWeight="SemiBold"
                 HorizontalAlignment="Center" Margin="0,10,0,11"/>
      <StackPanel Orientation="Horizontal" HorizontalAlignment="Center">
        <Button Name="FacebookLink" Padding="8,5" Tag="https://web.facebook.com/snuz.boby">
          <StackPanel Orientation="Horizontal">
            <Border Width="16" Height="16" Background="#1877F2" CornerRadius="4" Margin="0,0,5,0">
              <TextBlock Text="f" FontSize="15" FontWeight="Bold" Foreground="White" HorizontalAlignment="Center"/>
            </Border>
            <TextBlock Text="Facebook" VerticalAlignment="Center"/>
          </StackPanel>
        </Button>
        <Button Name="XLink" Padding="8,5" Tag="https://x.com/b06yd">
          <StackPanel Orientation="Horizontal">
            <Path Width="13" Height="13" Stretch="Uniform" Fill="White" Margin="0,0,5,0"
                  Data="M18.901,1.153 H22.581 L14.541,10.343 L24,22.846 H16.594 L10.8,15.27 L4.16,22.846 H0.478 L9.078,13.011 L0,1.154 H7.594 L12.837,8.086 Z M17.611,20.645 H19.65 L6.488,3.24 H4.3 Z"/>
            <TextBlock Text="X" VerticalAlignment="Center"/>
          </StackPanel>
        </Button>
      </StackPanel>
    </StackPanel>
  </Border>
</Window>
'@
    $dialog = [Windows.Markup.XamlReader]::Load([Xml.XmlNodeReader]::new($markup))
    $dialog.FindName('CloseAbout').Style = $buttonStyle
    foreach ($name in 'FacebookLink', 'XLink') {
        $button = $dialog.FindName($name)
        $button.Style = $buttonStyle
        $button.Add_Click({ param($sender,$event) Start-Process -FilePath ([string]$sender.Tag) })
    }
    $imagePath = Join-Path $PSScriptRoot 'About.png'
    if ([IO.File]::Exists($imagePath)) {
        $dialog.FindName('AboutPicture').Source =
            [Windows.Media.Imaging.BitmapImage]::new([Uri]::new($imagePath))
    }
    return $dialog
}

function New-WebsiteDialog {
    [xml]$markup = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        Title="Add website" Width="302" SizeToContent="Height" WindowStartupLocation="CenterOwner"
        WindowStyle="None" AllowsTransparency="True" Background="Transparent" ResizeMode="NoResize"
        ShowInTaskbar="False" Foreground="#E8E9EC" FontFamily="Segoe UI">
  <Border Background="#20242A" BorderBrush="#414955" BorderThickness="1" CornerRadius="12" Padding="12">
    <StackPanel>
      <DockPanel Margin="0,0,0,10">
        <Button Name="CancelWebsite" DockPanel.Dock="Right" Width="22" Height="22" Content="&#x00D7;"
                IsCancel="True" ToolTip="Close" AutomationProperties.Name="Close"/>
        <TextBlock Text="Add website" FontSize="14" FontWeight="SemiBold" VerticalAlignment="Center"/>
      </DockPanel>
      <Label Target="{Binding ElementName=WebsiteAddress}" Padding="0,0,0,4" FontSize="11"
             Foreground="#AAB6C6" Content="Website address"/>
      <TextBox Name="WebsiteAddress" Padding="8,5" Background="#14171C" Foreground="#E8E9EC"
               BorderBrush="#53647B" BorderThickness="1" CaretBrush="#E8E9EC"/>
      <TextBlock Name="WebsiteError" Foreground="#FFA4A4" FontSize="11" Margin="0,6,0,0"
                 TextWrapping="Wrap" Visibility="Collapsed"/>
      <Button Name="ConfirmWebsite" HorizontalAlignment="Right" Margin="0,9,0,0" Padding="12,5"
              Background="#304765" Content="Add" IsDefault="True"/>
    </StackPanel>
  </Border>
</Window>
'@
    $dialog = [Windows.Markup.XamlReader]::Load([Xml.XmlNodeReader]::new($markup))
    $dialog.FindName('CancelWebsite').Style = $buttonStyle
    $dialog.FindName('ConfirmWebsite').Style = $buttonStyle
    $dialog.FindName('ConfirmWebsite').Add_Click({
        param($sender,$event)
        $popup = [Windows.Window]::GetWindow($sender)
        $address = $popup.FindName('WebsiteAddress')
        $errorText = $popup.FindName('WebsiteError')
        try {
            $url = ConvertTo-WebsiteUrl $address.Text
            if (!$url) { throw 'Enter a valid address, such as example.com.' }
            Add-SavedWebsite $url
            $popup.DialogResult = $true
        } catch {
            $errorText.Text = $_.Exception.Message
            $errorText.Visibility = 'Visible'
            [void]$address.Focus()
        }
    })
    $dialog.Add_ContentRendered({ param($sender,$event) [void]$sender.FindName('WebsiteAddress').Focus() })
    return $dialog
}

function Show-AddWebsiteDialog {
    $dialog = New-WebsiteDialog
    $dialog.Owner = $controls
    [void]$dialog.ShowDialog()
}

function Update-BrowserActivity {
    $core = $browser.CoreWebView2
    if (!$core) { return }
    if (!$state.Collapsed -and !$state.HiddenForTarget -and !$state.HiddenForSpace -and !$state.TabOnly) {
        $state.InactiveSince = $null
        $state.SuspendAttempted = $false
        if ($core.IsSuspended) { $core.Resume() }
        return
    }
    $now = [datetime]::UtcNow
    if ($null -eq $state.InactiveSince) { $state.InactiveSince = $now }
    if (!$state.BrowserResult) { return }
    if (!$state.SuspendAttempted -and ($now - $state.InactiveSince).TotalSeconds -ge 2) {
        $state.SuspendAttempted = $true
        $state.SuspendTask = $core.TrySuspendAsync()
    }
}

$window.FindName('ClosePanel').Add_Click({ $window.Close() })
$closeDockButton.Add_Click({ $window.Close() })
$appLauncherButton.Add_Click({
    $app = $launcherApps[$launcher.Index]
    try { Start-Process -FilePath $app.Start }
    catch { [void][Windows.MessageBox]::Show($controls, "Could not open $($app.Name).", 'PureRef Pinterest') }
})
$appLauncherButton.Add_PreviewMouseRightButtonUp({
    param($sender,$event)
    if ($Portable -and $launcherApps.Count -and
        ([Windows.Input.Keyboard]::Modifiers -band [Windows.Input.ModifierKeys]::Shift)) {
        Remove-SelectedPortableShortcut
        $event.Handled = $true
        return
    }
    if ($launcherApps.Count -lt 2) { return }
    $launcher.Index = ($launcher.Index + 1) % $launcherApps.Count
    Update-AppLauncher
    $event.Handled = $true
})
$window.Add_Activated({ Keep-DockControlsAbovePanel })
function Move-ToNextDock {
    if ($state.DockOptions.Count -lt 2) { return }
    $index = [Array]::IndexOf($state.DockOptions, $state.ActualDock)
    $state.Dock = $state.DockOptions[($index + 1) % $state.DockOptions.Count]
    Follow-PureRef
}
$collapseButton.Add_PreviewMouseRightButtonUp({
    param($sender,$event)
    if ([Windows.Input.Keyboard]::Modifiers -band [Windows.Input.ModifierKeys]::Shift) {
        $edgeMenu.Placement = 'MousePoint'
        $edgeMenu.PlacementTarget = $collapseButton
        $edgeMenu.IsOpen = $true
    } else {
        Move-ToNextDock
    }
    $event.Handled = $true
})
function Switch-PanelVisibility {
    if ($state.Target -and !$state.DockOptions.Count) { return }
    $state.Collapsed = !$state.Collapsed
    $visibility = 'Visible'
    $collapseButton.Content = [string][char]0x2212
    $action = 'Hide Pinterest sidebar'
    if ($state.Collapsed) {
        $visibility = 'Collapsed'
        $collapseButton.Content = '+'
        $action = 'Show Pinterest sidebar'
        $sidebarMenu.Visibility = 'Collapsed'
    }
    Set-PanelToggleHint $action
    foreach ($control in @($hostControl, $status, $window.FindName('Tools'))) {
        $control.Visibility = $visibility
    }
    foreach ($grip in $grips.Values) { $grip.Visibility = 'Collapsed' }
    if (!$state.Target) {
        if ($state.Collapsed) { $window.Width = 28; $window.Height = 28 }
        else { $window.Width = $state.Width; $window.Height = 640; $leftGrip.Visibility = 'Visible' }
    }
    Follow-PureRef
    Update-BrowserActivity
}
$toggleTimer = [Windows.Threading.DispatcherTimer]::new()
$toggleTimer.Interval = [TimeSpan]::FromMilliseconds(95)
$toggleTimer.Add_Tick({
    $toggleTimer.Stop()
    $applyToggle = $state.PendingToggle
    $state.PendingToggle = $false
    if ($applyToggle) { Switch-PanelVisibility }
})
$collapseButton.Add_Click({
    if ($state.Target -and !$state.DockOptions.Count) { return }
    $state.PendingToggle = !$state.PendingToggle
    $toggleTimer.Stop()
    $toggleTimer.Start()
})
$resizePanel = [Windows.Controls.Primitives.DragDeltaEventHandler]{
    param($sender,$event)
    if ($sender -in $topGrip, $bottomGrip) {
        $change = $event.VerticalChange
        if ($sender -eq $topGrip) { $change = -$change }
        $state.Height = [Math]::Max(120, [Math]::Min(900, $state.Height + $change))
    } else {
        $change = -$event.HorizontalChange
        if ($sender -eq $rightGrip -or !$state.Target) { $change = $event.HorizontalChange }
        $state.Width = [Math]::Max(180, [Math]::Min(1200, $state.Width + $change))
    }
    if ($state.Target) { Follow-PureRef } else { $window.Width = $state.Width }
}
foreach ($grip in $grips.Values) { $grip.Add_DragDelta($resizePanel) }
$startCornerResize = [Windows.Controls.Primitives.DragStartedEventHandler]{
    if (!$state.Target) { return }
    $rect = [PureRefDock+Rect]::new()
    if (![PureRefDock]::GetWindowRect($state.Panel, [ref]$rect)) { return }
    $factor = [Math]::Max(1.0, [PureRefDock]::GetDpiForWindow($state.Target.Handle) / 96.0)
    $state.CornerWidth = ($rect.Right - $rect.Left) / $factor
    $state.CornerHeight = ($rect.Bottom - $rect.Top) / $factor
}
$resizeCorner = [Windows.Controls.Primitives.DragDeltaEventHandler]{
    param($sender,$event)
    if (!$state.Target -or $null -eq $state.CornerWidth) { return }
    $dx = $event.HorizontalChange
    $dy = $event.VerticalChange
    if ($state.ActualDock -eq 'Left') { $dx = -$dx }
    if ($state.ActualDock -eq 'Up') { $dy = -$dy }
    $state.CornerWidth = [Math]::Max(180, [Math]::Min(1200, $state.CornerWidth + $dx))
    $state.CornerHeight = [Math]::Max(120, [Math]::Min(900, $state.CornerHeight + $dy))
    if ($state.ActualDock -in 'Up', 'Down') {
        $state.HorizontalWidth = $state.CornerWidth
        $state.Height = $state.CornerHeight
    } else {
        $state.Width = $state.CornerWidth
        $state.SideHeight = $state.CornerHeight
    }
    Follow-PureRef
}
foreach ($corner in $topCorner, $bottomCorner) {
    $corner.Add_DragStarted($startCornerResize)
    $corner.Add_DragDelta($resizeCorner)
}
$window.FindName('Back').Add_Click({ if ($browser.CanGoBack) { $browser.GoBack() } })
$window.FindName('Home').Add_Click({ Open-BrowserPage $pinterestPage })
$retryPage.Add_Click({ Open-BrowserPage $state.RequestedPage })
$window.FindName('Stage').Add_Click({
    try {
        $bitmap = [Windows.Clipboard]::GetImage()
        if (!$bitmap) { $status.Text = 'Right-click an image in Pinterest and choose Copy image first.'; return }
        $state.StagedFile = Save-StagedImage $bitmap
        $dragButton.IsEnabled = $true
        $status.Text = 'Image ready. Drag the highlighted control onto your PureRef canvas.'
    } catch { $status.Text = "Could not stage image. $($_.Exception.Message)" }
})
$dragButton.Add_PreviewMouseLeftButtonDown({
    param($button,$event)
    $state.DragStart = $event.GetPosition($button)
    [void]$button.CaptureMouse()
    $event.Handled = $true
})
$dragButton.Add_PreviewMouseLeftButtonUp({
    param($button,$event)
    $button.ReleaseMouseCapture()
})
$dragButton.Add_LostMouseCapture({ $state.DragStart = $null })
$dragButton.Add_PreviewMouseMove({
    param($button,$event)
    if (!$state.DragStart -or $event.LeftButton -ne 'Pressed') { return }
    $point = $event.GetPosition($button)
    if ([Math]::Abs($point.X - $state.DragStart.X) -lt [Windows.SystemParameters]::MinimumHorizontalDragDistance -and
        [Math]::Abs($point.Y - $state.DragStart.Y) -lt [Windows.SystemParameters]::MinimumVerticalDragDistance) { return }
    $button.ReleaseMouseCapture()
    $data = New-ImageDrop $state.StagedFile
    [void][Windows.DragDrop]::DoDragDrop($button, $data, [Windows.DragDropEffects]::Copy)
})
$browser.add_CoreWebView2InitializationCompleted({
    param($sender,$event)
    if (!$event.IsSuccess) {
        $state.BrowserResult = "WebView2 initialization failed. $($event.InitializationException.Message)"
        $loadText.Text = 'The browser could not open.'
        $retryPage.Visibility = 'Visible'
        return
    }
    $sender.CoreWebView2.Profile.PreferredColorScheme = 'Dark'
    $sender.CoreWebView2.Settings.IsStatusBarEnabled = $false
    $state.LinkStatusDisabled = !$sender.CoreWebView2.Settings.IsStatusBarEnabled
    $state.DarkModeTask = $sender.CoreWebView2.CallDevToolsProtocolMethodAsync(
        'Emulation.setAutoDarkModeOverride', '{"enabled":true}')
    $state.PreviewRegistration = $sender.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync($pinPreviewScript)
    $sender.CoreWebView2.add_WebMessageReceived({
        param($core,$event)
        $source = $null
        if (![Uri]::TryCreate($event.Source, [UriKind]::Absolute, [ref]$source) -or
            $source.Scheme -ne 'https' -or $source.Host -notmatch '(^|\.)pinterest\.com$') { return }
        try {
            $message = $event.WebMessageAsJson | ConvertFrom-Json
            if ($message.action -eq 'drag-pin-file' -and $message.url -is [string]) { Start-PinImageDownload $message.url }
        } catch { $status.Text = 'Could not start the pin drag.' }
    })
    $sender.CoreWebView2.add_NewWindowRequested({
        param($core,$request)
        $uri = $null
        $request.Handled = $true
        if ([Uri]::TryCreate($request.Uri, [UriKind]::Absolute, [ref]$uri) -and $uri.Scheme -eq 'https') {
            $core.Navigate($request.Uri)
        }
    })
})
$browser.add_NavigationStarting({
    param($sender,$event)
    $url = $null
    if (!$OfflineTest -and [Uri]::TryCreate($event.Uri, [UriKind]::Absolute, [ref]$url) -and $url.Scheme -in 'http', 'https') {
        $sender.ZoomFactor = if ($url.Host -match '(^|\.)pinterest\.com$') { 0.35 } else { 1.0 }
    }
})
$browser.add_NavigationCompleted({
    param($sender,$event)
    if ($event.IsSuccess) {
        $state.BrowserResult = 'Pinterest loaded'
        $loadNotice.Visibility = 'Collapsed'
        if ($Test) { $state.BrowserContent = $sender.CoreWebView2.ExecuteScriptAsync('Boolean(document.body && document.body.children.length && innerWidth > 0)') }
    } elseif ($event.WebErrorStatus -ne 'OperationCanceled') {
        $state.BrowserResult = "Browser navigation failed: $($event.WebErrorStatus)"
        $loadText.Text = 'The page did not load.'
        $retryPage.Visibility = 'Visible'
    }
    if ($event.IsSuccess -and $pinterestNav.IsChecked -and $sender.Source.Host -match '(^|\.)pinterest\.com$') {
        [void]$sender.CoreWebView2.ExecuteScriptAsync("window.dispatchEvent(new CustomEvent('pureref-pinterest-navigation', {detail: true}));")
    }
})
$status.Text = 'Drag images directly or use Copy image, then Stage copied image.'

$timer = [Windows.Threading.DispatcherTimer]::new()
$timer.Interval = [TimeSpan]::FromMilliseconds(80)
$clock = [Diagnostics.Stopwatch]::new()
if ($Test) {
    $window.Add_IsVisibleChanged({ $state.VisibilityChanges++ })
}
$timer.Add_Tick({
    Follow-PureRef
    if ($state.Closing) { return }
    Update-BrowserActivity
    Complete-PinImageDrag
    if ($state.PageStartedAt -and !$state.BrowserResult -and
        ([datetime]::UtcNow - $state.PageStartedAt).TotalSeconds -ge 12) {
        $loadText.Text = 'This page is taking longer than usual.'
        $retryPage.Visibility = 'Visible'
    }
    if ($Test -and !$state.StartupChecked -and $state.Target -and $state.DockOptions.Count) {
        $state.StartupChecked = $true
        if (!$state.Collapsed -or ($window.IsVisible -and $window.Opacity -ne 0) -or !$controls.IsVisible) {
            $state.BrowserResult = 'The companion did not start with only the floating controls visible.'
            $window.Close()
            return
        }
        Switch-PanelVisibility
        return
    }
    if ($Test -and $state.BrowserResult -eq 'Pinterest loaded' -and !$state.SleepVerified -and $clock.Elapsed.TotalSeconds -lt 30) {
        if (!$state.Collapsed) {
            Switch-PanelVisibility
        } elseif ($state.SuspendTask.Status -eq 'RanToCompletion' -and $state.SuspendTask.Result -and $browser.CoreWebView2.IsSuspended) {
            Switch-PanelVisibility
            $state.SleepVerified = !$browser.CoreWebView2.IsSuspended
        }
        return
    }
    if ($OfflineTest -and $Portable -and $state.SleepVerified -and !$state.WebsiteChecked -and $clock.Elapsed.TotalSeconds -lt 25) {
        if ($null -eq $state.WebsiteStep) {
            $dialogCheck = New-WebsiteDialog
            $dialogCheck.FindName('WebsiteAddress').Text = 'not a website'
            $dialogCheck.FindName('ConfirmWebsite').RaiseEvent(
                [Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
            if ($dialogCheck.ShowInTaskbar -or $dialogCheck.WindowStyle -ne 'None' -or
                $dialogCheck.FindName('WebsiteError').Visibility -ne 'Visible') {
                $state.BrowserResult = 'The Add Website popup did not hide the title bar or show inline validation.'
                $window.Close()
                return
            }
            $state.FirstTestWebsite = ConvertTo-WebsiteUrl 'example.com'
            $state.SecondTestWebsite = ConvertTo-WebsiteUrl 'https://example.org/reference'
            Add-SavedWebsite $state.FirstTestWebsite
            Add-SavedWebsite $state.SecondTestWebsite
            $state.WebsiteStep = 'Open'
            $websiteButtons.Children[0].RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
        } elseif ($state.BrowserResult -eq 'Pinterest loaded') {
            if ($state.WebsiteStep -eq 'Open') {
                if ($state.RequestedPage -ne $state.FirstTestWebsite) {
                    $state.BrowserResult = 'The website button did not open its saved address.'
                    $window.Close()
                    return
                }
                $state.WebsiteStep = 'Return'
                $click = [Windows.Input.MouseButtonEventArgs]::new(
                    [Windows.Input.Mouse]::PrimaryDevice, [Environment]::TickCount, [Windows.Input.MouseButton]::Right)
                $click.RoutedEvent = [Windows.UIElement]::PreviewMouseRightButtonUpEvent
                $websiteButtons.Children[0].RaiseEvent($click)
            } else {
                Remove-SavedWebsite $state.FirstTestWebsite
                $remaining = [IO.File]::ReadAllText($websiteFile) | ConvertFrom-Json
                $state.WebsiteChecked = $state.RequestedPage -eq $pinterestPage -and
                    $websiteButtons.Children.Count -eq 1 -and @($remaining).Count -eq 1 -and
                    @($remaining)[0] -eq $state.SecondTestWebsite.AbsoluteUri
                if (!$state.WebsiteChecked) {
                    $state.BrowserResult = 'Website return or single-site removal did not work.'
                    $window.Close()
                    return
                }
                Remove-SavedWebsite $state.SecondTestWebsite
            }
        }
        return
    }
    if ($Test -and $state.SleepVerified -and !$state.BurstVerified) {
        if ($toggleTimer.IsEnabled) { return }
        switch ($state.BurstStep) {
            'Even' {
                if ($state.VisibilityChanges -ne $state.BurstStart -or !$window.IsVisible) {
                    $state.BrowserResult = 'An even burst changed panel visibility.'
                }
                $state.BurstStep = 'Odd'
                $clickCount = 9
            }
            'Odd' {
                if ($state.VisibilityChanges -ne $state.BurstStart + 1 -or $window.IsVisible -or !$controls.IsVisible) {
                    $state.BrowserResult = 'An odd burst did not hide the panel exactly once.'
                }
                $state.BurstStep = 'Reopen'
                $clickCount = 1
            }
            'Reopen' {
                if ($state.VisibilityChanges -ne $state.BurstStart + 2 -or !$window.IsVisible -or
                    ![PureRefDock]::IsAbove($state.ControlsHandle, $state.Panel)) {
                    $above = [PureRefDock]::IsAbove($state.ControlsHandle, $state.Panel)
                    $state.BrowserResult = "The browser and floating controls did not reopen cleanly. Visibility changes: $($state.VisibilityChanges - $state.BurstStart), visible: $($window.IsVisible), controls above: $above."
                }
                $state.BurstVerified = $true
                $clickCount = 0
            }
            default {
                $state.BurstStart = $state.VisibilityChanges
                $state.BurstStep = 'Even'
                $clickCount = 8
            }
        }
        for ($click = 0; $click -lt $clickCount; $click++) {
            $collapseButton.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
        }
        return
    }
    if ($Test -and $state.SleepVerified -and $state.Target -and !$state.MoveChecked) {
        if (!$state.LiveMove) {
            $original = [PureRefDock+Rect]::new()
            $handle = $state.Target.Handle
            [void][PureRefDock]::GetWindowRect($handle, [ref]$original)
            $area = [PureRefDock]::WorkArea($handle)
            $shift = if ($original.Bottom + 12 -le $area.Bottom) { 12 } else { -12 }
            $state.LiveMove = @{ Rect = $original; Handle = $handle; Count = $state.LocationEvents; Started = $clock.Elapsed.TotalSeconds }
            if ([PureRefDock]::SetWindowPos($handle, [IntPtr]::Zero, $original.Left, $original.Top + $shift, 0, 0, 0x0015)) { return }
            $state.BrowserResult = 'Could not move the test window.'
            $state.MoveChecked = $true
        } else {
            $move = $state.LiveMove
            if ($state.LocationEvents -le $move.Count -and $clock.Elapsed.TotalSeconds -lt $move.Started + 1) { return }
            [void][PureRefDock]::SetWindowPos($move.Handle, [IntPtr]::Zero, $move.Rect.Left, $move.Rect.Top, 0, 0, 0x0015)
            if ($state.LocationEvents -le $move.Count -or $state.MoveError) {
                $state.BrowserResult = "The location hook did not follow the PureRef move. $($state.MoveError)"
            }
            $state.MoveChecked = $true
            $state.LiveMove = $null
            Follow-PureRef
        }
    }
    if ($Test -and (($state.BrowserResult -and $state.DarkModeTask.IsCompleted) -or $clock.Elapsed.TotalSeconds -ge 30)) {
        $target = $state.Target
        if ($target) {
            $sidebarRect = [PureRefDock+Rect]::new()
            [void][PureRefDock]::GetWindowRect($state.Panel, [ref]$sidebarRect)
            if ('Right' -in $state.DockOptions -and $state.ActualDock -ne 'Right') {
                $state.BrowserResult = 'The sidebar did not prefer the right edge at startup.'
            }
            if (![PureRefDock]::IsTopmost($state.Panel)) {
                $state.BrowserResult = 'Windows did not mark the sidebar always on top.'
            }
            if (![PureRefDock]::IsToolWindow($state.Panel) -or ![PureRefDock]::IsSwitcherWindow($state.ControlsHandle)) {
                $state.BrowserResult = 'Windows did not expose exactly one companion surface to the app switcher.'
            }
            if ($state.TaskbarResult -ne 0) {
                $state.BrowserResult = 'Windows did not confirm removal of the separate taskbar button.'
            }
            for ($attempt = 0; $attempt -lt 3; $attempt++) {
                Switch-PanelVisibility
                $hidden = !$window.IsVisible -and $controls.IsVisible
                Switch-PanelVisibility
                if (!$hidden -or !$window.IsVisible -or $state.Collapsed -or ![PureRefDock]::IsAbove($state.ControlsHandle, $state.Panel)) {
                    $state.BrowserResult = 'Collapse and expand did not keep the controls visible above the browser.'
                }
            }
            $side = $state.ActualDock
            $grip = $grips[$side]
            $beforeWidth = $state.Width
            $beforeHeight = $state.Height
            $horizontalChange = if ($side -eq 'Left') { -36 } else { 36 }
            $verticalChange = if ($side -eq 'Up') { -36 } else { 36 }
            $resize = [Windows.Controls.Primitives.DragDeltaEventArgs]::new($horizontalChange, $verticalChange)
            $resize.RoutedEvent = [Windows.Controls.Primitives.Thumb]::DragDeltaEvent
            $grip.RaiseEvent($resize)
            if ($state.Width -le $beforeWidth -and $state.Height -le $beforeHeight) {
                $state.BrowserResult = 'The resize grip did not increase the sidebar size.'
            }
            $corner = if ($side -eq 'Up') { $topCorner } else { $bottomCorner }
            $dragStart = [Windows.Controls.Primitives.DragStartedEventArgs]::new(0, 0)
            $dragStart.RoutedEvent = [Windows.Controls.Primitives.Thumb]::DragStartedEvent
            $corner.RaiseEvent($dragStart)
            $shrinkX = if ($side -eq 'Left') { 2000 } else { -2000 }
            $shrinkY = if ($side -eq 'Up') { 2000 } else { -2000 }
            $cornerDelta = [Windows.Controls.Primitives.DragDeltaEventArgs]::new($shrinkX, $shrinkY)
            $cornerDelta.RoutedEvent = [Windows.Controls.Primitives.Thumb]::DragDeltaEvent
            $corner.RaiseEvent($cornerDelta)
            if ($state.CornerWidth -ne 180 -or $state.CornerHeight -ne 120 -or
                ($side -in 'Up', 'Down' -and $state.HorizontalWidth -ne 180) -or
                ($side -in 'Left', 'Right' -and $state.SideHeight -ne 120)) {
                $state.BrowserResult = 'The corner grip did not resize independently or enforce the minimum size.'
            }
            $area = [PureRefDock]::WorkArea($target.Handle)
            $targetRect = [PureRefDock+Rect]::new()
            [void][PureRefDock]::GetWindowRect($target.Handle, [ref]$targetRect)
            if (!$closeDockButton.IsVisible -or $appLauncherButton.IsVisible -eq [bool]$Portable) {
                $state.BrowserResult = 'The floating buttons did not match the selected build.'
            }
            if ($Portable -and (!$edgeMenu.Items.Contains($browsePureRef) -or
                !$edgeMenu.Items.Contains($autoOpen) -or $autoOpen.IsChecked -or
                !$edgeMenu.Items.Contains($addShortcut))) {
                $state.BrowserResult = 'The portable setup controls are missing from the button menu.'
            }
            if (!$edgeMenu.Template -or !$closeItem.Template -or !$appLauncherButton.FocusVisualStyle) {
                $state.BrowserResult = 'The menu or keyboard focus styling did not load.'
            }
            if ($Portable -and ($edgeMenu.Items.Count -ne 8 -or $edgeMenu.Items[0] -ne $addShortcut -or
                $edgeMenu.Items[1] -ne $addWebsite -or $edgeMenu.Items[4] -ne $autoOpen -or
                $edgeMenu.Items[6] -ne $aboutItem -or $edgeMenu.Items[7] -ne $closeItem)) {
                $state.BrowserResult = 'The portable options were not shown in priority order.'
            }
            $aboutCheck = New-AboutDialog
            if (!$aboutCheck.FindName('AboutPicture').Source -or
                $aboutCheck.FindName('FacebookLink').Tag -ne 'https://web.facebook.com/snuz.boby' -or
                $aboutCheck.FindName('XLink').Tag -ne 'https://x.com/b06yd') {
                $state.BrowserResult = 'The About image or social links did not load.'
            }
            if ($Portable) {
                $missingPathRejected = $false
                try { Enable-PortableAutoOpen }
                catch { $missingPathRejected = $_.Exception.Message -like 'Find the PureRef path first*' }
                $installedPath = (Get-Process -Id $target.Id).Path
                [IO.File]::WriteAllText($pureRefPathFile, $installedPath)
                if (!$missingPathRejected -or (Get-SavedPureRefPath) -ne $installedPath -or
                    $collapseButton.ToolTip -notlike '*Shift + right-click for options*') {
                    $state.BrowserResult = 'The path guard or toggle tooltip did not work.'
                }
                Add-PortableShortcut (Join-Path $env:WINDIR 'explorer.exe')
                Add-PortableShortcut (Join-Path $env:WINDIR 'System32\notepad.exe')
                Follow-PureRef
                $initialIcon = $appLauncherButton.Content.Source
                $click = [Windows.Input.MouseButtonEventArgs]::new(
                    [Windows.Input.Mouse]::PrimaryDevice, [Environment]::TickCount, [Windows.Input.MouseButton]::Right)
                $click.RoutedEvent = [Windows.UIElement]::PreviewMouseRightButtonUpEvent
                $appLauncherButton.RaiseEvent($click)
                $savedShortcuts = [IO.File]::ReadAllText($shortcutFile) | ConvertFrom-Json
                if (!$appLauncherButton.IsVisible -or !$initialIcon -or !$appLauncherButton.Content.Source -or
                    $launcher.Index -ne 0 -or @($savedShortcuts).Count -ne 2) {
                    $state.BrowserResult = "Shortcut test failed. Visible: $($appLauncherButton.IsVisible), first icon: $([bool]$initialIcon), second icon: $([bool]$appLauncherButton.Content.Source), index: $($launcher.Index), saved paths: $(@($savedShortcuts).Count)."
                }
                $survivor = $launcherApps[1].Executable
                Remove-SelectedPortableShortcut
                $savedShortcuts = [IO.File]::ReadAllText($shortcutFile) | ConvertFrom-Json
                if ($launcherApps.Count -ne 1 -or @($savedShortcuts).Count -ne 1 -or
                    @($savedShortcuts)[0] -ne $survivor -or !$appLauncherButton.IsVisible) {
                    $state.BrowserResult = 'Removing the selected shortcut did not preserve the other shortcut.'
                }
            } else {
                $firstIcon = $appLauncherButton.Content.Source
                $launcherClick = [Windows.Input.MouseButtonEventArgs]::new(
                    [Windows.Input.Mouse]::PrimaryDevice, [Environment]::TickCount, [Windows.Input.MouseButton]::Right)
                $launcherClick.RoutedEvent = [Windows.UIElement]::PreviewMouseRightButtonUpEvent
                $appLauncherButton.RaiseEvent($launcherClick)
                $secondIcon = $appLauncherButton.Content.Source
                if (!$firstIcon -or !$secondIcon -or $firstIcon -eq $secondIcon -or $launcherApps[$launcher.Index].Name -ne 'Spotify') {
                    $state.BrowserResult = 'The launcher did not switch from the Deadlock icon to the Spotify icon.'
                }
            }
            $controlsRect = [PureRefDock+Rect]::new()
            [void][PureRefDock]::GetWindowRect($state.ControlsHandle, [ref]$controlsRect)
            $checkedSides = @()
            foreach ($option in $state.DockOptions) {
                $docked = [PureRefDock+Rect]::new()
                [void][PureRefDock]::GetWindowRect($state.Panel, [ref]$docked)
                $overlaps = $docked.Left -lt $targetRect.Right -and $docked.Right -gt $targetRect.Left -and
                            $docked.Top -lt $targetRect.Bottom -and $docked.Bottom -gt $targetRect.Top
                if ($overlaps -or $docked.Left -lt $area.Left -or $docked.Top -lt $area.Top -or
                    $docked.Right -gt $area.Right -or $docked.Bottom -gt $area.Bottom) {
                    $state.BrowserResult = "Docking $($state.ActualDock) overlaps PureRef or leaves the work area."
                }
                if ($state.ActualDock -eq 'Right' -and
                    ($docked.Left -ne [Math]::Max($area.Left, $targetRect.Right) -or $controlsRect.Right -le $docked.Left)) {
                    $state.BrowserResult = 'Right docking left a gap instead of placing the controls over the panel.'
                }
                $checkedSides += $state.ActualDock
                $rightClick = [Windows.Input.MouseButtonEventArgs]::new(
                    [Windows.Input.Mouse]::PrimaryDevice, [Environment]::TickCount, [Windows.Input.MouseButton]::Right)
                $rightClick.RoutedEvent = [Windows.UIElement]::PreviewMouseRightButtonUpEvent
                $collapseButton.RaiseEvent($rightClick)
                $afterControls = [PureRefDock+Rect]::new()
                [void][PureRefDock]::GetWindowRect($state.ControlsHandle, [ref]$afterControls)
                if (!$controlsRect.Equals($afterControls)) { $state.BrowserResult = 'The controls moved when the panel changed sides.' }
            }
            if (@($checkedSides | Sort-Object -Unique).Count -ne $state.DockOptions.Count) {
                $state.BrowserResult = 'The cycle button did not visit every available side.'
            }
            $state.AppliedZoom = $browser.ZoomFactor
            $state.TestResult = "Docked to PureRef window class $([PureRefDock]::ClassName($target.Handle)), panel $($sidebarRect.Right - $sidebarRect.Left) x $($sidebarRect.Bottom - $sidebarRect.Top)."
        }
        if ($target -and $state.BrowserResult -eq 'Pinterest loaded') {
            Switch-PanelVisibility
            if ($window.IsVisible -or !$closeDockButton.IsVisible) {
                $state.BrowserResult = 'The close button was not available with the sidebar hidden.'
            }
            if ($state.Watcher) { $state.Watcher.Dispose(); $state.Watcher = $null }
            $state.Target = $null
            $state.NextSearch = [datetime]::UtcNow.AddSeconds(5)
            $state.MissingSince = [datetime]::UtcNow.AddSeconds(-2)
            Follow-PureRef
        } else {
            $window.Close()
        }
    }
})
$window.Add_SourceInitialized({
    $state.Panel = [Windows.Interop.WindowInteropHelper]::new($window).Handle
    [PureRefDock]::SuppressBorder($state.Panel)
    [PureRefDock]::SetToolWindow($state.Panel)
})
$taskbarCreatedMessage = [PureRefDock]::RegisterWindowMessage('TaskbarButtonCreated')
$controls.Add_SourceInitialized({
    $handle = [Windows.Interop.WindowInteropHelper]::new($controls).Handle
    [PureRefDock]::SuppressBorder($handle)
    $source = [Windows.Interop.HwndSource]::FromHwnd($handle)
    $source.AddHook([Windows.Interop.HwndSourceHook]{
        param($hwnd,$message,$wParam,$lParam,[ref]$handled)
        if ($message -eq $taskbarCreatedMessage) {
            try { $state.TaskbarResult = [PureRefDock]::RemoveTaskbarButton($hwnd) }
            catch { $state.TaskbarResult = -1 }
        }
        return [IntPtr]::Zero
    })
})
$controls.Add_ContentRendered({
    try { $state.TaskbarResult = [PureRefDock]::RemoveTaskbarButton($state.ControlsHandle) }
    catch { $state.TaskbarResult = -1 }
})
$window.Add_ContentRendered({
    $clock.Start()
    if ($Test) {
        $pixels = [byte[]]@(0,0,255,255)
        $bitmap = [Windows.Media.Imaging.BitmapSource]::Create(1,1,96,96,[Windows.Media.PixelFormats]::Bgra32,$null,$pixels,4)
        $file = Save-StagedImage $bitmap
        try {
            $decoded = Save-PinImageBytes ([IO.File]::ReadAllBytes($file))
            try {
                $data = New-ImageDrop $decoded
                if ($data.GetData([Windows.DataFormats]::FileDrop)[0] -ne $decoded) { throw 'Staged image did not produce a file-drop payload.' }
            } finally { [IO.File]::Delete($decoded) }
        } finally { [IO.File]::Delete($file) }
    }
    if ($Portable) {
        if ([IO.File]::Exists($websiteFile)) {
            try {
                $urls = [IO.File]::ReadAllText($websiteFile) | ConvertFrom-Json
                foreach ($value in $urls) {
                    if ($value -isnot [string]) { continue }
                    $url = ConvertTo-WebsiteUrl $value
                    if ($url -and !$savedWebsites.Contains($url)) { $savedWebsites.Add($url) }
                }
            } catch { Write-Warning "Could not load saved websites. $($_.Exception.Message)" }
        }
        Update-WebsiteButtons
    } else { Follow-PureRef }
    $timer.Start()
})
$controls.Add_Closing({
    param($sender,$event)
    if (!$state.Closing) { $event.Cancel = $true }
})
$window.Add_Closed({
    $state.Closing = $true
    $timer.Stop()
    $toggleTimer.Stop()
    if ($Test -and $Portable) {
        [IO.File]::Delete($shortcutFile)
        [IO.File]::Delete($pureRefPathFile)
        [IO.File]::Delete($websiteFile)
    }
    if ($state.Watcher) { $state.Watcher.Dispose() }
    if ($state.LiveMove) {
        $move = $state.LiveMove
        [void][PureRefDock]::SetWindowPos($move.Handle, [IntPtr]::Zero, $move.Rect.Left, $move.Rect.Top, 0, 0, 0x0015)
    }
    $browser.Dispose()
    if ($state.PinClient) { $state.PinClient.Dispose() }
    $controls.Close()
    [Windows.Threading.Dispatcher]::CurrentDispatcher.BeginInvokeShutdown([Windows.Threading.DispatcherPriority]::Background)
})
try {
    $window.Show()
    [Windows.Threading.Dispatcher]::Run()
} finally {
    if ($instance) { $instance.Dispose() }
}
if ($Test) {
    if (!$state.TestResult -or $state.BrowserResult -ne 'Pinterest loaded') {
        throw "Prototype test incomplete. $($state.TestResult) $($state.BrowserResult)"
    }
    if ($state.DarkModeTask.Status -ne 'RanToCompletion') { throw 'WebView2 did not accept the dark rendering setting.' }
    if ($state.PreviewRegistration.Status -ne 'RanToCompletion') { throw 'WebView2 did not register the pin preview.' }
    if (!$state.LinkStatusDisabled) { throw 'The WebView2 link status pop-up was not disabled.' }
    if ([Math]::Abs($state.AppliedZoom - 0.35) -gt 0.001) { throw "WebView2 applied zoom $($state.AppliedZoom) instead of 0.35." }
    if (!$state.SleepVerified) { throw 'WebView2 did not suspend and resume during the test.' }
    if (!$state.BurstVerified) { throw 'The rapid-click test did not complete.' }
    if (!$state.StartupChecked) { throw 'The collapsed startup test did not complete.' }
    if ($Portable -and $OfflineTest -and !$state.WebsiteChecked) { throw 'The website shortcut test did not complete.' }
    if (!$state.ClosedWithPureRef) { throw 'The companion did not close when the PureRef window disappeared.' }
    if ($state.BrowserContent.Status -ne 'RanToCompletion' -or $state.BrowserContent.Result -ne 'true') { throw 'The browser did not report page content.' }
    Write-Output "$($state.TestResult) The browser displayed page content on opening, and the companion closed when the PureRef window disappeared."
}
