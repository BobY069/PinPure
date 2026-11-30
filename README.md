# PinPure

PinPure is a Windows companion that docks Pinterest and other websites beside PureRef.

## Try the beta

Download [PinPure.exe for Windows x64](https://github.com/BobY069/PinPure/releases/download/v0.1.0-beta/PinPure.exe) from the [v0.1.0-beta prerelease](https://github.com/BobY069/PinPure/releases/tag/v0.1.0-beta). You need 64-bit Windows, PureRef, and the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/).

1. Put the EXE somewhere you plan to keep it and double-click it.
2. If PureRef is not detected, browse to `PureRef.exe`. PinPure remembers the path.
3. Click **+** beside PureRef to open Pinterest.

PinPure uses its own browser profile. Sign in inside the sidebar if you want it to remember your Pinterest session. The beta EXE is unsigned, so Windows may show a SmartScreen prompt.

| Control | Action |
| --- | --- |
| **+ / −** | Show or hide the sidebar |
| Right-click **+ / −** | Move the sidebar to the next side with room |
| Shift + right-click **+ / −** | Open options, add shortcuts or websites, and manage automatic launch |
| **×** | Close PinPure |

**Open with PureRef** is enabled by default once PinPure has a valid PureRef path. You can turn it off in options. For Thai instructions, see [อ่านหน่อยยย.txt](./อ่านหน่อยยย.txt).

## Drag images from Pinterest

These controls describe the latest local build. The linked `v0.1.0-beta` download is an earlier build.

| On a Pinterest image | Action |
| --- | --- |
| Left-drag | Drop an image file into PureRef or onto an open Photoshop document |
| Right-click | Copy the direct image URL |
| Hold the right mouse button and drag into PureRef | Import a single image by its URL. The URL appears beside the cursor during the drag |
| Shift + right-click | Open the browser’s image menu |

For right-click and right-drag, PinPure uses the original-size image when available and falls back to the largest preview it finds. Pinterest’s logos and share icons are skipped.

## Build on Windows

From the repository root, run the following in Windows PowerShell. The build uses the Windows .NET Framework C# compiler and outputs `PinPure.exe` at the root.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\Source\Build Portable.ps1"
```

WebView2 SDK libraries and their license and notice files are in [Source/webview2](./Source/webview2). PinPure stores its WebView2 browser profile and personal settings under `%LOCALAPPDATA%\PureRefPinterest`.
