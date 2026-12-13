@echo off
rem Builds bin\PDFPower.exe (and copies bin\pdfium.dll) with the C# compiler that ships with Windows (.NET Framework 4.8).
rem No SDK or Visual Studio needed.
setlocal
cd /d "%~dp0"

set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set WM=%WINDIR%\System32\WinMetadata
set CSC=%FW%\csc.exe
if not exist "%CSC%" (
  echo C# compiler not found at %CSC%
  exit /b 1
)

if not exist bin mkdir bin
if not exist obj mkdir obj
if not exist assets mkdir assets

if not exist assets\app.ico (
  echo Generating icon...
  "%CSC%" /nologo /optimize+ /target:exe /out:obj\MakeIcon.exe /r:System.Drawing.dll tools\MakeIcon.cs || exit /b 1
  obj\MakeIcon.exe assets\app.ico || exit /b 1
)

echo Compiling PDF Power...
"%CSC%" /nologo /optimize+ /target:winexe /platform:x64 /out:bin\PDFPower.exe ^
  /win32manifest:src\app.manifest /win32icon:assets\app.ico /resource:assets\app.ico,PdfPower.app.ico ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll ^
  /r:"%FW%\System.Runtime.dll" /r:"%FW%\System.Runtime.WindowsRuntime.dll" /r:"%FW%\System.Threading.Tasks.dll" ^
  /r:"%WM%\Windows.Foundation.winmd" /r:"%WM%\Windows.Data.winmd" /r:"%WM%\Windows.Storage.winmd" /r:"%WM%\Windows.Graphics.winmd" ^
  src\*.cs || exit /b 1

echo Compiling the File Explorer thumbnail handler...
"%CSC%" /nologo /optimize+ /target:library /platform:x64 /out:bin\PDFPowerThumbs.dll ^
  /r:System.Security.dll src\thumbs\*.cs src\PdfiumNative.cs src\PasswordStore.cs || exit /b 1

rem PDFium (Chrome's PDF engine) does the rendering; the Windows engine is the fallback without it.
copy /y third_party\pdfium\pdfium.dll bin\ >nul || exit /b 1

echo Built %~dp0bin\PDFPower.exe (+ PDFPowerThumbs.dll, pdfium.dll)
