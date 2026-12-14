# PDF Power

A fast, lightweight PDF viewer for Windows 11. View only: no editing. Black and cyan.

- **PDFium-first rendering:** pages are drawn by [PDFium](https://pdfium.googlesource.com/pdfium/), the PDF engine used by Chrome. This fixes the smeared or streaked JPEG 2000 / JBIG2 magazine scans encountered with the Windows renderer. The built-in Windows PDF engine remains a fallback.
- **Small, local install:** the viewer and thumbnail handler use .NET Framework 4.8, included with Windows 11, plus the bundled `pdfium.dll` (about 8 MB). No extra .NET runtime or Chrome installation is needed.
- **Sharp on 4K:** per-monitor DPI aware. Pages render at your screen's real pixel density at every zoom level.
- **Opens at best fit:** the window starts maximized and the whole first page fills the window height.
- **Cover thumbnails in File Explorer:** browse PDFs by their first-page covers instead of plain icons. Generate thumbnails automatically while browsing or opening PDFs, or fill the cache for selected files and folders from the File menu. The PDFs are not modified.
- **Cover sheets:** export a folder's covers as one JPEG or PNG, three per row on a black background, with naturally sorted filenames. Great for a magazine collection.
- **Remembered PDF passwords:** unlock a PDF once and reuse its saved password for reading, thumbnails, and cover sheets. Passwords are encrypted with Windows' per-user DPAPI protection, with a menu command to forget them.
- **Doesn't lock the file:** you can overwrite or delete a PDF while it is open (files over 256 MB are read from disk instead).

## Screenshots

### Normal window

The regular reading view, with the File and View menus, page count, and zoom status visible.

![PDF Power in its normal window displaying the December 2026 cover of COMPUTE!'s Gazette, with menus and reading status visible](docs/screenshots/windowed.png)

### Fullscreen viewing

The same PDF in fullscreen, with the window controls, menus, and status bar hidden.

![PDF Power in fullscreen displaying the December 2026 cover of COMPUTE!'s Gazette without window controls or menus](docs/screenshots/fullscreen.png)

### File Explorer cover thumbnails

COMPUTE!'s Gazette issues appear as cover previews in Windows File Explorer, with PDF Power's cyan file-type icon. The thumbnail handler renders page one without changing the PDFs.

![Windows File Explorer showing COMPUTE!'s Gazette PDF cover thumbnails with PDF Power's cyan file-type icon](docs/screenshots/compute-thumbnails-fileexplorer.png)

### Cover sheets

An excerpt from a cover sheet generated from a magazine folder: three covers per row, a black background, and filenames beneath the covers. **File > Create Cover Sheet...** exports the sheet as JPEG or PNG.

![PDF Power cover-sheet excerpt showing COMPUTE!'s Gazette magazine covers in three columns on a black background, with filenames beneath them](docs/screenshots/compute-coversheet.png)

### About the magazine

I'm a subscriber to [COMPUTE!'s Gazette](https://www.computesgazette.com/). These screenshots show the December 2026 issue in the reader and covers from my magazine collection in Explorer and a generated cover sheet: real examples of how I use PDF Power.

Interested in the magazine? [Learn more and subscribe to COMPUTE!'s Gazette](https://www.computesgazette.com/subscribe/).

Magazine cover artwork and content belong to COMPUTE! Publications, Inc. The magazine PDF is not included in this repository.

## Install

Double-click **`Install.cmd`**. It builds the app if needed, then installs it for your user account (no admin):

- copies `PDFPower.exe`, `PDFPowerThumbs.dll` and `pdfium.dll` to `%LOCALAPPDATA%\Programs\PDF Power`
- registers it for `.pdf` files and as File Explorer's `.pdf` thumbnail handler, adds a Start menu shortcut and an entry in **Settings > Apps** (with Uninstall)
- opens **Settings > Default apps > PDF Power**: click the box under `.pdf` and choose **PDF Power**

Windows 11 doesn't let installers set the default app for you. Picking PDF Power in that Settings page is a one-time click.
You can also right-click a PDF and choose **Open with > Choose another app > PDF Power > Always**.

To uninstall, use **Settings > Apps > Installed apps > PDF Power > Uninstall**.

### Updating an existing install

Close PDF Power, update your project folder to the latest source, run **`build.cmd`**, and then run **`Install.cmd`** again. Rebuilding first matters: the installer only builds when `bin\PDFPower.exe` is missing. Reinstalling copies the current viewer, PDFium library, and thumbnail handler and registers the Explorer integration.

## Cover thumbnails and cover sheets

**Thumbnails.** Once installed, File Explorer can draw PDF covers in Medium icons view or larger. PDF Power also requests a thumbnail for a PDF you open. To prepare a collection ahead of time, use **File > Generate Thumbnails > For a Folder...** (including subfolders) or **For Files...** (selected PDFs). Explorer keeps the results in its own thumbnail cache; the PDF files are not changed. Password-protected PDFs can show their cover after you've unlocked them in PDF Power and the password has been saved. Files that cannot be opened or rendered may still show a generic icon.

**Saved passwords.** After a successful unlock, PDF Power saves the password locally under `HKCU\Software\PDF Power\Passwords`, encrypted with Windows DPAPI's [CurrentUser protection](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.dataprotectionscope). The app, cover-sheet generator, and Explorer handler try the saved password before asking again. Explorer's handler cannot display a password prompt, so unlock the document in PDF Power first.

Entries use a SHA-256 fingerprint of the file length and its first and last 64 KB, rather than the filename: Explorer supplies the handler with a stream, not the PDF's path. This is Windows-account-level protection, not a separate app master password. **File > Forget Saved Passwords...** clears the saved records, and uninstalling removes them too. Forgetting a password does not remove the PDF's own protection or erase covers already in Explorer's thumbnail cache.

**Cover sheets.** **File > Create Cover Sheet...** asks for a folder and saves one JPEG or PNG with the cover of every PDF in it: three per row, the folder name on top and each file name under its cover. Files are in File Explorer's natural order, so `Issue-2` comes before `Issue-10`. Password-protected PDFs use their saved password, or ask for it (and get a placeholder if you skip them).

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

Uses the C# compiler that comes with Windows (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`), so no SDK or Visual Studio is needed. Output: `bin\PDFPower.exe` and the thumbnail handler `bin\PDFPowerThumbs.dll`, with `pdfium.dll` copied next to them from `third_party/pdfium`.

## How it works

- `src/PdfDoc.cs`: opens a PDF with PDFium (`src/PdfiumEngine.cs`), falling back to `Windows.Data.Pdf` (`src/WinRtEngine.cs`) if `pdfium.dll` is missing or can't open the file. The Windows engine smears some JPEG 2000 scans, which is why PDFium comes first.
- `src/PdfView.cs`: continuous page view. Pages are drawn from 1024 px tiles at the exact zoom level, so text stays crisp and memory stays flat. Low-res previews show while tiles render. The next and previous pages are rendered ahead of time so paging is instant.
- `src/MainForm.cs`: window, menus, hotkeys, fullscreen and status bar. `src/PdfPrinter.cs`: printing at up to 300 dpi, with portrait or landscape chosen per page.
- `src/thumbs/ThumbnailProvider.cs`: the File Explorer thumbnail handler (`IThumbnailProvider`), a .NET COM class that Explorer runs in its isolated thumbnail process. It reads the PDF through the stream Explorer passes in and renders page 1 with PDFium. `src/ExplorerThumbnails.cs` fills Explorer's thumbnail cache through `IThumbnailCache`; `src/CoverSheet.cs` lays out cover sheets.
- `src/PasswordStore.cs`: shared password lookup for the viewer, cover sheets, and Explorer handler, using DPAPI `CurrentUser` encryption and content-based fingerprints.
- `tools/make_sample_pdf.py` generates `samples/sample.pdf`, a 12-page test document with mixed page sizes.

## Third-party

`third_party/pdfium` holds `pdfium.dll` from [bblanchon/pdfium-binaries](https://github.com/bblanchon/pdfium-binaries) (release chromium/8206, MIT). PDFium itself is BSD-3-Clause; its license and those of its bundled libraries are in `third_party/pdfium/licenses`.

## License

PDF Power's original project code is available under the [MIT License](LICENSE).
Copyright (c) 2026 Dave Isbitski.

Third-party components retain their own licenses and notices. The project
license does not replace the [pdfium-binaries license](third_party/pdfium/LICENSE)
or the [PDFium and bundled-library notices](third_party/pdfium/licenses/).

The MIT license does not cover third-party artwork, magazine content, logos, or
trademarks shown in the screenshots, including COMPUTE!'s Gazette covers and
content. Those remain with their respective owners; this repository does not
grant permission to reuse them. The magazine PDFs are not distributed here.
