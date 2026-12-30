using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Threading;

[assembly: AssemblyTitle("TriView")]
[assembly: AssemblyProduct("TriView")]
[assembly: AssemblyDescription("Opens PDF, Word and PowerPoint files")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace TriView.App
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            // Another folder for the settings, for example on a USB stick.
            string own = Environment.GetEnvironmentVariable("TRIVIEW_FOLDER"); if (!string.IsNullOrEmpty(own)) AppPaths.Data = Settings.Folder = Path.GetFullPath(own); var files = new List<string>(); foreach (string a in args) files.Add(Full(a)); bool first = Instance.IsFirst(); if (!first && Instance.Send(files)) return 0;
            // Start a little faster by remembering what was compiled the last time.
            try { Directory.CreateDirectory(Settings.Folder); ProfileOptimization.SetProfileRoot(Settings.Folder); ProfileOptimization.StartProfile("startup.profile"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Native.NameProcess("TriView.Viewer"); SystemFonts.Start(); Settings.Load(); var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }; bool telling = false;
            app.DispatcherUnhandledException += delegate(object o, DispatcherUnhandledExceptionEventArgs e) { Log.Write(e.Exception); e.Handled = true; if (telling) return; telling = true; try { Dialogs.Tell(app.MainWindow, "Something went wrong", e.Exception.Message); } finally { telling = false; } };
            Look.Start(app.Resources); var w = new MainWindow(); app.MainWindow = w; if (first) Instance.Listen(delegate(List<string> l) { w.Dispatcher.BeginInvoke(new Action(delegate { foreach (string f in l) w.Open(f); w.ComeForward(); })); });
            app.SessionEnding += delegate { w.Remember(); }; if (first) w.Closed += delegate { Instance.Stop(); }; w.Show(); foreach (string f in files) w.Open(f); return app.Run();
        }

        static string Full(string file) { try { return Path.GetFullPath(file); } catch (ArgumentException) { return file; } catch (NotSupportedException) { return file; } catch (PathTooLongException) { return file; } }
    }
}
