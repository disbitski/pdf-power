# Removes PDF Power for the current user: files, Start menu shortcut and all registry entries.
$ErrorActionPreference = 'SilentlyContinue'

$dir = Join-Path $env:LOCALAPPDATA 'Programs\PDF Power'
$classes = 'HKCU:\Software\Classes'

Get-Process PDFPower | Where-Object { $_.Path -like "$dir\*" } | ForEach-Object { $_.CloseMainWindow() | Out-Null }
Start-Sleep -Milliseconds 500

Remove-ItemProperty -Path "$classes\.pdf\OpenWithProgids" -Name 'PDFPower.Document'
Remove-Item -Path "$classes\PDFPower.Document" -Recurse -Force
Remove-Item -Path "$classes\Applications\PDFPower.exe" -Recurse -Force
Remove-ItemProperty -Path 'HKCU:\Software\RegisteredApplications' -Name 'PDF Power'
Remove-Item -Path 'HKCU:\Software\PDF Power' -Recurse -Force
Remove-Item -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths\PDFPower.exe' -Recurse -Force
Remove-Item -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PDFPower' -Recurse -Force

Remove-Item -Path (Join-Path ([Environment]::GetFolderPath('Programs')) 'PDF Power.lnk') -Force
Remove-Item -Path $dir -Recurse -Force

Add-Type -Namespace PdfPowerSetup -Name Shell -MemberDefinition '[DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, uint f, System.IntPtr a, System.IntPtr b);'
[PdfPowerSetup.Shell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)

Write-Host "PDF Power has been removed." -ForegroundColor Cyan
