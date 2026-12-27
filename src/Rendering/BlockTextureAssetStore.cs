using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace DesktopPet.Wpf
{
    /// <summary>
    /// 统一的方块贴图资源读取器：
    /// 1) 优先从用户指定的散装目录读取（保留自定义材质包覆盖能力）；
    /// 2) 目录不存在或缺失该贴图时，按需从单文件无损包 assets/blocks.zip 读取单条 PNG，
    ///    不在内存中全量预解压，大幅减少小文件簇占用与启动 I/O。
    /// </summary>
    internal static class BlockTextureAssetStore
    {
        private static readonly object ArchiveLock = new object();
        private static string cachedZipPath;
        private static MemoryStream cachedZipStream;
        private static ZipArchive cachedArchive;
        private static HashSet<string> cachedEntryNames;

        private static string NormalizeEntryName(string blockNameWithoutExt)
        {
            string n = (blockNameWithoutExt ?? "").Trim();
            if (n.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                return n;
            return n + ".png";
        }

        private static string ResolveZipPath(string configuredDir)
        {
            if (!string.IsNullOrWhiteSpace(configuredDir))
            {
                string trimmed = configuredDir.Trim();
                if (trimmed.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(trimmed))
                    return trimmed;

                try
                {
                    string parent = Path.GetDirectoryName(trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (!string.IsNullOrEmpty(parent))
                    {
                        string siblingZip = Path.Combine(parent, "blocks.zip");
                        if (File.Exists(siblingZip)) return siblingZip;
                    }
                }
                catch { }
            }

            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 5 && !string.IsNullOrEmpty(dir); i++)
            {
                try
                {
                    string cand = Path.Combine(dir, "assets", "blocks.zip");
                    if (File.Exists(cand)) return cand;
                    var parent = Directory.GetParent(dir);
                    dir = parent != null ? parent.FullName : null;
                }
                catch
                {
                    break;
                }
            }

            return null;
        }

        private static ZipArchive EnsureArchiveLocked(string zipPath)
        {
            if (cachedArchive != null && string.Equals(cachedZipPath, zipPath, StringComparison.OrdinalIgnoreCase))
                return cachedArchive;

            ReleaseArchiveLocked();
            if (string.IsNullOrEmpty(zipPath) || !File.Exists(zipPath))
                return null;

            try
            {
                // .NET Framework 4.8 的 ZipArchive(FileStream) 会在打开时逐条目 seek+4KB 读取（1112 条目产生 ~4.3MB/1115 次读）；
                // 将 421KB 的 blocks.zip 一次性读入 MemoryStream，既消除 1100+ 次系统调用，也不长期占用文件句柄。
                byte[] zipBytes = File.ReadAllBytes(zipPath);
                cachedZipStream = new MemoryStream(zipBytes, writable: false);
                cachedArchive = new ZipArchive(cachedZipStream, ZipArchiveMode.Read, leaveOpen: false);
                cachedEntryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in cachedArchive.Entries)
                {
                    if (!string.IsNullOrEmpty(entry.Name))
                        cachedEntryNames.Add(entry.Name);
                }
                cachedZipPath = zipPath;
                return cachedArchive;
            }
            catch
            {
                ReleaseArchiveLocked();
                return null;
            }
        }

        private static void ReleaseArchiveLocked()
        {
            if (cachedArchive != null)
            {
                try { cachedArchive.Dispose(); } catch { }
                cachedArchive = null;
            }
            if (cachedZipStream != null)
            {
                try { cachedZipStream.Dispose(); } catch { }
                cachedZipStream = null;
            }
            cachedEntryNames = null;
            cachedZipPath = null;
        }

        internal static void ReleaseArchive()
        {
            lock (ArchiveLock)
            {
                ReleaseArchiveLocked();
            }
        }

        internal static string FindBundledSource()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string bundledZip = Path.Combine(baseDir, "assets", "blocks.zip");
            if (File.Exists(bundledZip)) return bundledZip;
            string bundledDir = Path.Combine(baseDir, "assets", "block");
            if (Directory.Exists(bundledDir)) return bundledDir;
            return "";
        }

        internal static bool Exists(string configuredDir, string blockNameWithoutExt)
        {
            if (string.IsNullOrWhiteSpace(blockNameWithoutExt)) return false;
            string fileName = NormalizeEntryName(blockNameWithoutExt);

            if (!string.IsNullOrWhiteSpace(configuredDir) &&
                !configuredDir.Trim().EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(configuredDir))
            {
                if (File.Exists(Path.Combine(configuredDir, fileName)))
                    return true;
            }

            string zipPath = ResolveZipPath(configuredDir);
            if (string.IsNullOrEmpty(zipPath)) return false;

            lock (ArchiveLock)
            {
                var archive = EnsureArchiveLocked(zipPath);
                return archive != null && cachedEntryNames != null && cachedEntryNames.Contains(fileName);
            }
        }

        internal static bool TryReadBlockPng(string configuredDir, string blockNameWithoutExt, out byte[] pngBytes)
        {
            pngBytes = null;
            if (string.IsNullOrWhiteSpace(blockNameWithoutExt)) return false;
            string fileName = NormalizeEntryName(blockNameWithoutExt);

            // 1. 优先散装目录（支持用户自定义材质包覆盖）
            if (!string.IsNullOrWhiteSpace(configuredDir) &&
                !configuredDir.Trim().EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(configuredDir))
            {
                try
                {
                    string loosePath = Path.Combine(configuredDir, fileName);
                    if (File.Exists(loosePath))
                    {
                        pngBytes = File.ReadAllBytes(loosePath);
                        return pngBytes != null && pngBytes.Length > 0;
                    }
                }
                catch { }
            }

            // 2. 回退到单文件无损包 blocks.zip
            string zipPath = ResolveZipPath(configuredDir);
            if (string.IsNullOrEmpty(zipPath)) return false;

            lock (ArchiveLock)
            {
                var archive = EnsureArchiveLocked(zipPath);
                if (archive == null || cachedEntryNames == null || !cachedEntryNames.Contains(fileName))
                    return false;

                try
                {
                    ZipArchiveEntry entry = archive.GetEntry(fileName);
                    if (entry == null)
                    {
                        foreach (var e in archive.Entries)
                        {
                            if (string.Equals(e.Name, fileName, StringComparison.OrdinalIgnoreCase))
                            {
                                entry = e;
                                break;
                            }
                        }
                    }
                    if (entry == null) return false;

                    using (var es = entry.Open())
                    using (var ms = new MemoryStream(Math.Max(256, (int)Math.Min(entry.Length, 4 * 1024 * 1024))))
                    {
                        byte[] buf = new byte[4096];
                        int read;
                        while ((read = es.Read(buf, 0, buf.Length)) > 0)
                        {
                            ms.Write(buf, 0, read);
                        }
                        pngBytes = ms.ToArray();
                        return pngBytes.Length > 0;
                    }
                }
                catch
                {
                    return false;
                }
            }
        }
    }
}
