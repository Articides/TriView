@echo off
rem Builds the test program tests\tv.exe from the sources of TriView and of the tests.
cd /d "%~dp0.."
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%FW%\csc.exe" /nologo /target:exe /platform:x64 /unsafe+ /optimize+ /nowarn:649 /main:TriView.Tests.Tool /out:tests\tv.exe /resource:src\Data\glyphlist.txt,glyphlist.txt /resource:src\Data\presets.txt,presets.txt /resource:src\App\app.ico,app.ico /resource:src\App\Styles.xaml,styles.xaml /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\PresentationFramework.dll" /r:"%FW%\WPF\WindowsBase.dll" /r:"%FW%\WPF\ReachFramework.dll" /r:"%FW%\WPF\System.Printing.dll" /r:"%FW%\System.Xaml.dll" /r:"%FW%\System.Drawing.dll" /r:"%FW%\System.Windows.Forms.dll" /r:"%FW%\System.Xml.Linq.dll" /r:"%FW%\System.IO.Compression.dll" /recurse:src\*.cs /recurse:tests\*.cs
