using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DiskLabel
{
    public enum LogLevel { Debug = 0, Info = 1, Warn = 2, Error = 3 }

    /// <summary>简单但够用的日志：文件 + 内存环形缓冲 + 可选控制台回显。</summary>
    public static class Log
    {
        public static bool Verbose = false;
        public static bool ConsoleEcho = false;

        private static readonly object _sync = new object();
        private static readonly Queue<string> _ring = new Queue<string>();
        private static string _dir;
        private static string _file;
        private static bool _consoleReady;
        private static int _writes;

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);
        [DllImport("kernel32.dll")]
        private static extern bool AllocConsole();

        public static string Dir
        {
            get { EnsureInit(); return _dir; }
        }

        public static string FilePath
        {
            get { EnsureInit(); return _file; }
        }

        private static void EnsureInit()
        {
            if (_dir != null) return;
            lock (_sync)
            {
                if (_dir != null) return;
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string d = Path.Combine(baseDir, "logs");
                try
                {
                    if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                    string probe = Path.Combine(d, ".w");
                    File.WriteAllText(probe, "1");
                    File.Delete(probe);
                }
                catch
                {
                    d = Path.Combine(Path.GetTempPath(), "diskLabel-logs");
                    if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                }
                _dir = d;
                _file = Path.Combine(d, DateTime.Now.ToString("yyyyMMdd") + ".log");
            }
        }

        public static void EnableConsole()
        {
            if (_consoleReady) return;
            _consoleReady = true;
            try { if (!AttachConsole(-1)) AllocConsole(); }
            catch { }
            ConsoleEcho = true;
        }

        public static void Debug(string fmt, params object[] args) { Write(LogLevel.Debug, fmt, args); }
        public static void Info(string fmt, params object[] args) { Write(LogLevel.Info, fmt, args); }
        public static void Warn(string fmt, params object[] args) { Write(LogLevel.Warn, fmt, args); }
        public static void Error(string fmt, params object[] args) { Write(LogLevel.Error, fmt, args); }

        public static void Error(string message, Exception ex)
        {
            Write(LogLevel.Error, "{0}\r\n{1}", new object[] { message, ex == null ? "(no exception)" : ex.ToString() });
        }

        private static void Write(LogLevel lv, string fmt, object[] args)
        {
            if (lv == LogLevel.Debug && !Verbose) return;
            string msg;
            try { msg = (args == null || args.Length == 0) ? fmt : string.Format(fmt, args); }
            catch { msg = fmt; }
            string line = string.Format("{0:yyyy-MM-dd HH:mm:ss.fff} [{1,-5}] {2}",
                DateTime.Now, lv.ToString().ToUpperInvariant(), msg);

            lock (_sync)
            {
                _ring.Enqueue(line);
                while (_ring.Count > 2000) _ring.Dequeue();
                EnsureInit();
                try
                {
                    File.AppendAllText(_file, line + Environment.NewLine, Encoding.UTF8);
                    if (++_writes % 100 == 0) RotateIfBig();
                }
                catch { }
            }
            if (ConsoleEcho)
            {
                try { Console.WriteLine(line); } catch { }
            }
        }

        /// <summary>日志超过 5MB 时滚动一次，避免单日文件过大</summary>
        private static void RotateIfBig()
        {
            try
            {
                FileInfo fi = new FileInfo(_file);
                if (!fi.Exists || fi.Length < 5 * 1024 * 1024) return;
                string bak = _file + ".1";
                if (File.Exists(bak)) File.Delete(bak);
                File.Move(_file, bak);
            }
            catch { }
        }

        public static string[] Recent(int n)
        {
            lock (_sync)
            {
                int total = _ring.Count;
                int skip = Math.Max(0, total - n);
                List<string> list = new List<string>();
                int i = 0;
                foreach (string s in _ring)
                {
                    if (i++ < skip) continue;
                    list.Add(s);
                }
                return list.ToArray();
            }
        }

        public static string Tail(int n)
        {
            string[] lines = Recent(n);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < lines.Length; i++) sb.AppendLine(lines[i]);
            return sb.ToString();
        }

        /// <summary>读取今天日志文件的最后 n 行（可能包含上次运行的记录）。</summary>
        public static string TailFromFile(int n)
        {
            try
            {
                EnsureInit();
                if (!File.Exists(_file)) return "(日志文件尚未创建)";
                string[] all = File.ReadAllLines(_file, Encoding.UTF8);
                int start = Math.Max(0, all.Length - n);
                StringBuilder sb = new StringBuilder();
                for (int i = start; i < all.Length; i++) sb.AppendLine(all[i]);
                return sb.ToString();
            }
            catch (Exception ex)
            {
                return "(读取日志失败: " + ex.Message + ")";
            }
        }
    }
}

