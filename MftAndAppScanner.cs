using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace DriverChecker
{
    public class MftNodeRecord
    {
        public ulong Frn;
        public ulong ParentFrn;
        public string Name;
        public bool IsDirectory;
    }

    public class MftVolumeIndex
    {
        public string DriveLetter; // e.g. "C:"
        public Dictionary<ulong, MftNodeRecord> Nodes;
        public Dictionary<string, List<ulong>> LowerNameToFrns;

        public MftVolumeIndex(string driveLetter)
        {
            DriveLetter = driveLetter;
            Nodes = new Dictionary<ulong, MftNodeRecord>();
            LowerNameToFrns = new Dictionary<string, List<ulong>>(StringComparer.OrdinalIgnoreCase);
        }

        public string ReconstructPath(ulong frn)
        {
            var parts = new List<string>();
            ulong cur = frn;
            int guard = 0;
            while (guard++ < 64)
            {
                MftNodeRecord node;
                if (!Nodes.TryGetValue(cur, out node)) break;
                if (!string.IsNullOrEmpty(node.Name)) parts.Add(node.Name);
                if (node.ParentFrn == 5UL || node.ParentFrn == cur || node.ParentFrn == 0UL) break;
                cur = node.ParentFrn;
            }
            if (parts.Count == 0) return "";
            parts.Reverse();
            return DriveLetter + "\\" + string.Join("\\", parts.ToArray());
        }
    }

    public class MftSessionCache
    {
        public DateTime BuiltAt;
        public bool UsedDirectMft;
        public int TotalRecords;
        public long ElapsedMs;
        public List<MftVolumeIndex> Volumes;
        public List<string> FallbackPaths;
        public string SummaryText;

        public MftSessionCache()
        {
            BuiltAt = DateTime.MinValue;
            Volumes = new List<MftVolumeIndex>();
            FallbackPaths = new List<string>();
            SummaryText = "Chưa lập chỉ mục";
        }
    }

    public static class MftFastScanner
    {
        private const uint GENERIC_READ = 0x80000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint FILE_SHARE_DELETE = 0x00000004;
        private const uint OPEN_EXISTING = 3;
        private const uint FSCTL_QUERY_USN_JOURNAL = 0x000900f4;
        private const uint FSCTL_ENUM_USN_DATA = 0x000900b3;
        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
        private const ulong FRN_MASK = 0x0000FFFFFFFFFFFFUL;

        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
        private static readonly object _cacheLock = new object();
        private static MftSessionCache _sessionCache = null;

        [StructLayout(LayoutKind.Sequential)]
        private struct MFT_ENUM_DATA_V0
        {
            public ulong StartFileReferenceNumber;
            public long LowUsn;
            public long HighUsn;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct USN_JOURNAL_DATA_V0
        {
            public ulong UsnJournalID;
            public long FirstUsn;
            public long NextUsn;
            public long LowestValidUsn;
            public long MaxUsn;
            public ulong MaximumSize;
            public ulong AllocationDelta;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFile(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(
            IntPtr hDevice,
            uint dwIoControlCode,
            ref USN_JOURNAL_DATA_V0 lpInBuffer,
            int nInBufferSize,
            out USN_JOURNAL_DATA_V0 lpOutBuffer,
            int nOutBufferSize,
            out uint lpBytesReturned,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(
            IntPtr hDevice,
            uint dwIoControlCode,
            IntPtr lpInBuffer,
            int nInBufferSize,
            out USN_JOURNAL_DATA_V0 lpOutBuffer,
            int nOutBufferSize,
            out uint lpBytesReturned,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(
            IntPtr hDevice,
            uint dwIoControlCode,
            ref MFT_ENUM_DATA_V0 lpInBuffer,
            int nInBufferSize,
            IntPtr lpOutBuffer,
            int nOutBufferSize,
            out uint lpBytesReturned,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        public static MftSessionCache GetOrBuildCache(bool forceRefresh)
        {
            lock (_cacheLock)
            {
                if (!forceRefresh && _sessionCache != null && (DateTime.Now - _sessionCache.BuiltAt).TotalMinutes < 15)
                {
                    return _sessionCache;
                }
            }

            var sw = Stopwatch.StartNew();
            var cache = new MftSessionCache();
            var ntfsDrives = new List<string>();

            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.IsReady && d.DriveType == DriveType.Fixed &&
                            string.Equals(d.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
                        {
                            string letter = d.Name.TrimEnd('\\');
                            ntfsDrives.Add(letter);
                        }
                    }
                    catch { }
                }
            }
            catch { }

            if (ntfsDrives.Count > 0 && UninstallerUtil.IsAdministrator())
            {
                var tasks = new List<Task<MftVolumeIndex>>();
                foreach (string drv in ntfsDrives)
                {
                    string dl = drv;
                    tasks.Add(Task.Run(new Func<MftVolumeIndex>(delegate()
                    {
                        return TryEnumerateVolumeMft(dl);
                    })));
                }
                try { Task.WaitAll(tasks.ToArray()); } catch { }

                foreach (var t in tasks)
                {
                    try
                    {
                        if (t.Result != null && t.Result.Nodes.Count > 0)
                        {
                            cache.Volumes.Add(t.Result);
                            cache.TotalRecords += t.Result.Nodes.Count;
                            cache.UsedDirectMft = true;
                        }
                    }
                    catch { }
                }
            }

            // Fallback an toàn nếu không có quyền Admin, trên WinPE RAMDisk hoặc ổ non-NTFS
            if (!cache.UsedDirectMft)
            {
                cache.FallbackPaths = BuildSafeFallbackIndex();
                cache.TotalRecords = cache.FallbackPaths.Count;
            }

            sw.Stop();
            cache.ElapsedMs = sw.ElapsedMilliseconds;
            cache.BuiltAt = DateTime.Now;
            cache.SummaryText = cache.UsedDirectMft
                ? string.Format("NTFS $MFT ({0} ổ): {1:N0} bản ghi ({2} ms)", cache.Volumes.Count, cache.TotalRecords, cache.ElapsedMs)
                : string.Format("Fallback Index: {0:N0} mục ({1} ms)", cache.TotalRecords, cache.ElapsedMs);

            lock (_cacheLock)
            {
                _sessionCache = cache;
            }
            return cache;
        }

        private static MftVolumeIndex TryEnumerateVolumeMft(string driveLetter)
        {
            var vol = new MftVolumeIndex(driveLetter);
            IntPtr hVol = CreateFile(
                "\\\\.\\" + driveLetter,
                GENERIC_READ,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                IntPtr.Zero,
                OPEN_EXISTING,
                0,
                IntPtr.Zero);

            if (hVol == INVALID_HANDLE_VALUE || hVol == IntPtr.Zero) return null;

            const int BUF_SIZE = 65536;
            IntPtr buffer = Marshal.AllocHGlobal(BUF_SIZE);
            try
            {
                USN_JOURNAL_DATA_V0 journal;
                uint bytesRet = 0;
                long highUsn = long.MaxValue;
                if (DeviceIoControl(hVol, FSCTL_QUERY_USN_JOURNAL, IntPtr.Zero, 0, out journal, Marshal.SizeOf(typeof(USN_JOURNAL_DATA_V0)), out bytesRet, IntPtr.Zero))
                {
                    highUsn = journal.NextUsn;
                }

                var med = new MFT_ENUM_DATA_V0();
                med.StartFileReferenceNumber = 0;
                med.LowUsn = 0;
                med.HighUsn = highUsn;

                while (DeviceIoControl(hVol, FSCTL_ENUM_USN_DATA, ref med, Marshal.SizeOf(med), buffer, BUF_SIZE, out bytesRet, IntPtr.Zero))
                {
                    if (bytesRet <= 8) break;
                    long nextStart = Marshal.ReadInt64(buffer, 0);
                    int offset = 8;

                    while (offset + 60 <= bytesRet)
                    {
                        uint recLen = (uint)Marshal.ReadInt32(buffer, offset);
                        if (recLen < 60 || offset + recLen > bytesRet) break;

                        ushort majorVer = (ushort)Marshal.ReadInt16(buffer, offset + 4);
                        if (majorVer == 2)
                        {
                            ulong frn = ((ulong)Marshal.ReadInt64(buffer, offset + 8)) & FRN_MASK;
                            ulong parentFrn = ((ulong)Marshal.ReadInt64(buffer, offset + 16)) & FRN_MASK;
                            uint fileAttr = (uint)Marshal.ReadInt32(buffer, offset + 52);
                            ushort nameLen = (ushort)Marshal.ReadInt16(buffer, offset + 56);
                            ushort nameOff = (ushort)Marshal.ReadInt16(buffer, offset + 58);

                            if (nameLen > 0 && offset + nameOff + nameLen <= bytesRet)
                            {
                                string name = Marshal.PtrToStringUni(new IntPtr(buffer.ToInt64() + offset + nameOff), nameLen / 2);
                                if (!string.IsNullOrEmpty(name))
                                {
                                    bool isDir = (fileAttr & FILE_ATTRIBUTE_DIRECTORY) != 0;
                                    if (isDir)
                                    {
                                        var rec = new MftNodeRecord
                                        {
                                            Frn = frn,
                                            ParentFrn = parentFrn,
                                            Name = name,
                                            IsDirectory = true
                                        };
                                        vol.Nodes[frn] = rec;

                                        List<ulong> list;
                                        if (!vol.LowerNameToFrns.TryGetValue(name, out list))
                                        {
                                            list = new List<ulong>(1);
                                            vol.LowerNameToFrns[name] = list;
                                        }
                                        if (list.Count < 48) list.Add(frn);
                                    }
                                }
                            }
                        }
                        offset += (int)recLen;
                    }

                    med.StartFileReferenceNumber = (ulong)nextStart;
                }
            }
            catch { }
            finally
            {
                Marshal.FreeHGlobal(buffer);
                CloseHandle(hVol);
            }

            return vol;
        }

        private static List<string> BuildSafeFallbackIndex()
        {
            var list = new List<string>();
            var roots = new List<string>();
            AddIfDir(roots, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            AddIfDir(roots, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            AddIfDir(roots, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
            AddIfDir(roots, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            AddIfDir(roots, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            AddIfDir(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"));

            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
                    AddIfDir(roots, Path.Combine(d.Name, "Tools"));
                    AddIfDir(roots, Path.Combine(d.Name, "Portable"));
                    AddIfDir(roots, Path.Combine(d.Name, "Games"));
                }
                catch { }
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string r in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    foreach (string sub in Directory.GetDirectories(r))
                    {
                        if (seen.Add(sub)) list.Add(sub);
                        try
                        {
                            foreach (string sub2 in Directory.GetDirectories(sub))
                            {
                                if (seen.Add(sub2)) list.Add(sub2);
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
            return list;
        }

        private static void AddIfDir(List<string> list, string p)
        {
            if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) list.Add(p);
        }

        public static List<string> SearchPathsByKeywords(MftSessionCache cache, string[] keywords, bool directoriesOnly, int maxResults)
        {
            var found = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (cache == null || keywords == null || keywords.Length == 0) return found;

            var validKws = new List<string>();
            foreach (string kw in keywords)
            {
                if (!string.IsNullOrEmpty(kw) && kw.Trim().Length >= 3)
                {
                    string clean = kw.Trim().ToLower();
                    if (clean != "software" && clean != "microsoft" && clean != "windows" && clean != "program" && clean != "update")
                        validKws.Add(clean);
                }
            }
            if (validKws.Count == 0) return found;

            if (cache.UsedDirectMft)
            {
                foreach (var vol in cache.Volumes)
                {
                    foreach (var kvp in vol.LowerNameToFrns)
                    {
                        string nameLower = kvp.Key.ToLower();
                        bool match = false;
                        foreach (string kw in validKws)
                        {
                            if (nameLower.Contains(kw)) { match = true; break; }
                        }
                        if (!match) continue;

                        foreach (ulong frn in kvp.Value)
                        {
                            MftNodeRecord rec;
                            if (!vol.Nodes.TryGetValue(frn, out rec)) continue;
                            if (directoriesOnly && !rec.IsDirectory) continue;

                            string fullPath = vol.ReconstructPath(frn);
                            if (string.IsNullOrEmpty(fullPath)) continue;
                            string pl = fullPath.ToLower();
                            if (pl.Contains("\\windows\\winsxs\\") || pl.Contains("\\$recycle.bin\\") || pl.Contains("\\driverchecker\\quarantine\\"))
                                continue;

                            if (seen.Add(fullPath))
                            {
                                found.Add(fullPath);
                                if (found.Count >= maxResults) return found;
                            }
                        }
                    }
                }
            }
            else
            {
                foreach (string p in cache.FallbackPaths)
                {
                    string pl = p.ToLower();
                    foreach (string kw in validKws)
                    {
                        if (pl.Contains(kw))
                        {
                            if (seen.Add(p)) found.Add(p);
                            break;
                        }
                    }
                    if (found.Count >= maxResults) break;
                }
            }

            return found;
        }
    }

    public static class MultiSourceAppScanner
    {
        private static readonly string[] PupCrackKeywords = new string[]
        {
            "kmspico", "autopico", "kmsauto", "kms-", "activator", "keygen", "crack", "patcher",
            "segurazo", "santivirus", "rav endpoint", "bytefence", "driver booster", "driverupdater",
            "pc accelerate", "web companion", "reimage", "slimcleaner", "ucbrowser", "hao123",
            "baidu", "2345", "tencent", "adware", "toolbar", "searchapp", "uncheky", "cheat engine",
            "miner", "kryptex", "nicehash", "winrar crack", "repack"
        };

        public static List<InstalledAppEntry> ScanFastInitialApps(out HashSet<string> knownPaths)
        {
            var apps = new List<InstalledAppEntry>();
            knownPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Win32 Registry + Registry Ghost + Offline WinPE
            ScanWin32Registry(apps, knownPaths);

            // 2. Store / AppX đọc trực tiếp từ Registry (~20ms, không spawn PowerShell)
            if (!SafeModeWinPeHelper.IsWinPeEnvironment())
            {
                ScanAppXPackagesFast(apps);
            }

            // 3. Steam, Scoop, thư mục Portable & Service ẩn của hãng Mainboard
            ScanSteamApps(apps, knownPaths);
            ScanScoopApps(apps, knownPaths);
            ScanPortableApps(apps, knownPaths, null);
            ScanHiddenMainboardServices(apps);

            // 4. Chấm điểm nhanh theo từ khóa/vị trí, gắn nhãn App Mainboard & khớp Bản khuôn gỡ nhanh
            var templates = InstallMonitorEngine.LoadAllTemplates();
            foreach (var app in apps)
            {
                TagMainboardBloatware(app);
                ScorePupFastOnly(app);
                var matchedTpl = InstallMonitorEngine.FindMatchingTemplate(app.Name, app.Publisher, templates);
                if (matchedTpl != null)
                {
                    app.HasUninstallTemplate = true;
                    app.MatchedTemplateName = matchedTpl.AppNamePattern;
                }
            }

            return SortAppsList(apps);
        }

        public static List<InstalledAppEntry> SortAppsList(List<InstalledAppEntry> apps)
        {
            return apps.OrderByDescending(a => a.RiskScore)
                       .ThenBy(a => a.SourceType == "Registry Ghost" ? 0 : 1)
                       .ThenBy(a => a.Name)
                       .ToList();
        }

        public static bool EnrichWithMftAndAuthenticode(List<InstalledAppEntry> apps, HashSet<string> knownPaths, MftSessionCache cache)
        {
            bool changed = false;
            if (cache != null)
            {
                int beforeCnt = apps.Count;
                foreach (string p in MftFastScanner.SearchPathsByKeywords(cache, new string[] { "portable" }, true, 25))
                {
                    try
                    {
                        if (Directory.Exists(p))
                        {
                            string norm = p.TrimEnd('\\');
                            if (!knownPaths.Contains(norm))
                                AddPortableDirAsApp(apps, knownPaths, norm);
                        }
                    }
                    catch { }
                }
                if (apps.Count > beforeCnt)
                {
                    var templates = InstallMonitorEngine.LoadAllTemplates();
                    for (int i = beforeCnt; i < apps.Count; i++)
                    {
                        ScorePupFastOnly(apps[i]);
                        var matchedTpl = InstallMonitorEngine.FindMatchingTemplate(apps[i].Name, apps[i].Publisher, templates);
                        if (matchedTpl != null)
                        {
                            apps[i].HasUninstallTemplate = true;
                            apps[i].MatchedTemplateName = matchedTpl.AppNamePattern;
                        }
                    }
                    changed = true;
                }
            }

            // Chỉ kiểm tra chữ ký số cho app nghi ngờ hoặc thiếu Publisher để không làm chậm hàng trăm app chuẩn
            foreach (var app in apps)
            {
                if (app.SourceType == "Store/AppX" || string.IsNullOrEmpty(app.ExecutablePath)) continue;
                if (app.RiskScore == 0 && !string.IsNullOrEmpty(app.Publisher)) continue;
                if (!File.Exists(app.ExecutablePath)) continue;

                bool hasCert = false;
                try
                {
                    var cert = X509Certificate.CreateFromSignedFile(app.ExecutablePath);
                    if (cert != null) { hasCert = true; cert.Reset(); }
                }
                catch { hasCert = false; }

                if (!hasCert && !app.RiskReason.Contains("chữ ký số"))
                {
                    app.RiskScore = Math.Min(100, app.RiskScore + 15);
                    if (app.RiskScore >= 60) app.RiskLevel = "Nguy hiểm / Crack";
                    else if (app.RiskScore >= 25) app.RiskLevel = "Nghi ngờ PUP";
                    if (string.IsNullOrEmpty(app.Publisher))
                    {
                        app.RiskReason = string.IsNullOrEmpty(app.RiskReason) ? "Không có chữ ký số & thiếu Hãng" : (app.RiskReason + "; Không có chữ ký số & thiếu Hãng");
                    }
                    changed = true;
                }
            }
            return changed;
        }

        public static List<InstalledAppEntry> ScanAllApplications(bool forceRefreshMft, out MftSessionCache mftCache)
        {
            HashSet<string> knownPaths;
            var apps = ScanFastInitialApps(out knownPaths);
            mftCache = MftFastScanner.GetOrBuildCache(forceRefreshMft);
            EnrichWithMftAndAuthenticode(apps, knownPaths, mftCache);
            return SortAppsList(apps);
        }

        private static void ScanWin32Registry(List<InstalledAppEntry> apps, HashSet<string> knownPaths)
        {
            var roots = new List<Tuple<RegistryHive, RegistryView, string, bool>>();
            roots.Add(Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", false));
            roots.Add(Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", false));
            roots.Add(Tuple.Create(RegistryHive.CurrentUser, RegistryView.Default, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", false));

            // Nếu đã nạp Offline WinPE Hive thì quét luôn
            if (SafeModeWinPeHelper.IsOfflineHiveMounted())
            {
                roots.Add(Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry64, SafeModeWinPeHelper.OFFLINE_SW_NAME + @"\Microsoft\Windows\CurrentVersion\Uninstall", true));
                roots.Add(Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry64, SafeModeWinPeHelper.OFFLINE_SW_NAME + @"\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", true));
                roots.Add(Tuple.Create(RegistryHive.LocalMachine, RegistryView.Default, SafeModeWinPeHelper.OFFLINE_USER_NAME + @"\Software\Microsoft\Windows\CurrentVersion\Uninstall", true));
            }

            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var r in roots)
            {
                try
                {
                    using (var baseKey = RegistryKey.OpenBaseKey(r.Item1, r.Item2))
                    using (var subRoot = baseKey.OpenSubKey(r.Item3))
                    {
                        if (subRoot == null) continue;
                        foreach (string subName in subRoot.GetSubKeyNames())
                        {
                            try
                            {
                                using (var sk = subRoot.OpenSubKey(subName))
                                {
                                    if (sk == null) continue;
                                    string displayName = (sk.GetValue("DisplayName") ?? "").ToString().Trim();
                                    if (string.IsNullOrEmpty(displayName)) continue;

                                    object sysComp = sk.GetValue("SystemComponent");
                                    if (sysComp != null && sysComp.ToString() == "1") continue;

                                    string uninstallStr = Environment.ExpandEnvironmentVariables((sk.GetValue("UninstallString") ?? "").ToString().Trim());
                                    string quietUninstallStr = Environment.ExpandEnvironmentVariables((sk.GetValue("QuietUninstallString") ?? "").ToString().Trim());
                                    string installLoc = Environment.ExpandEnvironmentVariables((sk.GetValue("InstallLocation") ?? "").ToString().Trim().Trim('"'));
                                    string displayIcon = Environment.ExpandEnvironmentVariables((sk.GetValue("DisplayIcon") ?? "").ToString().Trim());

                                    string dedupe = displayName.ToLower() + "|" + (sk.GetValue("DisplayVersion") ?? "").ToString();
                                    if (!seenKeys.Add(dedupe)) continue;

                                    string iconFile = ExtractAnyFilePath(displayIcon);
                                    string uninstExe = ExtractExePath(uninstallStr);
                                    string quietExe = ExtractExePath(quietUninstallStr);
                                    string exePath = !string.IsNullOrEmpty(iconFile) && iconFile.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                                        ? iconFile
                                        : (!string.IsNullOrEmpty(uninstExe) ? uninstExe : quietExe);

                                    if (string.IsNullOrEmpty(installLoc) && !string.IsNullOrEmpty(exePath))
                                    {
                                        try { installLoc = Path.GetDirectoryName(exePath); } catch { }
                                    }

                                    bool isGhost = false;
                                    if (!r.Item4)
                                    {
                                        bool isMsi = uninstallStr.ToLower().Contains("msiexec") || quietUninstallStr.ToLower().Contains("msiexec");
                                        bool locExists = !string.IsNullOrEmpty(installLoc) && Directory.Exists(installLoc);
                                        bool fileExists = (!string.IsNullOrEmpty(iconFile) && File.Exists(iconFile)) ||
                                                          (!string.IsNullOrEmpty(uninstExe) && File.Exists(uninstExe)) ||
                                                          (!string.IsNullOrEmpty(quietExe) && File.Exists(quietExe));

                                        bool hasRootedLoc = !string.IsNullOrEmpty(installLoc) && Path.IsPathRooted(installLoc);
                                        bool hasRootedExe = (!string.IsNullOrEmpty(uninstExe) && Path.IsPathRooted(uninstExe)) ||
                                                            (!string.IsNullOrEmpty(quietExe) && Path.IsPathRooted(quietExe)) ||
                                                            (!string.IsNullOrEmpty(iconFile) && Path.IsPathRooted(iconFile) && !iconFile.ToLower().Contains("\\windows\\installer\\"));

                                        if (!locExists && !fileExists)
                                        {
                                            if (isMsi)
                                            {
                                                if (hasRootedLoc && !installLoc.ToLower().Contains("\\windows\\installer\\")) isGhost = true;
                                            }
                                            else if (hasRootedLoc || hasRootedExe)
                                            {
                                                isGhost = true;
                                            }
                                        }
                                    }

                                    long sizeKb = 0;
                                    try
                                    {
                                        object szObj = sk.GetValue("EstimatedSize");
                                        if (szObj != null) sizeKb = Convert.ToInt64(szObj);
                                    }
                                    catch { }

                                    string hivePrefix = (r.Item1 == RegistryHive.LocalMachine) ? "HKLM\\" : "HKCU\\";
                                    if (r.Item2 == RegistryView.Registry32 && r.Item1 == RegistryHive.LocalMachine && !r.Item4)
                                        hivePrefix = "HKLM\\SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\";

                                    var entry = new InstalledAppEntry
                                    {
                                        Name = displayName,
                                        Publisher = (sk.GetValue("Publisher") ?? "").ToString().Trim(),
                                        Version = (sk.GetValue("DisplayVersion") ?? "").ToString().Trim(),
                                        SourceType = r.Item4 ? "WinPE Offline" : (isGhost ? "Registry Ghost" : "Win32"),
                                        InstallLocation = installLoc,
                                        UninstallString = uninstallStr,
                                        QuietUninstallString = quietUninstallStr,
                                        RegistryKeyPath = (r.Item2 == RegistryView.Registry32 && !r.Item4 && r.Item1 == RegistryHive.LocalMachine)
                                            ? (hivePrefix + subName)
                                            : ((r.Item1 == RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\") + r.Item3 + "\\" + subName),
                                        ExecutablePath = exePath,
                                        EstimatedSizeKB = sizeKb,
                                        InstallDate = (sk.GetValue("InstallDate") ?? "").ToString().Trim(),
                                        IsOfflineHive = r.Item4
                                    };
                                    apps.Add(entry);
                                    if (!string.IsNullOrEmpty(installLoc)) knownPaths.Add(installLoc.TrimEnd('\\'));
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }
        }

        private static void ScanAppXPackagesFast(List<InstalledAppEntry> apps)
        {
            try
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var repo = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                {
                    if (repo == null) return;
                    foreach (string pkgFull in repo.GetSubKeyNames())
                    {
                        try
                        {
                            if (pkgFull.StartsWith("Microsoft.VCLibs", StringComparison.OrdinalIgnoreCase) ||
                                pkgFull.StartsWith("Microsoft.NET.", StringComparison.OrdinalIgnoreCase) ||
                                pkgFull.StartsWith("Microsoft.UI.Xaml", StringComparison.OrdinalIgnoreCase) ||
                                pkgFull.StartsWith("Microsoft.Services.Store", StringComparison.OrdinalIgnoreCase) ||
                                pkgFull.StartsWith("Microsoft.WindowsAppRuntime", StringComparison.OrdinalIgnoreCase) ||
                                pkgFull.Contains(".Resource"))
                                continue;

                            using (var sk = repo.OpenSubKey(pkgFull))
                            {
                                if (sk == null) continue;
                                string rootDir = (sk.GetValue("PackageRootFolder") ?? "").ToString().Trim();
                                if (rootDir.ToLower().Contains("\\systemapps\\")) continue;

                                string[] parts = pkgFull.Split('_');
                                string shortName = parts.Length > 0 ? parts[0] : pkgFull;
                                string ver = parts.Length > 1 ? parts[1] : "";
                                if (!seen.Add(shortName)) continue;

                                string pub = (sk.GetValue("DisplayName") ?? "").ToString().Trim();
                                if (pub.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) pub = "";

                                apps.Add(new InstalledAppEntry
                                {
                                    Name = string.IsNullOrEmpty(pub) ? shortName : pub,
                                    Publisher = shortName.Contains(".") ? shortName.Substring(0, shortName.IndexOf('.')) : "Microsoft Store",
                                    Version = ver,
                                    SourceType = "Store/AppX",
                                    PackageFullName = pkgFull,
                                    InstallLocation = rootDir
                                });
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        private static void ScanAppXPackages(List<InstalledAppEntry> apps)
        {
            try
            {
                int code;
                string ps = "Get-AppxPackage | Where-Object { -not $_.IsFramework -and $_.SignatureKind -ne 'System' } | Select-Object Name, Publisher, Version, PackageFullName, InstallLocation | ConvertTo-Csv -NoTypeInformation";
                string output = UninstallerUtil.RunProcessCapture("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + ps + "\"", 8000, out code);
                if (string.IsNullOrEmpty(output)) return;

                string[] lines = output.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 1; i < lines.Length; i++)
                {
                    var cols = ParseCsvLine(lines[i]);
                    if (cols.Count < 5) continue;
                    string pkgName = cols[0];
                    if (string.IsNullOrEmpty(pkgName)) continue;

                    string pub = cols[1];
                    var cn = Regex.Match(pub, @"CN=([^,]+)");
                    if (cn.Success) pub = cn.Groups[1].Value.Trim();

                    apps.Add(new InstalledAppEntry
                    {
                        Name = pkgName,
                        Publisher = pub,
                        Version = cols[2],
                        SourceType = "Store/AppX",
                        PackageFullName = cols[3],
                        InstallLocation = cols[4]
                    });
                }
            }
            catch { }
        }

        private static void ScanSteamApps(List<InstalledAppEntry> apps, HashSet<string> knownPaths)
        {
            try
            {
                var steamLibs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string defSteam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
                if (Directory.Exists(defSteam)) steamLibs.Add(defSteam);

                try
                {
                    string vdf = Path.Combine(defSteam, "steamapps", "libraryfolders.vdf");
                    if (File.Exists(vdf))
                    {
                        string content = File.ReadAllText(vdf, Encoding.UTF8);
                        foreach (Match m in Regex.Matches(content, @"""path""\s+""([^""]+)"""))
                        {
                            string p = m.Groups[1].Value.Replace("\\\\", "\\");
                            if (Directory.Exists(p)) steamLibs.Add(p);
                        }
                    }
                }
                catch { }

                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.IsReady && d.DriveType == DriveType.Fixed)
                        {
                            string lib = Path.Combine(d.Name, "SteamLibrary");
                            if (Directory.Exists(lib)) steamLibs.Add(lib);
                        }
                    }
                    catch { }
                }

                foreach (string lib in steamLibs)
                {
                    string steamApps = Path.Combine(lib, "steamapps");
                    if (!Directory.Exists(steamApps)) continue;
                    foreach (string acf in Directory.GetFiles(steamApps, "appmanifest_*.acf"))
                    {
                        try
                        {
                            string txt = File.ReadAllText(acf, Encoding.UTF8);
                            string name = MatchVdfVal(txt, "name");
                            string installDir = MatchVdfVal(txt, "installdir");
                            string appId = MatchVdfVal(txt, "appid");
                            string sizeBytesStr = MatchVdfVal(txt, "SizeOnDisk");
                            if (string.IsNullOrEmpty(name)) continue;

                            long sizeKb = 0;
                            long sbVal;
                            if (long.TryParse(sizeBytesStr, out sbVal)) sizeKb = sbVal / 1024;
                            string fullGamePath = Path.Combine(steamApps, "common", installDir);

                            apps.Add(new InstalledAppEntry
                            {
                                Name = name + " (Steam)",
                                Publisher = "Steam / Valve",
                                Version = "AppID " + appId,
                                SourceType = "Steam",
                                InstallLocation = Directory.Exists(fullGamePath) ? fullGamePath : acf,
                                UninstallString = string.IsNullOrEmpty(appId) ? "" : ("steam://uninstall/" + appId),
                                EstimatedSizeKB = sizeKb
                            });
                            if (!string.IsNullOrEmpty(fullGamePath)) knownPaths.Add(fullGamePath.TrimEnd('\\'));
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        private static void ScanScoopApps(List<InstalledAppEntry> apps, HashSet<string> knownPaths)
        {
            var scoopRoots = new List<string>();
            string userScoop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop", "apps");
            string globalScoop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "scoop", "apps");
            if (Directory.Exists(userScoop)) scoopRoots.Add(userScoop);
            if (Directory.Exists(globalScoop)) scoopRoots.Add(globalScoop);

            foreach (string sr in scoopRoots)
            {
                try
                {
                    foreach (string appDir in Directory.GetDirectories(sr))
                    {
                        string appName = Path.GetFileName(appDir);
                        if (string.Equals(appName, "scoop", StringComparison.OrdinalIgnoreCase)) continue;
                        string curDir = Path.Combine(appDir, "current");
                        string ver = "";
                        try
                        {
                            string manifest = Path.Combine(curDir, "manifest.json");
                            if (File.Exists(manifest))
                            {
                                var m = Regex.Match(File.ReadAllText(manifest, Encoding.UTF8), @"""version""\s*:\s*""([^""]+)""");
                                if (m.Success) ver = m.Groups[1].Value;
                            }
                        }
                        catch { }

                        apps.Add(new InstalledAppEntry
                        {
                            Name = appName,
                            Publisher = "Scoop Package",
                            Version = ver,
                            SourceType = "Scoop",
                            InstallLocation = appDir,
                            UninstallString = "scoop uninstall " + appName
                        });
                        knownPaths.Add(appDir.TrimEnd('\\'));
                    }
                }
                catch { }
            }
        }

        private static void ScanPortableApps(List<InstalledAppEntry> apps, HashSet<string> knownPaths, MftSessionCache cache)
        {
            var candidateDirs = new List<string>();
            string localProg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
            if (Directory.Exists(localProg)) candidateDirs.Add(localProg);

            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
                    string p1 = Path.Combine(d.Name, "Tools");
                    string p2 = Path.Combine(d.Name, "Portable");
                    if (Directory.Exists(p1)) candidateDirs.Add(p1);
                    if (Directory.Exists(p2)) candidateDirs.Add(p2);
                }
                catch { }
            }

            // Dùng kết quả từ $MFT cache để tìm thêm các app chứa "Portable"
            if (cache != null)
            {
                foreach (string p in MftFastScanner.SearchPathsByKeywords(cache, new string[] { "portable" }, true, 25))
                {
                    try
                    {
                        if (Directory.Exists(p))
                        {
                            string norm = p.TrimEnd('\\');
                            if (!knownPaths.Contains(norm) && !candidateDirs.Contains(norm))
                            {
                                AddPortableDirAsApp(apps, knownPaths, norm);
                            }
                        }
                    }
                    catch { }
                }
            }

            foreach (string parent in candidateDirs)
            {
                try
                {
                    foreach (string sub in Directory.GetDirectories(parent))
                    {
                        string norm = sub.TrimEnd('\\');
                        if (!knownPaths.Contains(norm))
                            AddPortableDirAsApp(apps, knownPaths, norm);
                    }
                }
                catch { }
            }
        }

        private static void AddPortableDirAsApp(List<InstalledAppEntry> apps, HashSet<string> knownPaths, string dirPath)
        {
            try
            {
                string[] exes = Directory.GetFiles(dirPath, "*.exe", SearchOption.TopDirectoryOnly);
                if (exes.Length == 0) return;

                string mainExe = exes[0];
                string dirName = Path.GetFileName(dirPath);
                foreach (string ex in exes)
                {
                    string fn = Path.GetFileNameWithoutExtension(ex).ToLower();
                    if (!fn.Contains("unins") && !fn.Contains("crash") && !fn.Contains("update"))
                    {
                        mainExe = ex;
                        break;
                    }
                }

                string pub = "";
                string ver = "";
                try
                {
                    var fvi = FileVersionInfo.GetVersionInfo(mainExe);
                    if (!string.IsNullOrEmpty(fvi.CompanyName)) pub = fvi.CompanyName.Trim();
                    if (!string.IsNullOrEmpty(fvi.FileVersion)) ver = fvi.FileVersion.Trim();
                }
                catch { }

                long sizeKb = 0;
                apps.Add(new InstalledAppEntry
                {
                    Name = dirName,
                    Publisher = string.IsNullOrEmpty(pub) ? "Portable App" : pub,
                    Version = ver,
                    SourceType = "Portable",
                    InstallLocation = dirPath,
                    ExecutablePath = mainExe,
                    EstimatedSizeKB = sizeKb
                });
                knownPaths.Add(dirPath);
            }
            catch { }
        }

        private static readonly Tuple<string, string>[] MainboardBloatSignatures = new Tuple<string, string>[]
        {
            Tuple.Create("ASUS", "armoury crate"), Tuple.Create("ASUS", "asus framework"), Tuple.Create("ASUS", "asus optimization"),
            Tuple.Create("ASUS", "asus system control"), Tuple.Create("ASUS", "aura service"), Tuple.Create("ASUS", "aura creator"),
            Tuple.Create("ASUS", "aura lighting"), Tuple.Create("ASUS", "aacambientlighting"), Tuple.Create("ASUS", "ai suite"),
            Tuple.Create("ASUS", "asus grid"), Tuple.Create("ASUS", "myasus"), Tuple.Create("ASUS", "asus live update"),
            Tuple.Create("ASUS", "gamefirst"), Tuple.Create("ASUS", "asus motherboard"), Tuple.Create("ASUS", "asuscomservice"),
            Tuple.Create("GIGABYTE", "gigabyte control center"), Tuple.Create("GIGABYTE", "app center"), Tuple.Create("GIGABYTE", "rgb fusion"),
            Tuple.Create("GIGABYTE", "easytune"), Tuple.Create("GIGABYTE", "aorus engine"), Tuple.Create("GIGABYTE", "gigabyte download"),
            Tuple.Create("GIGABYTE", "@bios"), Tuple.Create("GIGABYTE", "system information viewer"), Tuple.Create("GIGABYTE", "gbt_service"),
            Tuple.Create("MSI", "msi center"), Tuple.Create("MSI", "dragon center"), Tuple.Create("MSI", "msi sdk"),
            Tuple.Create("MSI", "mystic light"), Tuple.Create("MSI", "msi companion"), Tuple.Create("MSI", "msi live update"),
            Tuple.Create("MSI", "msi true color"), Tuple.Create("MSI", "nahimic"),
            Tuple.Create("ASROCK", "polychrome"), Tuple.Create("ASROCK", "asrpolychrome"), Tuple.Create("ASROCK", "asrock app shop"),
            Tuple.Create("ASROCK", "asrock motherboard utility"), Tuple.Create("ASROCK", "a-tuning"), Tuple.Create("ASROCK", "auto driver installer"),
            Tuple.Create("OEM", "dell supportassist"), Tuple.Create("OEM", "mydell"), Tuple.Create("OEM", "hp support assistant"),
            Tuple.Create("OEM", "hp wolf"), Tuple.Create("OEM", "omen gaming hub"), Tuple.Create("OEM", "lenovo vantage"),
            Tuple.Create("OEM", "lenovo now"), Tuple.Create("OEM", "acer care center")
        };

        private static void TagMainboardBloatware(InstalledAppEntry app)
        {
            if (app == null) return;
            string n = (app.Name ?? "").ToLower();
            string p = (app.Publisher ?? "").ToLower();
            string comb = n + " " + p + " " + (app.InstallLocation ?? "").ToLower();

            foreach (var sig in MainboardBloatSignatures)
            {
                if (comb.Contains(sig.Item2))
                {
                    app.IsMainboardBloatware = true;
                    app.MainboardVendor = sig.Item1;
                    return;
                }
            }
        }

        private static void ScanHiddenMainboardServices(List<InstalledAppEntry> apps)
        {
            var svcTargets = new Dictionary<string, Tuple<string, string>>(StringComparer.OrdinalIgnoreCase);
            svcTargets["ArmouryCrateService"] = Tuple.Create("ASUS", "ASUS Armoury Crate Service (Ngầm)");
            svcTargets["AsusCertService"] = Tuple.Create("ASUS", "ASUS Cert Service (Ngầm)");
            svcTargets["LightingService"] = Tuple.Create("ASUS", "ASUS AURA Lighting Service");
            svcTargets["ASUSOptimization"] = Tuple.Create("ASUS", "ASUS System Optimization Service");
            svcTargets["GBT_Service"] = Tuple.Create("GIGABYTE", "GIGABYTE Control Service (Ngầm)");
            svcTargets["GIGABYTE Update Service"] = Tuple.Create("GIGABYTE", "GIGABYTE Auto Update Service");
            svcTargets["MSI_Center_Service"] = Tuple.Create("MSI", "MSI Center Background Service");
            svcTargets["MSI_Central_Service"] = Tuple.Create("MSI", "MSI Central Background Service");
            svcTargets["Mystic_Light_Service"] = Tuple.Create("MSI", "MSI Mystic Light Service");
            svcTargets["AsrPolychromeRGB"] = Tuple.Create("ASRock", "ASRock Polychrome RGB Service");
            svcTargets["ASRockAutoDriverInstaller"] = Tuple.Create("ASRock", "ASRock Auto Driver Installer Service");

            try
            {
                using (var svcRoot = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                {
                    if (svcRoot == null) return;
                    foreach (var kv in svcTargets)
                    {
                        try
                        {
                            using (var sk = svcRoot.OpenSubKey(kv.Key))
                            {
                                if (sk == null) continue;
                                string img = (sk.GetValue("ImagePath") ?? "").ToString().Trim().Trim('"');
                                string exeOnly = ExtractExePath(img);
                                string dir = "";
                                try { if (!string.IsNullOrEmpty(exeOnly)) dir = Path.GetDirectoryName(exeOnly); } catch { }

                                apps.Add(new InstalledAppEntry
                                {
                                    Name = kv.Value.Item2,
                                    Publisher = kv.Value.Item1 + " Mainboard",
                                    Version = "Service",
                                    SourceType = "App Mainboard",
                                    InstallLocation = dir,
                                    ExecutablePath = exeOnly,
                                    RegistryKeyPath = @"HKLM\SYSTEM\CurrentControlSet\Services\" + kv.Key,
                                    IsMainboardBloatware = true,
                                    MainboardVendor = kv.Value.Item1
                                });
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        private static void ScorePupFastOnly(InstalledAppEntry app)
        {
            int score = 0;
            var reasons = new List<string>();
            string combined = ((app.Name ?? "") + " " + (app.Publisher ?? "") + " " + (app.InstallLocation ?? "")).ToLower();

            foreach (string kw in PupCrackKeywords)
            {
                if (combined.Contains(kw))
                {
                    score += 55;
                    reasons.Add("Từ khóa Crack/PUP: " + kw);
                    break;
                }
            }

            if (app.SourceType == "Registry Ghost")
            {
                score += 10;
                reasons.Add("Gói Bóng ma (mất file gốc)");
            }

            string locLower = (app.InstallLocation ?? "").ToLower();
            if (!string.IsNullOrEmpty(locLower) &&
                (locLower.Contains("\\appdata\\roaming\\") || locLower.Contains("\\temp\\") || locLower.Contains("\\users\\public\\")))
            {
                score += 20;
                reasons.Add("Nằm ở thư mục ẩn AppData/Temp");
            }

            if (app.IsMainboardBloatware)
            {
                if (score < 35) score = 35;
                reasons.Add("App hãng Main (" + app.MainboardVendor + " Bloat)");
            }

            if (score > 100) score = 100;
            app.RiskScore = score;
            if (score >= 60) app.RiskLevel = "Nguy hiểm / Crack";
            else if (score >= 25) app.RiskLevel = "Nghi ngờ PUP";
            else app.RiskLevel = "An toàn";
            app.RiskReason = string.Join("; ", reasons.ToArray());
        }

        private static string ExtractAnyFilePath(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = Environment.ExpandEnvironmentVariables(raw.Trim());
            int comma = s.LastIndexOf(',');
            if (comma > 0 && comma > s.Length - 6) s = s.Substring(0, comma).Trim();
            s = s.Trim('"');
            if (s.StartsWith("\""))
            {
                int q = s.IndexOf('"', 1);
                if (q > 1) s = s.Substring(1, q - 1);
            }
            if (s.ToLower().Contains("msiexec")) return "";
            return Path.IsPathRooted(s) ? s : "";
        }

        private static string ExtractExePath(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = Environment.ExpandEnvironmentVariables(raw.Trim());
            if (s.StartsWith("\""))
            {
                int q = s.IndexOf('"', 1);
                if (q > 1) s = s.Substring(1, q - 1);
            }
            else
            {
                int exeIdx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (exeIdx > 0) s = s.Substring(0, exeIdx + 4);
            }
            int comma = s.LastIndexOf(',');
            if (comma > 0 && comma > s.Length - 6) s = s.Substring(0, comma).Trim();
            s = s.Trim('"');
            if (s.ToLower().Contains("msiexec")) return "";
            return Path.IsPathRooted(s) ? s : "";
        }

        private static string MatchVdfVal(string content, string key)
        {
            var m = Regex.Match(content, "\"" + Regex.Escape(key) + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : "";
        }

        private static List<string> ParseCsvLine(string line)
        {
            var list = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"') inQuotes = !inQuotes;
                else if (c == ',' && !inQuotes) { list.Add(sb.ToString().Trim()); sb.Clear(); }
                else sb.Append(c);
            }
            list.Add(sb.ToString().Trim());
            return list;
        }
    }
}
