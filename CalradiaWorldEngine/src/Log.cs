using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using TaleWorlds.Library;

namespace CalradiaWorldEngine
{
    /// <summary>cwe_log.txt. Lines are timestamped by the caller's thread and written by a background thread (opening
    /// and appending the file on the main thread for every line was a measurable stall during streaming); the writer
    /// wakes for every line, so at most a few milliseconds of log are lost if the game dies.</summary>
    internal static class Log
    {
        private static readonly string FilePath = Path.Combine(ModulePaths.Own, "cwe_log.txt");
        private static readonly ConcurrentQueue<string> Pending = new ConcurrentQueue<string>();
        private static readonly AutoResetEvent Wake = new AutoResetEvent(false);
        private static Thread _writer;
        private static readonly object StartLock = new object();

        public static void Info(string message, bool onScreen = false)
        {
            Pending.Enqueue($"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
            EnsureWriter();
            Wake.Set();
            if (onScreen)
            {
                InformationManager.DisplayMessage(new InformationMessage("[CWE] " + message, Colors.Yellow));
            }
        }

        private static void EnsureWriter()
        {
            if (_writer != null) return;
            lock (StartLock)
            {
                if (_writer != null) return;
                AppDomain.CurrentDomain.ProcessExit += (s, e) => Flush();
                _writer = new Thread(Run) { IsBackground = true, Name = "cwe log writer" };
                _writer.Start();
            }
        }

        private static void Run()
        {
            while (true)
            {
                Wake.WaitOne(250);
                Flush();
            }
        }

        private static readonly object WriteLock = new object();

        private static void Flush()
        {
            if (Pending.IsEmpty) return;
            lock (WriteLock)
            {
                try
                {
                    using (var w = new StreamWriter(FilePath, true))
                    {
                        while (Pending.TryDequeue(out string line)) w.Write(line);
                    }
                }
                catch
                {
                }
            }
        }
    }
}
