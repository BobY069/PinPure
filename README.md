# PinPure

PinPure is a Windows companion for PureRef. Browse Pinterest and other reference sites in a sidebar beside your board, then drag images straight into PureRef.

**[Download PinPure.exe](https://github.com/BobY069/PinPure/releases/latest/download/PinPure.exe)** · [Release notes](https://github.com/BobY069/PinPure/releases/latest) · [วิธีใช้ภาษาไทย](./อ่านหน่อยยย.txt)

## Features

- Dock the sidebar on any side of PureRef, resize it, or collapse it when you need more room.
- Sign in to Pinterest in the sidebar and keep your session between launches.
- Drag image files into PureRef or Photoshop, or import a single Pinterest image into PureRef by its direct URL.
- Add other websites and app shortcuts, and launch PinPure automatically with PureRef.

## Requirements

- 64-bit Windows (x64)
- For v0.2.0-beta, install the [.NET 8 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) from Microsoft.
- [PureRef](https://www.pureref.com/)
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)

## Installation

1. Download `PinPure.exe` and put it in a folder where you plan to keep it.
2. Double-click it. If PinPure asks where PureRef is installed, select `PureRef.exe`. PinPure remembers the path.
3. Click **+** beside PureRef to open Pinterest.

Windows may show a SmartScreen prompt because the EXE is unsigned.

## Usage

### Sidebar controls

| Control | Action |
| --- | --- |
| **+ / −** | Show or hide the sidebar |
| Right-click **+ / −** | Move the sidebar to the next side with room |
| Shift + right-click **+ / −** | Open options, add shortcuts or websites, and manage automatic launch |
| **×** | Close PinPure |

**Open with PureRef** is enabled by default once PinPure has a valid PureRef path. You can turn it off in options.

### Pinterest image controls

| On a Pinterest image | Action |
| --- | --- |
| Left-drag | Drop an image file into PureRef or onto an open Photoshop document |
| Right-click | Copy the direct image URL |
| Hold the right mouse button and drag into PureRef | Import one image by its URL. The URL appears beside the cursor during the drag |
| Shift + right-click | Open the browser’s image menu |

Right-click and right-drag use the original-size image when available and fall back to the largest preview PinPure finds.

## About

Created by [Snuz Boby on Facebook](https://web.facebook.com/snuz.boby).

## Build on Windows

With the .NET 8 SDK installed, run this from the repository root.

~~~powershell
dotnet publish Source/Wpf/PinPure.csproj -c Release -o Wpf-Packages/v0.2.0-beta
~~~

The release contains one framework-dependent Windows x64 file named PinPure.exe. PowerShell is used only by optional test tooling. See the [WPF build and test guide](Source/Wpf/README.md).
