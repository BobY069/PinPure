# PinPure
<img width="685" height="575" alt="image (5)" src="https://github.com/user-attachments/assets/eacb36fc-24c9-47f7-8533-9bbffa4b33ce" />

Browse references beside PureRef, explore 3D poses, and build color palettes without leaving your board.

**New in [v0.3.0](https://github.com/BobY069/PinPure/releases/tag/v0.3.0)** · Shift + right-click **+ / −** and choose the icons you want under **Icons**.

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

To change the feed accent color, hold Shift and right-click **+ / −**, choose **Appearance**, pick a color and click **Save**. The picture icon stays monochrome.

Shift + right-click the sidebar toggle and choose **Icons / Artwork feed**. Click the feed icon, then open **Sources** at the top. Paste a link, click **+ Add**, then **Save**. You can mix these sources.

- [The Met](https://www.metmuseum.org/) and [Cleveland Museum of Art](https://www.clevelandart.org/) for open-access landscape artwork.
- Pinterest. Open Pinterest in PinPure and scroll to load pins. Add `pinterest.com` in **Sources** to include images from the open page. Return to the browser and scroll for more pins. PinPure reads up to 250 linked images currently on that page without changing your search or requesting a separate login.
- [Pixiv](https://www.pixiv.net/) for daily illustrations. You can also paste a public artist, artwork, [tag](https://www.pixiv.net/en/tags/landscape/artworks), or daily, weekly or monthly ranking link. PinPure uses Pixiv’s public website data without signing in. Only the first image of each eligible illustration is shown. Hold while dragging until the image file is ready.
- Direct HTTPS RSS, Atom, or JSON Feed URLs that publish image attachments or media links on the same host. The feed follows a published next-page link when available.
- Rule34 is an optional adult-content source (18+). Select **+ Rule34** and hover over **?** for instructions. **Paste key** accepts the full API line with your user ID and key. Keep the key private. Uncheck **Remember on this PC** to keep it only until PinPure exits.

Use **Add website** in the sidebar options to browse websites that don’t publish a compatible image feed. Choose **Browser** in the feed to return to your previous page. Drag a tile into PureRef or right-click it to open the source.

Choose **Random** and click the dice in the header to reshuffle with the same filters. For Rule34, open **Trending** and choose **1 week**, **1 month**, or **1 year**. These windows count back from when the feed opens. Results start with the newest uploads scoring 50 or more, so the first page can look the same across periods.

Choose **Intense** beside **Composition** for grappling, holds, extreme bends, splits and demanding partner poses. It uses Rule34 tags. Click the preset again to reshuffle or **×** to clear it.

The feed loads more as you scroll. On supported sources you can search tags, save exclusions, hide AI-tagged results and play videos. The **Angles** preset uses tags. PinPure does not run local angle detection.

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
