# PinPure WPF build and tests

PureRef and Microsoft Edge WebView2 Runtime are installed separately.

## Build v0.3.0

Use the .NET 8 SDK on Windows. From the repository root, run:

~~~powershell
dotnet publish Source/Wpf/PinPure.csproj -c Release -o Wpf-Packages/v0.3.0
~~~

The only release asset is the framework-dependent Windows x64 PinPure.exe. Install the [.NET 8 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0), PureRef, and the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). The app uses the existing settings and browser profile in %LOCALAPPDATA%\PureRefPinterest. PowerShell is used only by optional test scripts.

## Run the isolated preview

Publish to a separate folder and add the preview marker.

```powershell
dotnet publish Source/Wpf/PinPure.csproj -c Release -o Wpf-Preview
New-Item -ItemType File -Force Wpf-Preview/PinPure.preview
```

Double-click `Wpf-Preview/PinPure.exe`. Keep `PinPure.preview` beside the EXE. The preview uses its own settings and browser session. Enabling **Open with PureRef** creates a separate Windows Startup shortcut for this preview. The test scripts use temporary profiles.

## Audit runtime processes

```powershell
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File "Source/Wpf/Audit Runtime.ps1" -Candidate "Wpf-Preview/PinPure.exe"
```

The optional audit uses a stand-in PureRef window and records native process-creation events. It checks manual startup, the generated Startup shortcut, the watcher opening the companion, and startup of the offline WebView2 test. The EXE needs PureRef and WebView2. Custom shortcuts use Windows file associations, so choosing an external script can launch its configured interpreter.

## Test docking and browser behavior

Run from an interactive Windows desktop with WebView2 Runtime installed.

```powershell
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File "Source/Wpf/Test Wpf.ps1" -Candidate "Wpf-Packages/v0.3.0/PinPure.exe"
```

The test uses a stand-in PureRef window, an isolated profile, and offline WebView2 content. It reports launch timing, average host CPU, and host working set.

The WPF checks cover collapsed startup, dock geometry and cycling, URL and drop formats, settings compatibility, dialog assets, browser settings, suspend and resume, and closing when the test board disappears. Live Pinterest sign-in and dragging into the installed PureRef and Photoshop applications require a manual check.

Add `-LiveArtwork` to the WPF test command for the museum feeds or `-PixivArtwork` for public Pixiv illustrations. Both checks load thumbnails and scroll to another page over the network.

## Code layout

- `PanelWindow.xaml` and `FloatingControls.cs` render and wire up the desktop UI.
- `DockController.cs` tracks PureRef and lays out the floating windows using `PureRefDock.cs` for Win32 calls.
- `BrowserController.cs` manages WebView2. `Pinterest.js` implements the in-page behavior and `PinTransfer.cs` handles Windows drag and clipboard data.
- `SettingsStore.cs` reads and writes the beta’s settings files. `Program.cs` and `AutoLaunch.cs` handle application startup and the PureRef watcher.
