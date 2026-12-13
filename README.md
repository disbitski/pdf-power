# PDF Power

A fast, lightweight PDF viewer for Windows 11. View only: no editing. Black and cyan.

- **Renders like Chrome:** pages are drawn by PDFium, the PDF engine inside Chrome, so scanned magazines (JPEG 2000 / JBIG2 images) look right. The PDF engine built into Windows is kept as a fallback.
- **Small and quick:** a ~95 KB exe plus `pdfium.dll` (8 MB), on .NET Framework 4.8, which is part of Windows 11. No runtime to install. Opens a 600-page PDF in about a third of a second.
- **Sharp on 4K:** per-monitor DPI aware. Pages render at your screen's real pixel density at every zoom level.
- **Opens at best fit:** the window starts maximized and the whole first page fills the window height.
- **Doesn't lock the file:** you can overwrite or delete a PDF while it is open (files over 256 MB are read from disk instead).

## Screenshots

### Normal window

The regular reading view, with the File and View menus, page count, and zoom status visible.

![PDF Power in its normal window displaying the December 2026 cover of COMPUTE!'s Gazette, with menus and reading status visible](docs/screenshots/windowed.png)

### Fullscreen viewing

The same PDF in fullscreen, with the window controls, menus, and status bar hidden.

![PDF Power in fullscreen displaying the December 2026 cover of COMPUTE!'s Gazette without window controls or menus](docs/screenshots/fullscreen.png)

### About the magazine

I'm a subscriber to [COMPUTE!'s Gazette](https://www.computesgazette.com/). These screenshots show me reading the December 2026 issue, a real-world example of how I use PDF Power.

Interested in the magazine? [Learn more and subscribe to COMPUTE!'s Gazette](https://www.computesgazette.com/subscribe/).

Magazine cover artwork and content belong to COMPUTE! Publications, Inc. The magazine PDF is not included in this repository.

## Install

Double-click **`Install.cmd`**. It builds the app if needed, then installs it for your user account (no admin):

- copies `PDFPower.exe` and `pdfium.dll` to `%LOCALAPPDATA%\Programs\PDF Power`
- registers it for `.pdf` files, adds a Start menu shortcut and an entry in **Settings > Apps** (with Uninstall)
- opens **Settings > Default apps > PDF Power**: click the box under `.pdf` and choose **PDF Power**

Windows 11 doesn't let installers set the default app for you. Picking PDF Power in that Settings page is a one-time click.
You can also right-click a PDF and choose **Open with > Choose another app > PDF Power > Always**.

To uninstall, use **Settings > Apps > Installed apps > PDF Power > Uninstall**.

## Keys

| Key | Action |
|---|---|
| `F` | Fullscreen (only the PDF). `F` or `Esc` to leave |
| `Z` | Zoom in 20% at the mouse pointer |
| `Shift+Z` | Reset zoom to best fit |
| `-` / `+` | Zoom out / in |
| `Up` / `Down` | Scroll |
| `Right` / `Left` | Next / previous page |
| `PgUp` / `PgDn`, `Space` / `Shift+Space` | Scroll by a screen |
| `Home` / `End` | First / last page |
| `Ctrl+O` | Open |
| `Ctrl+P` | Print |
| `Ctrl+Q` | Quit |

Mouse: the wheel scrolls, `Ctrl`+wheel zooms at the pointer, `Shift`+wheel scrolls sideways, and you can drag the page to pan.
You can also drop a PDF onto the window to open it. Everything is also in the **File** and **View** menus.

## Build

```
build.cmd
```

Uses the C# compiler that comes with Windows (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`), so no SDK or Visual Studio is needed. Output: `bin\PDFPower.exe`, with `pdfium.dll` copied next to it from `third_party/pdfium`.

## How it works

- `src/PdfDoc.cs`: opens a PDF with PDFium (`src/PdfiumEngine.cs`), falling back to `Windows.Data.Pdf` (`src/WinRtEngine.cs`) if `pdfium.dll` is missing or can't open the file. The Windows engine smears some JPEG 2000 scans, which is why PDFium comes first.
- `src/PdfView.cs`: continuous page view. Pages are drawn from 1024 px tiles at the exact zoom level, so text stays crisp and memory stays flat. Low-res previews show while tiles render. The next and previous pages are rendered ahead of time so paging is instant.
- `src/MainForm.cs`: window, menus, hotkeys, fullscreen and status bar. `src/PdfPrinter.cs`: printing at up to 300 dpi, with portrait or landscape chosen per page.
- `tools/make_sample_pdf.py` generates `samples/sample.pdf`, a 12-page test document with mixed page sizes.

## Third-party

`third_party/pdfium` holds `pdfium.dll` from [bblanchon/pdfium-binaries](https://github.com/bblanchon/pdfium-binaries) (release chromium/8206, MIT). PDFium itself is BSD-3-Clause; its license and those of its bundled libraries are in `third_party/pdfium/licenses`.
