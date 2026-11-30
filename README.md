# PinPure
<img width="685" height="575" alt="image (5)" src="https://github.com/user-attachments/assets/eacb36fc-24c9-47f7-8533-9bbffa4b33ce" />

Browse Pinterest and other reference sites beside your PureRef board. Drag images into PureRef or Photoshop.

**[Download PinPure.exe](https://github.com/BobY069/PinPure/releases/latest/download/PinPure.exe)** · [Release notes](https://github.com/BobY069/PinPure/releases/latest) · [วิธีใช้ภาษาไทย](./อ่านหน่อยยย.txt)

## Setup

1. Download `PinPure.exe` from the [latest release](https://github.com/BobY069/PinPure/releases/latest).
2. Install [PureRef](https://www.pureref.com/), the [.NET 8 Desktop Runtime (Windows x64)](https://dotnet.microsoft.com/en-us/download/dotnet/8.0), and the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/).
3. Open `PinPure.exe`. If prompted, select `PureRef.exe`.
4. Click **+** next to PureRef to open the sidebar.

## Controls

- Click **+ / −** to show or hide the sidebar. Right-click it to move the sidebar. Hold **Shift** and right-click it for settings, websites, and shortcuts.
- Left-drag a Pinterest image with the default browser gesture.
- Right-drag a Pinterest image to drop a PNG into PureRef or an open Photoshop document. Right-click to copy its image URL.
- Resize the sidebar from either outer corner. Click **×** to close PinPure.

Use **Appearance** in the options menu to adjust the button fade and sidebar slide speed.

[Build and test guide](Source/Wpf/README.md)

## License

PinPure's original code is licensed under the [GNU General Public License v3.0 only (GPL-3.0-only)](LICENSE).

The bundled Microsoft WebView2 SDK components retain their [license](Source/webview2/LICENSE.txt) and [third-party notices](Source/webview2/NOTICE.txt). The [release page](https://github.com/BobY069/PinPure/releases/latest) links to the PinPure application source used for the downloadable EXE.
