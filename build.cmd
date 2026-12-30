@echo off
rem Builds TriView.exe with the C# compiler that is part of Windows. Nothing else is needed.
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%FW%\csc.exe" /nologo /target:winexe /platform:x64 /unsafe+ /optimize+ /nowarn:649 /out:TriView.exe /win32manifest:src\App\app.manifest /resource:src\Data\glyphlist.txt,glyphlist.txt /resource:src\Data\presets.txt,presets.txt /win32icon:src\App\app.ico /resource:src\App\app.ico,app.ico /resource:src\App\Styles.xaml,styles.xaml /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\PresentationFramework.dll" /r:"%FW%\WPF\WindowsBase.dll" /r:"%FW%\WPF\ReachFramework.dll" /r:"%FW%\WPF\System.Printing.dll" /r:"%FW%\System.Xaml.dll" /r:"%FW%\System.Drawing.dll" /recurse:src\*.cs
