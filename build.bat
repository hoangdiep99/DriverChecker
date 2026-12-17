@echo off
chcp 65001 >nul
echo ================================================================
echo     BIÊN DỊCH DRIVER CHECKER v5.0 PRO VỚI .NET CSC CÓ SẴN
echo ================================================================
echo.

set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
    set CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe
)

if not exist "%CSC%" (
    echo [LOI] Khong tim thay csc.exe tren he thong!
    pause
    exit /b 1
)

set REFDIR=C:\Windows\Microsoft.NET\Framework64\v4.0.30319
if not exist "Release" mkdir "Release"

echo [*] Dang bien dich Release\DriverChecker.exe v5.0 Pro...
"%CSC%" /nologo /target:winexe /out:"Release\DriverChecker.exe" /platform:anycpu /codepage:65001 ^
    /win32manifest:"src\DriverChecker.exe.manifest" ^
    /win32icon:"src\app.ico" ^
    /r:"%REFDIR%\System.Management.dll" ^
    /r:"%REFDIR%\System.Windows.Forms.dll" ^
    /r:"%REFDIR%\System.Drawing.dll" ^
    /r:"%REFDIR%\System.ServiceProcess.dll" ^
    /r:"%REFDIR%\System.IO.Compression.dll" ^
    /r:"%REFDIR%\System.IO.Compression.FileSystem.dll" ^
    /r:"%REFDIR%\System.Xml.dll" ^
    /r:"%REFDIR%\Microsoft.CSharp.dll" ^
    /r:"%REFDIR%\System.Core.dll" ^
    /r:"%REFDIR%\System.dll" ^
    src\*.cs

if %errorLevel% equ 0 (
    echo [OK] Bien dich thanh cong! File: Release\DriverChecker.exe
) else (
    echo [LOI] Bien dich that bai.
)

echo.
pause
