# PinPure WPF candidate

The `csharp-rewrite` branch contains the .NET WPF port. The existing PowerShell source is the comparison baseline. PureRef and Microsoft Edge WebView2 Runtime are installed separately.

## Build

Use the .NET 8 SDK on Windows. From the repository root, publish both Windows x64 packages.

```powershell
dotnet publish Source/Wpf/PinPure.csproj -c Release -p:PublishProfile=Portable -o Wpf-Packages/portable
dotnet publish Source/Wpf/PinPure.csproj -c Release -p:PublishProfile=FrameworkDependent -o Wpf-Packages/framework-dependent
```

- **Portable** includes .NET 8 and WPF in a compressed `PinPure.exe`.
- **Framework-dependent** uses the installed [.NET 8 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0). It ships the app and WebView2 SDK components in a single `PinPure.exe`.

Both builds use native-only extraction and keep trimming disabled. They require an external PureRef installation and the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). A regular launch uses the existing `%LOCALAPPDATA%\PureRefPinterest` settings and browser profile. Close the beta companion before opening a build with the shared profile. If a startup shortcut already points to the beta, launching the candidate leaves that shortcut in place. Turning on **Open with PureRef** in the candidate explicitly switches the shortcut to the candidate.

## Run the isolated preview

Publish to a separate folder and add the preview marker.

```powershell
dotnet publish Source/Wpf/PinPure.csproj -c Release -p:PublishProfile=Portable -o Wpf-Preview
New-Item -ItemType File -Force Wpf-Preview/PinPure.preview
```

Double-click `Wpf-Preview/PinPure.exe`. Keep `PinPure.preview` beside the EXE. The preview uses its own settings and browser session. Its startup shortcut stays inside the preview profile, so it can follow PureRef during the current Windows session without registering itself for the next sign-in.

## Audit runtime processes

```powershell
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File "Source/Wpf/Audit Runtime.ps1" -Candidate "Wpf-Preview/PinPure.exe"
```

The optional audit uses a stand-in PureRef window and records native process-creation events. It checks manual startup, the generated Startup shortcut, the watcher opening the companion, and startup of the offline WebView2 test. The EXE needs PureRef and WebView2. Custom shortcuts use Windows file associations, so choosing an external script can launch its configured interpreter.

## Compare with the beta

Run from an interactive Windows desktop with WebView2 Runtime installed.

```powershell
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File "Source/Wpf/Compare Beta.ps1" -Candidate "Wpf-Packages/portable/PinPure.exe"
```

Pass `-CandidateOnly` to run feature checks and measure a package without launching the PowerShell baseline.

The comparison uses a temporary stand-in PureRef window, separate profiles, and offline WebView2 content. It times the floating controls and browser load from process start, then samples host CPU and working set over roughly five seconds. The beta starts at its PowerShell entry point, so beta EXE unpacking time is excluded. CPU and RAM exclude the WebView2 subprocesses and PureRef.

The WPF checks cover collapsed startup, dock geometry and cycling, URL and drop formats, settings compatibility, dialog assets, browser settings, suspend and resume, and closing when the test board disappears. Live Pinterest sign-in and dragging into the installed PureRef and Photoshop applications require a manual check.

## Package measurements

One cold run and one warm run per package on the same Windows machine. The cold run starts with an empty .NET extraction directory. The warm run reuses it. Each run uses a fresh WebView2 profile and an offline page. Host working set excludes PureRef and WebView2 subprocesses.

| Package | Download | Extracted by .NET | Controls ready, cold / warm | Browser ready, cold / warm | Host RAM, warm |
| --- | ---: | ---: | ---: | ---: | ---: |
| Previous all-content EXE | 162.73 MB | 152.22 MB | 734 / 422 ms | 1,037 / 766 ms | 140 MiB |
| Portable ZIP with uncompressed EXE | 65.97 MB | 8.38 MB | 420 / 387 ms | 742 / 759 ms | 142 MiB |
| Compressed portable EXE | 72.02 MB | 8.38 MB | 630 / 570 ms | 937 / 869 ms | 239 MiB |
| Framework-dependent EXE | 1.25 MB | 0.17 MB | 543 / 416 ms | 904 / 748 ms | 140 MiB |

The portable ZIP took 1.23 seconds to unpack once. Its extracted EXE is 162.73 MB and matched the tested uncompressed build by SHA-256. To reproduce the ZIP, override compression on the portable profile and archive the EXE.

```powershell
dotnet publish Source/Wpf/PinPure.csproj -c Release -p:PublishProfile=Portable -p:EnableCompressionInSingleFile=false -o Wpf-Packages/portable-uncompressed
Compress-Archive -LiteralPath Wpf-Packages/portable-uncompressed/PinPure.exe -DestinationPath Wpf-Packages/PinPure-portable-win-x64.zip -CompressionLevel Optimal -Force
```

The portable build extracts the five native graphics and desktop runtime libraries and the WebView2 loader. The framework-dependent build extracts only that loader. The bundled dependencies are .NET/WPF for the portable build and the WebView2 SDK for both builds. The .NET SDK lists ILLink as a build dependency with no runtime assets. PureRef and the WebView2 browser runtime are external. [Microsoft single-file deployment documentation](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file)

## Code layout

- `PanelWindow.xaml` and `FloatingControls.cs` render and wire up the desktop UI.
- `DockController.cs` tracks PureRef and lays out the floating windows using `PureRefDock.cs` for Win32 calls.
- `BrowserController.cs` manages WebView2. `Pinterest.js` implements the in-page behavior and `PinTransfer.cs` handles Windows drag and clipboard data.
- `SettingsStore.cs` reads and writes the beta’s settings files. `Program.cs` and `AutoLaunch.cs` handle application startup and the PureRef watcher.
