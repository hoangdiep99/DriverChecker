using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace DriverChecker
{
    public class JunkCleanTarget
    {
        public string Id;
        public string Name;
        public string PathDisplay;
        public string Description;
        public long SizeBytes;
        public int FileCount;
        public bool Checked;
        public bool IsRecycleBin;
        public bool NeedsWuauservPause;
        public string[] FolderPaths;

        public JunkCleanTarget()
        {
            Id = "";
            Name = "";
            PathDisplay = "";
            Description = "";
            SizeBytes = 0;
            FileCount = 0;
            Checked = true;
            IsRecycleBin = false;
            NeedsWuauservPause = false;
            FolderPaths = new string[0];
        }
    }

    public class StartupEntryItem
    {
        public string Name;
        public string SourceKind;      // HKLM Run, HKCU Run, Startup Folder, Scheduled Task
        public string RegistrySubKey;  // SubKey path (e.g. SOFTWARE\Microsoft\Windows\CurrentVersion\Run)
        public RegistryHive Hive;
        public RegistryView View;
        public string Command;
        public string ApprovedSubKey;
        public bool IsEnabled;
        public string FilePath;

        public StartupEntryItem()
        {
            Name = "";
            SourceKind = "";
            RegistrySubKey = "";
            Hive = RegistryHive.CurrentUser;
            View = RegistryView.Default;
            Command = "";
            ApprovedSubKey = "";
            IsEnabled = true;
            FilePath = "";
        }
    }

    public static class SystemJunkCleaner
    {
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHQueryRecycleBin(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool MoveFileEx(string lpExistingFileName, string lpNewFileName, int dwFlags);

        private const int MOVEFILE_DELAY_UNTIL_REBOOT = 0x4;

        public static List<JunkCleanTarget> ScanSystemJunkTargets()
        {
            var targets = new List<JunkCleanTarget>();
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

            targets.Add(BuildTarget("WIN_TEMP", "Thư mục tạm Windows (Windows\\Temp)",
                Path.Combine(winDir, "Temp"), "File tạm hệ thống và bộ cài cũ", true, false));

            targets.Add(BuildTarget("USER_TEMP", "Thư mục tạm Người dùng (%TEMP%)",
                Path.GetTempPath(), "File giải nén, cache tạm ứng dụng đang dùng", true, false));

            targets.Add(BuildTarget("WU_CACHE", "Bộ đệm Windows Update (SoftwareDistribution)",
                Path.Combine(winDir, @"SoftwareDistribution\Download"),
                "Gói cập nhật Windows cũ đã tải xuống (tự dừng nhẹ wuauserv khi dọn)", true, true));

            targets.Add(BuildTarget("CRASH_WER", "CrashDumps & Báo cáo lỗi WER",
                new string[]
                {
                    Path.Combine(localApp, "CrashDumps"),
                    Path.Combine(progData, @"Microsoft\Windows\WER\ReportArchive"),
                    Path.Combine(progData, @"Microsoft\Windows\WER\ReportQueue")
                },
                "Các file dump crash ứng dụng và báo cáo lỗi cũ", true, false));

            targets.Add(BuildTarget("DELIVERY_OPT", "Cache Delivery Optimization",
                Path.Combine(winDir, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache"),
                "Bộ nhớ đệm chia sẻ tải cập nhật Store/Windows", true, false));

            targets.Add(BuildTarget("PREFETCH", "Bộ đệm khởi động Prefetch",
                Path.Combine(winDir, "Prefetch"),
                "Dữ liệu nạp trước ứng dụng (không bắt buộc, để mặc định bỏ tích)", false, false));

            // Thùng rác Recycle Bin
            long rbSize = 0;
            int rbCount = 0;
            try
            {
                var info = new SHQUERYRBINFO();
                info.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO));
                if (SHQueryRecycleBin(null, ref info) == 0)
                {
                    rbSize = info.i64Size;
                    rbCount = (int)Math.Min(int.MaxValue, info.i64NumItems);
                }
            }
            catch { }

            targets.Add(new JunkCleanTarget
            {
                Id = "RECYCLE_BIN",
                Name = "Thùng rác (Recycle Bin)",
                PathDisplay = "Tất cả ổ đĩa",
                Description = "Các tệp đã xóa nằm trong Thùng rác",
                SizeBytes = rbSize,
                FileCount = rbCount,
                Checked = true,
                IsRecycleBin = true
            });

            return targets;
        }

        private static JunkCleanTarget BuildTarget(string id, string name, string singlePath, string desc, bool defaultCheck, bool pauseWu)
        {
            return BuildTarget(id, name, new string[] { singlePath }, desc, defaultCheck, pauseWu);
        }

        private static JunkCleanTarget BuildTarget(string id, string name, string[] paths, string desc, bool defaultCheck, bool pauseWu)
        {
            long totalSize = 0;
            int count = 0;
            foreach (string p in paths)
            {
                if (string.IsNullOrEmpty(p) || !Directory.Exists(p)) continue;
                AccumulateSize(p, ref totalSize, ref count, 4000);
            }

            return new JunkCleanTarget
            {
                Id = id,
                Name = name,
                PathDisplay = string.Join("; ", paths),
                Description = desc,
                SizeBytes = totalSize,
                FileCount = count,
                Checked = defaultCheck,
                NeedsWuauservPause = pauseWu,
                FolderPaths = paths
            };
        }

        private static void AccumulateSize(string dir, ref long totalSize, ref int count, int maxFiles)
        {
            try
            {
                var stack = new Stack<string>();
                stack.Push(dir);
                while (stack.Count > 0 && count < maxFiles)
                {
                    string cur = stack.Pop();
                    try
                    {
                        foreach (string f in Directory.GetFiles(cur))
                        {
                            try { totalSize += new FileInfo(f).Length; } catch { }
                            count++;
                            if (count >= maxFiles) break;
                        }
                        foreach (string sub in Directory.GetDirectories(cur))
                        {
                            FileAttributes attr = File.GetAttributes(sub);
                            if ((attr & FileAttributes.ReparsePoint) == 0) stack.Push(sub);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        public static void CleanSelectedTargets(List<JunkCleanTarget> targets, out long freedBytes, out int removedFiles)
        {
            int skippedLocked;
            long skippedBytes;
            List<string> lockedPaths;
            CleanSelectedTargets(targets, out freedBytes, out removedFiles, out skippedLocked, out skippedBytes, out lockedPaths);
        }

        public static void CleanSelectedTargets(List<JunkCleanTarget> targets, out long freedBytes, out int removedFiles,
            out int skippedLockedFiles, out long skippedLockedBytes, out List<string> lockedFilePaths)
        {
            freedBytes = 0;
            removedFiles = 0;
            skippedLockedFiles = 0;
            skippedLockedBytes = 0;
            lockedFilePaths = new List<string>();
            bool pausedWu = false;

            if (targets.Any(t => t.Checked && t.NeedsWuauservPause))
            {
                int c;
                UninstallerUtil.RunProcessCapture("net.exe", "stop wuauserv", 6000, out c);
                pausedWu = (c == 0);
            }

            try
            {
                foreach (var t in targets)
                {
                    if (!t.Checked) continue;
                    if (t.IsRecycleBin)
                    {
                        try
                        {
                            int res = SHEmptyRecycleBin(IntPtr.Zero, null, 1 | 2 | 4); // NOCONFIRMATION | NOPROGRESSUI | NOSOUND
                            if (res == 0)
                            {
                                freedBytes += t.SizeBytes;
                                removedFiles += Math.Max(1, t.FileCount);
                            }
                        }
                        catch { }
                    }
                    else
                    {
                        foreach (string root in t.FolderPaths)
                        {
                            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                            CleanDirectoryContents(root, ref freedBytes, ref removedFiles, ref skippedLockedFiles, ref skippedLockedBytes, lockedFilePaths);
                        }
                    }
                }
            }
            finally
            {
                if (pausedWu)
                {
                    int c;
                    UninstallerUtil.RunProcessCapture("net.exe", "start wuauserv", 5000, out c);
                }
            }
        }

        public static int ScheduleDeleteOnReboot(List<string> filePaths)
        {
            int queued = 0;
            if (filePaths == null) return 0;
            for (int i = 0; i < filePaths.Count; i++)
            {
                try
                {
                    if (MoveFileEx(filePaths[i], null, MOVEFILE_DELAY_UNTIL_REBOOT)) queued++;
                }
                catch { }
            }
            return queued;
        }

        private static void CleanDirectoryContents(string dir, ref long freed, ref int cnt,
            ref int lockedCnt, ref long lockedBytes, List<string> lockedPaths)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    long len = 0;
                    try { len = new FileInfo(f).Length; } catch { }
                    try
                    {
                        File.SetAttributes(f, FileAttributes.Normal);
                        File.Delete(f);
                        freed += len;
                        cnt++;
                    }
                    catch
                    {
                        lockedCnt++;
                        lockedBytes += len;
                        if (lockedPaths != null && lockedPaths.Count < 2000) lockedPaths.Add(f);
                    }
                }
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    try
                    {
                        FileAttributes attr = File.GetAttributes(sub);
                        if ((attr & FileAttributes.ReparsePoint) != 0) continue;
                    }
                    catch { continue; }

                    CleanDirectoryContents(sub, ref freed, ref cnt, ref lockedCnt, ref lockedBytes, lockedPaths);
                    try { Directory.Delete(sub, false); } catch { }
                }
            }
            catch { }
        }
    }

    public static class StartupItemManager
    {
        public static List<StartupEntryItem> ScanAllStartupItems()
        {
            var list = new List<StartupEntryItem>();

            ReadRunKey(RegistryHive.CurrentUser, RegistryView.Default, "HKCU Run",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", list);

            ReadRunKey(RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM Run (64-bit)",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", list);

            ReadRunKey(RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM Run (32-bit)",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32", list);

            ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                "Startup (User)", RegistryHive.CurrentUser,
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder", list);

            ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
                "Startup (All Users)", RegistryHive.LocalMachine,
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder", list);

            ReadLogonScheduledTasks(list);

            return list.OrderBy(x => x.IsEnabled ? 0 : 1).ThenBy(x => x.Name).ToList();
        }

        private static void ReadRunKey(RegistryHive hive, RegistryView view, string kind, string subKey, string approvedKey, List<StartupEntryItem> list)
        {
            try
            {
                using (var bk = RegistryKey.OpenBaseKey(hive, view))
                using (var rk = bk.OpenSubKey(subKey))
                {
                    if (rk == null) return;
                    var disabledSet = ReadDisabledApprovedNames(bk, approvedKey);
                    foreach (string valName in rk.GetValueNames())
                    {
                        if (string.IsNullOrEmpty(valName)) continue;
                        string cmd = (rk.GetValue(valName) ?? "").ToString().Trim();
                        list.Add(new StartupEntryItem
                        {
                            Name = valName,
                            SourceKind = kind,
                            RegistrySubKey = subKey,
                            Hive = hive,
                            View = view,
                            Command = cmd,
                            ApprovedSubKey = approvedKey,
                            IsEnabled = !disabledSet.Contains(valName),
                            FilePath = ExtractExecutableFromCmd(cmd)
                        });
                    }
                }
            }
            catch { }
        }

        private static void ReadStartupFolder(string dir, string kind, RegistryHive hive, string approvedKey, List<StartupEntryItem> list)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            try
            {
                var disabledSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var bk = RegistryKey.OpenBaseKey(hive, RegistryView.Default))
                {
                    disabledSet = ReadDisabledApprovedNames(bk, approvedKey);
                }

                foreach (string f in Directory.GetFiles(dir))
                {
                    string fn = Path.GetFileName(f);
                    if (string.Equals(fn, "desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new StartupEntryItem
                    {
                        Name = Path.GetFileNameWithoutExtension(f),
                        SourceKind = kind,
                        Hive = hive,
                        Command = f,
                        ApprovedSubKey = approvedKey,
                        IsEnabled = !disabledSet.Contains(fn),
                        FilePath = f
                    });
                }
            }
            catch { }
        }

        private static void ReadLogonScheduledTasks(List<StartupEntryItem> list)
        {
            try
            {
                int c;
                string csv = UninstallerUtil.RunProcessCapture("schtasks.exe", "/Query /FO CSV /V", 6000, out c);
                if (string.IsNullOrEmpty(csv)) return;
                string[] lines = csv.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (int i = 1; i < lines.Length; i++)
                {
                    var cols = SplitCsv(lines[i]);
                    if (cols.Count < 19) continue;
                    string taskName = cols[1];
                    if (string.IsNullOrEmpty(taskName) || !taskName.StartsWith("\\")) continue;
                    if (taskName.StartsWith("\\Microsoft\\Windows\\", StringComparison.OrdinalIgnoreCase)) continue;

                    string scheduleType = cols[18].ToLower();
                    if (!scheduleType.Contains("logon") && !scheduleType.Contains("startup") && !scheduleType.Contains("đăng nhập") && !scheduleType.Contains("khởi động"))
                        continue;

                    if (!seen.Add(taskName)) continue;
                    string status = cols[3].ToLower();
                    bool enabled = !status.Contains("disabled") && !status.Contains("vô hiệu");
                    string taskRun = cols[8];

                    list.Add(new StartupEntryItem
                    {
                        Name = Path.GetFileName(taskName),
                        SourceKind = "Scheduled Task",
                        RegistrySubKey = taskName,
                        Command = taskRun,
                        IsEnabled = enabled,
                        FilePath = ExtractExecutableFromCmd(taskRun)
                    });
                }
            }
            catch { }
        }

        public static bool SetItemEnabled(StartupEntryItem item, bool enable)
        {
            if (item == null) return false;
            try
            {
                if (item.SourceKind == "Scheduled Task")
                {
                    int c;
                    string args = string.Format("/Change /TN \"{0}\" {1}", item.RegistrySubKey, enable ? "/ENABLE" : "/DISABLE");
                    UninstallerUtil.RunProcessCapture("schtasks.exe", args, 5000, out c);
                    if (c == 0) { item.IsEnabled = enable; return true; }
                    return false;
                }
                else
                {
                    using (var bk = RegistryKey.OpenBaseKey(item.Hive, item.View))
                    using (var ak = bk.CreateSubKey(item.ApprovedSubKey))
                    {
                        if (ak == null) return false;
                        string keyValName = item.SourceKind.StartsWith("Startup") ? Path.GetFileName(item.FilePath) : item.Name;
                        byte[] data = new byte[12];
                        data[0] = (byte)(enable ? 2 : 3);
                        ak.SetValue(keyValName, data, RegistryValueKind.Binary);
                        item.IsEnabled = enable;
                        return true;
                    }
                }
            }
            catch { return false; }
        }

        public static bool DeleteStartupItem(StartupEntryItem item)
        {
            if (item == null) return false;
            try
            {
                if (item.SourceKind == "Scheduled Task")
                {
                    return CrapwareBuster.DeleteScheduledTask(item.RegistrySubKey);
                }
                else if (item.SourceKind.StartsWith("Startup"))
                {
                    if (File.Exists(item.FilePath)) { File.Delete(item.FilePath); return true; }
                    return false;
                }
                else
                {
                    using (var bk = RegistryKey.OpenBaseKey(item.Hive, item.View))
                    using (var rk = bk.OpenSubKey(item.RegistrySubKey, true))
                    {
                        if (rk != null) { rk.DeleteValue(item.Name, false); return true; }
                    }
                }
            }
            catch { }
            return false;
        }

        private static HashSet<string> ReadDisabledApprovedNames(RegistryKey baseKey, string approvedSubKey)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var k = baseKey.OpenSubKey(approvedSubKey))
                {
                    if (k == null) return set;
                    foreach (string v in k.GetValueNames())
                    {
                        byte[] bytes = k.GetValue(v) as byte[];
                        if (bytes != null && bytes.Length > 0 && bytes[0] != 2 && bytes[0] != 6)
                        {
                            set.Add(v);
                        }
                    }
                }
            }
            catch { }
            return set;
        }

        private static List<string> SplitCsv(string line)
        {
            var cols = new List<string>();
            var sb = new StringBuilder();
            bool inQ = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (ch == '"') inQ = !inQ;
                else if (ch == ',' && !inQ) { cols.Add(sb.ToString().Trim()); sb.Clear(); }
                else sb.Append(ch);
            }
            cols.Add(sb.ToString().Trim());
            return cols;
        }

        private static string ExtractExecutableFromCmd(string cmd)
        {
            if (string.IsNullOrEmpty(cmd)) return "";
            string s = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (s.StartsWith("\""))
            {
                int q = s.IndexOf('"', 1);
                if (q > 1) s = s.Substring(1, q - 1);
            }
            else
            {
                int idx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (idx > 0) s = s.Substring(0, idx + 4);
            }
            return s.Trim('"');
        }
    }

    public static class PostInstallTweaksHelper
    {
        public static string CheckBitLockerSummary(out bool anyEncrypted)
        {
            anyEncrypted = false;
            var encryptedVols = new List<string>();
            try
            {
                using (var searcher = new ManagementObjectSearcher(@"root\cimv2\security\microsoftvolumeencryption",
                    "SELECT DriveLetter, ProtectionStatus FROM Win32_EncryptableVolume"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string dl = (obj["DriveLetter"] ?? "").ToString();
                        int ps = 0;
                        try { ps = Convert.ToInt32(obj["ProtectionStatus"] ?? 0); } catch { }
                        if (ps == 1 && !string.IsNullOrEmpty(dl))
                        {
                            anyEncrypted = true;
                            encryptedVols.Add(dl);
                        }
                    }
                }
            }
            catch
            {
                // Fallback manage-bde cho trường hợp WMI security namespace giới hạn
                try
                {
                    int c;
                    string outTxt = UninstallerUtil.RunProcessCapture("manage-bde.exe", "-status C:", 4000, out c);
                    if (outTxt.IndexOf("Protection On", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        anyEncrypted = true;
                        encryptedVols.Add("C:");
                    }
                }
                catch { }
            }

            if (anyEncrypted)
                return "Cảnh báo BitLocker ĐANG BẬT trên ổ: " + string.Join(", ", encryptedVols.ToArray()) + " (Hãy sao lưu Recovery Key trước khi cài lại Win/Ghost!)";
            return "An toàn: Không có phân vùng nào đang bị khóa mã hóa BitLocker.";
        }

        public static bool EnableHighOrUltimatePerformancePlan(out string planName)
        {
            planName = "High Performance";
            int c;
            // Thử bật Ultimate Performance nếu có sẵn hoặc nhân bản từ GUID chuẩn
            string listTxt = UninstallerUtil.RunProcessCapture("powercfg.exe", "/list", 4000, out c);
            if (!listTxt.Contains("Ultimate Performance"))
            {
                UninstallerUtil.RunProcessCapture("powercfg.exe", "-duplicatescheme e9a42b02-d5df-448d-aa00-03f14749eb61", 4000, out c);
                listTxt = UninstallerUtil.RunProcessCapture("powercfg.exe", "/list", 4000, out c);
            }
            var m = System.Text.RegularExpressions.Regex.Match(listTxt, @"([0-9a-fA-F\-]{36})\s+\(Ultimate Performance\)");
            if (m.Success)
            {
                UninstallerUtil.RunProcessCapture("powercfg.exe", "/setactive " + m.Groups[1].Value, 4000, out c);
                if (c == 0) { planName = "Ultimate Performance"; return true; }
            }
            UninstallerUtil.RunProcessCapture("powercfg.exe", "/setactive 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", 4000, out c);
            return c == 0;
        }

        public static bool IsFastStartupDisabled()
        {
            try
            {
                object v = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 1);
                return v != null && Convert.ToInt32(v) == 0;
            }
            catch { return false; }
        }

        public static bool SetFastStartupDisabled(bool disable)
        {
            try
            {
                Registry.SetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Power",
                    "HiberbootEnabled", disable ? 0 : 1, RegistryValueKind.DWord);
                return true;
            }
            catch { return false; }
        }

        public static bool IsFileExtensionsShown()
        {
            try
            {
                object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 1);
                return v != null && Convert.ToInt32(v) == 0;
            }
            catch { return false; }
        }

        public static bool SetShowFileExtensions(bool show)
        {
            try
            {
                Registry.SetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    "HideFileExt", show ? 0 : 1, RegistryValueKind.DWord);
                return true;
            }
            catch { return false; }
        }

        public static bool RestoreClassicPhotoViewer()
        {
            try
            {
                string[] exts = new string[] { ".bmp", ".dib", ".gif", ".jfif", ".jpe", ".jpeg", ".jpg", ".jxr", ".png", ".tif", ".tiff", ".wdp" };
                string capKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows Photo Viewer\Capabilities\FileAssociations";
                foreach (string ext in exts)
                {
                    string cls = (ext == ".tif" || ext == ".tiff") ? "PhotoViewer.FileAssoc.Tiff" : "PhotoViewer.FileAssoc.Bitmap";
                    Registry.SetValue(capKey, ext, cls, RegistryValueKind.String);
                    Registry.SetValue(@"HKEY_CURRENT_USER\Software\Classes\" + ext, "", cls, RegistryValueKind.String);
                }
                Registry.SetValue(@"HKEY_CURRENT_USER\Software\Classes\PhotoViewer.FileAssoc.Bitmap\shell\open\command", "",
                    "\"%SystemRoot%\\System32\\rundll32.exe\" \"%ProgramFiles%\\Windows Photo Viewer\\PhotoViewer.dll\", ImageView_Fullscreen %1",
                    RegistryValueKind.ExpandString);
                return true;
            }
            catch { return false; }
        }
    }
}
