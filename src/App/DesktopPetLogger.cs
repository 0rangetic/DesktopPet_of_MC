using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace DesktopPet.Wpf
{
    internal enum PetLogLevel
    {
        Info,
        Warn,
        Error
    }

    /// <summary>
    /// 运行日志：写入 %LOCALAPPDATA%\DeskCraft\logs\desktop-pet-yyyyMMdd.log，
    /// 单文件超过 2 MB 自动轮转（保留 .1），供分发后定位问题使用。
    /// 所有写入都吞掉异常，日志本身不允许影响主流程。
    /// </summary>
    internal static class DesktopPetLogger
    {
        private const long MaxLogBytes = 2 * 1024 * 1024;
        private const int KeepDays = 7;

        private static readonly object Sync = new object();
        private static bool folderReady;
        private static bool oldLogsCleaned;
        private static string resolvedFolder;

        internal static string LogFolder
        {
            get
            {
                if (resolvedFolder != null) return resolvedFolder;
                lock (Sync)
                {
                    if (resolvedFolder == null) resolvedFolder = ResolveLogFolder();
                    return resolvedFolder;
                }
            }
        }

        /// <summary>
        /// 优先放在程序目录下的 logs（绿色版分发时就在 exe 旁边，方便打包反馈）；
        /// 程序目录不可写（如装在 Program Files）时回退到 %LOCALAPPDATA%\DesktopPet\logs。
        /// </summary>
        private static string ResolveLogFolder()
        {
            try
            {
                string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
                Directory.CreateDirectory(local);
                string probe = Path.Combine(local, ".write-test");
                File.WriteAllText(probe, "ok", Utf8NoBom);
                File.Delete(probe);
                return local;
            }
            catch
            {
                return Path.Combine(DesktopPetStore.ConfigFolder, "logs");
            }
        }

        internal static string CurrentLogPath
        {
            get { return Path.Combine(LogFolder, "desktop-pet-" + DateTime.Now.ToString("yyyyMMdd") + ".log"); }
        }

        internal static string AppVersion
        {
            get
            {
                try
                {
                    Assembly asm = Assembly.GetExecutingAssembly();
                    object[] attrs = asm.GetCustomAttributes(typeof(AssemblyFileVersionAttribute), false);
                    if (attrs != null && attrs.Length > 0)
                    {
                        return ((AssemblyFileVersionAttribute)attrs[0]).Version;
                    }
                    Version v = asm.GetName().Version;
                    return v != null ? v.ToString() : "unknown";
                }
                catch
                {
                    return "unknown";
                }
            }
        }

        internal static string EnvironmentSummary
        {
            get
            {
                try
                {
                    return "v" + AppVersion
                        + " | " + Environment.OSVersion.VersionString
                        + " | " + (Environment.Is64BitProcess ? "x64" : "x86")
                        + " | .NET " + Environment.Version;
                }
                catch
                {
                    return "v" + AppVersion;
                }
            }
        }

        internal static void Info(string source, string message)
        {
            Write(PetLogLevel.Info, source, message, null);
        }

        internal static void Warn(string source, string message, Exception ex = null)
        {
            Write(PetLogLevel.Warn, source, message, ex);
        }

        internal static void Error(string source, string message, Exception ex = null)
        {
            Write(PetLogLevel.Error, source, message, ex);
        }

        internal static void Write(PetLogLevel level, string source, string message, Exception ex)
        {
            try
            {
                var sb = new StringBuilder(256);
                sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
                sb.Append(" [").Append(LevelTag(level)).Append(']');
                sb.Append(" [").Append(string.IsNullOrWhiteSpace(source) ? "-" : source.Trim()).Append(']');
                sb.Append(' ').Append(message ?? string.Empty);
                if (ex != null)
                {
                    sb.Append(Environment.NewLine).Append("    ").Append(ex.GetType().FullName).Append(": ").Append(ex.Message);
                    if (!string.IsNullOrEmpty(ex.StackTrace))
                    {
                        sb.Append(Environment.NewLine).Append(ex.StackTrace.Replace(Environment.NewLine, Environment.NewLine + "    "));
                    }
                }
                sb.Append(Environment.NewLine);

                lock (Sync)
                {
                    string path = EnsureLogFile();
                    if (path == null) return;
                    File.AppendAllText(path, sb.ToString(), Utf8NoBom);
                }
            }
            catch (Exception logEx)
            {
                // 日志失败不能影响主流程；把自身错误写到临时文件，便于开发期排查
                try
                {
                    File.AppendAllText(
                        Path.Combine(Path.GetTempPath(), "desktoppet-logger-error.txt"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + logEx + Environment.NewLine,
                        Utf8NoBom);
                }
                catch
                {
                }
            }
        }

        /// <summary>读取最近日志的末尾若干行；当日文件不存在时回退到最近一份日志。</summary>
        internal static string[] ReadTail(int maxLines)
        {
            if (maxLines <= 0) maxLines = 500;
            try
            {
                string path = ResolveExistingLogPath();
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new string[0];

                var lines = new Queue<string>(maxLines);
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        lines.Enqueue(line);
                        if (lines.Count > maxLines) lines.Dequeue();
                    }
                }
                return lines.ToArray();
            }
            catch (Exception ex)
            {
                return new[] { "读取日志失败：" + ex.Message };
            }
        }

        internal static string ResolveExistingLogPath()
        {
            try
            {
                string today = CurrentLogPath;
                if (File.Exists(today)) return today;
                var dir = new DirectoryInfo(LogFolder);
                if (!dir.Exists) return today;

                FileInfo newest = null;
                foreach (var f in dir.GetFiles("desktop-pet-*.log"))
                {
                    if (newest == null || f.LastWriteTimeUtc > newest.LastWriteTimeUtc) newest = f;
                }
                return newest != null ? newest.FullName : today;
            }
            catch
            {
                return CurrentLogPath;
            }
        }

        internal static bool ClearCurrentLog()
        {
            try
            {
                string path = EnsureLogFile();
                if (path == null) return false;
                lock (Sync)
                {
                    File.WriteAllText(path, string.Empty, Utf8NoBom);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string EnsureLogFile()
        {
            try
            {
                if (!folderReady)
                {
                    Directory.CreateDirectory(LogFolder);
                    folderReady = true;
                }

                string path = CurrentLogPath;
                RotateIfNeeded(path);
                if (!oldLogsCleaned)
                {
                    oldLogsCleaned = true;
                    CleanupOldLogs();
                }
                return path;
            }
            catch (Exception ex)
            {
                try
                {
                    File.AppendAllText(
                        Path.Combine(Path.GetTempPath(), "desktoppet-logger-error.txt"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " EnsureLogFile: " + ex + Environment.NewLine,
                        Utf8NoBom);
                }
                catch
                {
                }
                return null;
            }
        }

        private static void RotateIfNeeded(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists || fi.Length < MaxLogBytes) return;
                string bak = path + ".1";
                if (File.Exists(bak)) File.Delete(bak);
                File.Move(path, bak);
            }
            catch
            {
            }
        }

        private static void CleanupOldLogs()
        {
            try
            {
                var dir = new DirectoryInfo(LogFolder);
                if (!dir.Exists) return;
                DateTime threshold = DateTime.Now.AddDays(-KeepDays);
                foreach (var f in dir.GetFiles("desktop-pet-*.log*"))
                {
                    try
                    {
                        if (f.LastWriteTime < threshold) f.Delete();
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
        }

        private static string LevelTag(PetLogLevel level)
        {
            switch (level)
            {
                case PetLogLevel.Warn: return "WARN ";
                case PetLogLevel.Error: return "ERROR";
                default: return "INFO ";
            }
        }

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
    }
}
