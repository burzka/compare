@echo off
rem Kompilacja BinCompare.exe (wymaga tylko .NET Framework 4.x, wbudowanego w Windows 10/11)
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" -nologo -target:winexe -optimize -codepage:65001 -win32icon:app.ico -out:BinCompare.exe -r:System.Windows.Forms.dll -r:System.Drawing.dll BinCompare.cs HexView.cs ShellMenu.cs
