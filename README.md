# PinPure
<img width="685" height="575" alt="image (5)" src="https://github.com/user-attachments/assets/eacb36fc-24c9-47f7-8533-9bbffa4b33ce" />

Browse references beside PureRef, explore 3D poses, and build color palettes without leaving your board.

[Release notes](https://github.com/BobY069/PinPure/releases/latest) · [วิธีใช้ภาษาไทย](./อ่านหน่อยยย.txt)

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

New profiles start with optional icons and **Open with PureRef** turned off. Under **Icons**, enable **Artwork feed**, **Posemaniacs**, or **Color palette**. Use **Appearance** to adjust the accent color, button fade and sidebar slide speed.

[Build and test guide](Source/Wpf/README.md)

## Artwork feed

Browse Pinterest, Pixiv, and Rule34 (18+) in one feed. Drag any image into PureRef.

1. Shift + right-click **+ / −** and enable **Artwork feed** under **Icons**.
2. Open the feed, click **Sources**, add a site, and click **Save**.

For Pinterest, load pins in the sidebar first. For Rule34, hover over **?** for API key help.

## Posemaniacs

Open the figure icon to browse the [official pose viewer](https://www.posemaniacs.com/poses). Choose a pose and move the pointer to the bottom edge to reveal its controls. Scroll over camera or lighting presets to browse them. Right-click the figure icon to return to Pinterest.

| Gesture | Action |
| --- | --- |
| Left-drag | Rotate, including across the window edge |
| Space + left-drag | Pan |
| Ctrl + Space + left-drag | Zoom left to zoom out or right to zoom in |

## Color palette

Click the palette icon to open the bottom bar. Click it again or press **↻** to shuffle. Use the sliders button to choose **Random**, **Analogous**, **Complementary**, **Split complementary**, or **Triadic**. Adjust the count from 2 to 10 with **− / +**. PinPure remembers the mode and count.

Hover over a swatch to see its HEX code, or click to copy. Drag the top edge to resize the bar. Hiding the sidebar keeps your colors. Right-click the palette icon to close the bar.

## License

PinPure's original code is licensed under the [GNU General Public License v3.0 only (GPL-3.0-only)](LICENSE).

The bundled Microsoft WebView2 SDK components retain their [license](Source/webview2/LICENSE.txt) and [third-party notices](Source/webview2/NOTICE.txt). The [release page](https://github.com/BobY069/PinPure/releases/latest) links to the PinPure application source used for the downloadable EXE.
