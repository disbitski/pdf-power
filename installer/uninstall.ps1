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

# File Explorer thumbnail handler (only remove the .pdf hook if it still points at ours)
$thumbClsid = '{8E8824D5-31F8-4E62-906D-F885D40F8DA6}'
$thumbHook  = "$classes\.pdf\ShellEx\{e357fccd-a995-4576-b01f-234630154e96}"
if ((Get-ItemProperty -Path $thumbHook).'(default)' -eq $thumbClsid) { Remove-Item -Path $thumbHook -Force }
Remove-Item -Path "$classes\CLSID\$thumbClsid" -Recurse -Force

Remove-Item -Path (Join-Path ([Environment]::GetFolderPath('Programs')) 'PDF Power.lnk') -Force
# Explorer's thumbnail process may still have the handler loaded; stop only those so the folder can go.
Get-Process dllhost | Where-Object { try { $_.Modules.FileName -like "$dir\*" } catch { $false } } | Stop-Process -Force
Start-Sleep -Milliseconds 300
Remove-Item -Path $dir -Recurse -Force

Add-Type -Namespace PdfPowerSetup -Name Shell -MemberDefinition '[DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, uint f, System.IntPtr a, System.IntPtr b);'
[PdfPowerSetup.Shell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)

Write-Host "PDF Power has been removed." -ForegroundColor Cyan
