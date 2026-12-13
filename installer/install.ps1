# Installs PDF Power for the current user (no admin needed) and registers it for .pdf files.
#   - copies PDFPower.exe, PDFPowerThumbs.dll and pdfium.dll to %LOCALAPPDATA%\Programs\PDF Power
#   - registers it as a .pdf handler and as File Explorer's .pdf thumbnail handler (cover pages), adds a Start menu shortcut and an entry in Settings > Apps
#   - opens Settings so you can make it the default for .pdf (Windows requires you to click that yourself)
param([switch]$NoSettings)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$source = Join-Path $root 'bin\PDFPower.exe'
if (-not (Test-Path $source)) { throw "bin\PDFPower.exe not found. Run build.cmd first." }

$appName = 'PDF Power'
$progId  = 'PDFPower.Document'
$dir     = Join-Path $env:LOCALAPPDATA 'Programs\PDF Power'
$exe     = Join-Path $dir 'PDFPower.exe'

New-Item -ItemType Directory -Force -Path $dir | Out-Null

# Explorer's thumbnail process (dllhost) keeps the thumbnail handler loaded for a while; stop only the
# ones that have it loaded so its files can be replaced. Explorer starts a new one when it needs it.
function Stop-ThumbnailHosts {
    Get-Process dllhost -ErrorAction SilentlyContinue |
        Where-Object { try { $_.Modules.FileName -like "$dir\*" } catch { $false } } |
        Stop-Process -Force -ErrorAction SilentlyContinue
}
function Copy-AppFiles {
    Copy-Item $source $exe -Force
    foreach ($f in 'pdfium.dll', 'PDFPowerThumbs.dll') { Copy-Item (Join-Path $root "bin\$f") (Join-Path $dir $f) -Force }
}
try {
    Copy-AppFiles
} catch {
    Stop-ThumbnailHosts
    Start-Sleep -Milliseconds 500
    try { Copy-AppFiles } catch { throw "Could not replace the files in $dir. Close all PDF Power windows and run the installer again." }
}
Copy-Item (Join-Path $PSScriptRoot 'uninstall.ps1') (Join-Path $dir 'uninstall.ps1') -Force

function Set-Key([string]$path, [hashtable]$values) {
    if (-not (Test-Path $path)) { New-Item -Path $path -Force | Out-Null }
    foreach ($name in $values.Keys) {
        if ($name -eq '') { Set-Item -Path $path -Value $values[$name] }
        else { New-ItemProperty -Path $path -Name $name -Value $values[$name] -PropertyType String -Force | Out-Null }
    }
}

$classes = 'HKCU:\Software\Classes'
$open    = "`"$exe`" `"%1`""
$icon    = "`"$exe`",0"

# The file type PDF Power offers
Set-Key "$classes\$progId" @{ '' = 'PDF Document'; 'FriendlyTypeName' = 'PDF Document' }
Set-Key "$classes\$progId\DefaultIcon" @{ '' = $icon }
Set-Key "$classes\$progId\shell\open" @{ 'FriendlyAppName' = $appName }
Set-Key "$classes\$progId\shell\open\command" @{ '' = $open }

# Offer it for .pdf (shows in "Open with" and the default-apps list)
Set-Key "$classes\.pdf\OpenWithProgids" @{ $progId = '' }

# Describe the app itself
Set-Key "$classes\Applications\PDFPower.exe" @{ 'FriendlyAppName' = $appName }
Set-Key "$classes\Applications\PDFPower.exe\SupportedTypes" @{ '.pdf' = '' }
Set-Key "$classes\Applications\PDFPower.exe\DefaultIcon" @{ '' = $icon }
Set-Key "$classes\Applications\PDFPower.exe\shell\open\command" @{ '' = $open }

# Registered application (lets Settings > Default apps list PDF Power)
Set-Key 'HKCU:\Software\PDF Power\Capabilities' @{
    'ApplicationName' = $appName
    'ApplicationDescription' = 'Fast, lightweight PDF viewer'
    'ApplicationIcon' = $icon
}
Set-Key 'HKCU:\Software\PDF Power\Capabilities\FileAssociations' @{ '.pdf' = $progId }
Set-Key 'HKCU:\Software\RegisteredApplications' @{ $appName = 'Software\PDF Power\Capabilities' }

# Run box / command line: "pdfpower file.pdf"
Set-Key 'HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths\PDFPower.exe' @{ '' = $exe; 'Path' = $dir }

# Settings > Apps entry with Uninstall
$size = [int]((Get-Item $exe).Length / 1KB)
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PDFPower'
Set-Key $uninstallKey @{
    'DisplayName' = $appName
    'DisplayIcon' = $icon
    'DisplayVersion' = '1.0.0'
    'Publisher' = $appName
    'InstallLocation' = $dir
    'UninstallString' = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$dir\uninstall.ps1`""
}
New-ItemProperty -Path $uninstallKey -Name 'NoModify' -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name 'NoRepair' -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name 'EstimatedSize' -Value $size -PropertyType DWord -Force | Out-Null

