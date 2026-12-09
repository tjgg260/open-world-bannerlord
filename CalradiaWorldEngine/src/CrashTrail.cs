using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Threading;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// crash_trail (BattleSettings.CrashTrail, default 0): breadcrumbs that survive the game dying. cwe_log.txt is written
    /// by a background thread and loses its last milliseconds; a death the crash probe cannot see (a fast-fail, an abort,
    /// a stack overflow) then leaves no word of what was running (HOTFIX_0_1_1 row 36: a town visit's start, 2 of 2).
    /// <list type="bullet">
    /// <item>Each step is written on the caller's thread into a memory-mapped file: a few stores, no system call. The
    /// operating system owns the mapped pages and writes them out although the process is gone.</item>
    /// <item>Two files of <see cref="Size"/> bytes take turns, cwe_trail_0.bin and cwe_trail_1.bin beside cwe_log.txt: when
    /// one is full the other is started from its beginning. Header: the next write's offset (8 bytes), this file's turn
    /// number (8), the wall clock when the trail opened as DateTime ticks (8), 8 spare. Entry: milliseconds since the
    /// trail opened (int), managed thread id (ushort), text length (ushort), UTF-8 text.</item>
    /// <item>tools/trail_read.py prints the last entries in order.</item>
    /// </list>
    /// With the switch at 0 a step is one settings read and a return.
    /// </summary>
    internal static class CrashTrail
    {
        private const int Size = 24 * 1024 * 1024, Header = 32;
        private static readonly object Lock = new object();
        private static readonly MemoryMappedFile[] Files = new MemoryMappedFile[2];
        private static readonly MemoryMappedViewAccessor[] Views = new MemoryMappedViewAccessor[2];
        private static readonly Stopwatch Clock = new Stopwatch();
        private static long _startTicks, _turn;
        private static int _current = -1;
        private static long _pos;
        private static bool _failed;

        public static bool On => BattleSettings.CrashTrail;

        /// <summary>A step by name. The text is encoded on each call: for steps that run a few times a second at most.</summary>
        public static void Step(string what)
        {
            if (!BattleSettings.CrashTrail || what == null) return;
            Write(Encoding.UTF8.GetBytes(what));
        }

        /// <summary>A step whose text was encoded once (every system's tick, every frame).</summary>
        public static void Step(byte[] what)
        {
            if (!BattleSettings.CrashTrail || what == null) return;
            Write(what);
        }

        private static void Write(byte[] text)
        {
            lock (Lock)
            {
                if (_failed) return;
                try
                {
                    int n = Math.Min(text.Length, 4000), need = 8 + n;
                    if (_current < 0 || _pos + need > Size) Next();
                    MemoryMappedViewAccessor v = Views[_current];
                    v.Write(_pos, (int)Clock.ElapsedMilliseconds);
                    v.Write(_pos + 4, (ushort)Thread.CurrentThread.ManagedThreadId);
                    v.Write(_pos + 6, (ushort)n);
                    v.WriteArray(_pos + 8, text, 0, n);
                    _pos += need;
                    v.Write(0, _pos);
                }
                catch
                {
                    _failed = true;
                }
            }
        }

        /// <summary>The other file, from its beginning (the first call opens both).</summary>
        private static void Next()
        {
            if (_current < 0)
            {
                Clock.Start();
                _startTicks = DateTime.Now.Ticks;
                for (int i = 0; i < 2; i++)
                {
                    string path = Path.Combine(ModulePaths.Own, $"cwe_trail_{i}.bin");
                    Files[i] = MemoryMappedFile.CreateFromFile(path, FileMode.Create, null, Size);
                    Views[i] = Files[i].CreateViewAccessor(0, Size);
                }
            }
            _current = _current < 0 ? 0 : 1 - _current;
            _turn++;
            _pos = Header;
            MemoryMappedViewAccessor v = Views[_current];
            v.Write(0, _pos);
            v.Write(8, _turn);
            v.Write(16, _startTicks);
            v.Write(24, 0L);
        }
    }
}
