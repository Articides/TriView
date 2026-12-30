using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace TriView.App
{
    /// <summary>One window for all files: a second start hands its files to the program that is already running.</summary>
    static class Instance
    {
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint process);

        static Mutex mutex; static string name; static SecurityIdentifier user; static volatile bool stopping;

        /// <summary>True when no other TriView of this person is running with the same settings.</summary>
        public static bool IsFirst()
        {
            using (WindowsIdentity i = WindowsIdentity.GetCurrent()) user = i.User; uint hash = 2166136261; foreach (char c in Settings.Folder.ToLowerInvariant()) hash = unchecked((hash ^ c) * 16777619); int session; using (Process p = Process.GetCurrentProcess()) session = p.SessionId;
            name = "TriView-" + user.Value + "-" + session + "-" + hash.ToString("x"); bool made; try { mutex = new Mutex(true, @"Local\" + name, out made); } catch (UnauthorizedAccessException) { return false; } return made;
        }

        /// <summary>Sends files to the running program. False when it does not answer.</summary>
        public static bool Send(IEnumerable<string> files)
        {
            try
            {
                using (var p = new NamedPipeClientStream(".", name, PipeDirection.Out))
                {
                    p.Connect(4000); uint id; if (GetNamedPipeServerProcessId(p.SafePipeHandle, out id)) Native.AllowSetForegroundWindow((int)id); var s = new StringBuilder(); foreach (string f in files) s.Append(f).Append('\n'); byte[] b = Encoding.UTF8.GetBytes(s.ToString()); p.Write(b, 0, b.Length); p.Flush(); p.WaitForPipeDrain();
                }
                return true;
            }
            catch (TimeoutException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>Waits for files from later starts. The action runs on a thread of its own.</summary>
        public static void Listen(Action<List<string>> got) { var t = new Thread(delegate() { Loop(got); }) { IsBackground = true, Name = "Files from later starts" }; t.Start(); }

        /// <summary>The window is closed: from now on, the next start is on its own.</summary>
        public static void Stop()
        {
            if (stopping) return; stopping = true; try { using (var p = new NamedPipeClientStream(".", name, PipeDirection.Out)) p.Connect(300); } catch (TimeoutException) { } catch (IOException) { } catch (UnauthorizedAccessException) { } if (mutex != null) mutex.Dispose();
        }

        static void Loop(Action<List<string>> got)
        {
            var rules = new PipeSecurity(); rules.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow)); int failed = 0;
            while (failed < 5 && !stopping)
            {
                try
                {
                    using (var p = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None, 1 << 16, 0, rules))
                    {
                        p.WaitForConnection(); if (stopping) return; var all = new MemoryStream(); var b = new byte[4096]; int n; while (all.Length < 1 << 20 && (n = p.Read(b, 0, b.Length)) > 0) all.Write(b, 0, n); var files = new List<string>(Encoding.UTF8.GetString(all.ToArray()).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)); failed = 0; got(files);
                    }
                }
                catch (IOException x) { failed++; Log.Write(x); Thread.Sleep(200); }
                catch (UnauthorizedAccessException x) { failed++; Log.Write(x); Thread.Sleep(200); }
            }
        }
    }
}
