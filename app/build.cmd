@echo off
rem Builds Switchboard.exe with the C# compiler that ships with Windows.
rem The Windows Runtime references are for the Bluetooth listener (AirPods); they too are part of Windows 10 and 11.
setlocal
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set WM=%WINDIR%\System32\WinMetadata
set GAC=%WINDIR%\Microsoft.NET\assembly\GAC_MSIL
"%FW%\csc.exe" /nologo /target:winexe /optimize+ /out:"%~dp0Switchboard.exe" /win32icon:"%~dp0Switchboard.ico" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:"%WM%\Windows.Devices.winmd" /r:"%WM%\Windows.Foundation.winmd" /r:"%WM%\Windows.Storage.winmd" /r:"%WM%\Windows.Media.winmd" /r:"%FW%\System.Runtime.WindowsRuntime.dll" /r:"%GAC%\System.Runtime\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Runtime.dll" /r:"%GAC%\System.Runtime.InteropServices.WindowsRuntime\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Runtime.InteropServices.WindowsRuntime.dll" "%~dp0Switchboard.cs" "%~dp0SwitchboardWindow.cs"