# Start menu shortcut
$programs = [Environment]::GetFolderPath('Programs')
$shell = New-Object -ComObject WScript.Shell
$lnk = $shell.CreateShortcut((Join-Path $programs 'PDF Power.lnk'))
$lnk.TargetPath = $exe
$lnk.WorkingDirectory = $dir
$lnk.IconLocation = "$exe,0"
$lnk.Description = 'Fast, lightweight PDF viewer'
$lnk.Save()

# File Explorer thumbnails: a .NET COM thumbnail handler that draws page 1. Explorer runs it in its own
# isolated process and reads the cover from the PDF; nothing is written into the files.
$thumbClsid = '{8E8824D5-31F8-4E62-906D-F885D40F8DA6}'
$thumbIid   = '{e357fccd-a995-4576-b01f-234630154e96}'   # IThumbnailProvider
$server = @{
    'Class'          = 'PdfPower.Thumbnails.ThumbnailProvider'
    'Assembly'       = 'PDFPowerThumbs, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null'
    'RuntimeVersion' = 'v4.0.30319'
    'CodeBase'       = 'file:///' + (Join-Path $dir 'PDFPowerThumbs.dll').Replace('\', '/')
}
Set-Key "$classes\CLSID\$thumbClsid" @{ '' = 'PDF Power Thumbnail Provider' }
Set-Key "$classes\CLSID\$thumbClsid\InprocServer32" ($server + @{ '' = 'mscoree.dll'; 'ThreadingModel' = 'Both' })
Set-Key "$classes\CLSID\$thumbClsid\InprocServer32\1.0.0.0" $server
Set-Key "$classes\CLSID\$thumbClsid\Implemented Categories\{62C8FE65-4EBB-45E7-B440-6E39B2CDBF29}" @{}
Set-Key "$classes\.pdf\ShellEx\$thumbIid" @{ '' = $thumbClsid }
Set-Key "$classes\$progId\ShellEx\$thumbIid" @{ '' = $thumbClsid }

# Tell Explorer that file associations changed
Add-Type -Namespace PdfPowerSetup -Name Shell -MemberDefinition '[DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, uint f, System.IntPtr a, System.IntPtr b);'
[PdfPowerSetup.Shell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)

Write-Host ""
Write-Host "PDF Power installed to $dir" -ForegroundColor Cyan
Write-Host ""
Write-Host "Last step: make it the default for .pdf files." -ForegroundColor Cyan
Write-Host "Windows only lets you do this yourself. In the Settings page that opens, click the box"
Write-Host "under '.pdf' (it probably says Microsoft Edge or Chrome) and choose PDF Power."
Write-Host "Alternatively: right-click any PDF > Open with > Choose another app > PDF Power > Always."
if (-not $NoSettings) {
    Start-Process 'ms-settings:defaultapps?registeredAppUser=PDF%20Power'
}
