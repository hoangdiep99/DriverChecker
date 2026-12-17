using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using Microsoft.Win32;

namespace DriverChecker
{
    public static class RestartManagerHelper
    {
        private const int RmRebootReasonNone = 0;
        private const int CCH_RM_MAX_APP_NAME = 255;
        private const int CCH_RM_MAX_SVC_NAME = 63;

        private enum RM_APP_TYPE
        {
            RmUnknownApp = 0,
            RmMainWindow = 1,
            RmOtherWindow = 2,
            RmService = 3,
            RmExplorer = 4,
            RmConsole = 5,
            RmCritical = 1000
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RM_UNIQUE_PROCESS
        {
            public int dwProcessId;
            public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct RM_PROCESS_INFO
        {
            public RM_UNIQUE_PROCESS Process;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_APP_NAME + 1)]
            public string strAppName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_SVC_NAME + 1)]
            public string strServiceShortName;
            public RM_APP_TYPE ApplicationType;
            public uint AppStatus;
            public uint TSSessionId;
            [MarshalAs(UnmanagedType.Bool)]
            public bool bRestartable;
        }

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, string strSessionKey);

        [DllImport("rstrtmgr.dll")]
        private static extern int RmEndSession(uint pSessionHandle);

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        private static extern int RmRegisterResources(uint pSessionHandle, uint nFiles, string[] rgsFileNames, uint nApplications, IntPtr rgApplications, uint nServices, string[] rgsServiceNames);

        [DllImport("rstrtmgr.dll")]
        private static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded, ref uint pnProcInfo, [In, Out] RM_PROCESS_INFO[] rgAffectedApps, ref uint lpdwRebootReasons);

        public static List<string> FindLockingProcesses(string targetPath, out List<int> lockingPids)
        {
            var names = new List<string>();
            lockingPids = new List<int>();
            if (string.IsNullOrEmpty(targetPath)) return names;

            var filesToCheck = new List<string>();
            try
            {
                if (File.Exists(targetPath))
                {
                    filesToCheck.Add(targetPath);
                }
                else if (Directory.Exists(targetPath))
                {
                    foreach (string f in Directory.GetFiles(targetPath, "*.*", SearchOption.AllDirectories))
                    {
                        string ext = Path.GetExtension(f).ToLower();
                        if (ext == ".exe" || ext == ".dll" || ext == ".sys" || ext == ".ocx")
                        {
                            filesToCheck.Add(f);
                            if (filesToCheck.Count >= 35) break;
                        }
                    }
                }
            }
            catch { }

            if (filesToCheck.Count == 0) return names;

            uint handle = 0;
            try
            {
                string key = Guid.NewGuid().ToString();
                if (RmStartSession(out handle, 0, key) != 0) return names;

                if (RmRegisterResources(handle, (uint)filesToCheck.Count, filesToCheck.ToArray(), 0, IntPtr.Zero, 0, null) != 0)
                    return names;

                uint pnProcInfoNeeded = 0;
                uint pnProcInfo = 0;
                uint rebootReasons = RmRebootReasonNone;
                int res = RmGetList(handle, out pnProcInfoNeeded, ref pnProcInfo, null, ref rebootReasons);
                if (res == 234 && pnProcInfoNeeded > 0) // ERROR_MORE_DATA
                {
                    var infos = new RM_PROCESS_INFO[pnProcInfoNeeded];
                    pnProcInfo = pnProcInfoNeeded;
                    res = RmGetList(handle, out pnProcInfoNeeded, ref pnProcInfo, infos, ref rebootReasons);
                    if (res == 0)
                    {
                        var seen = new HashSet<int>();
                        int curPid = Process.GetCurrentProcess().Id;
                        for (int i = 0; i < pnProcInfo; i++)
                        {
                            int pid = infos[i].Process.dwProcessId;
                            if (pid == curPid) continue;
                            if (seen.Add(pid))
                            {
                                lockingPids.Add(pid);
                                string appLabel = string.IsNullOrEmpty(infos[i].strAppName) ? ("PID " + pid) : (infos[i].strAppName + " (PID " + pid + ")");
                                names.Add(appLabel);
                            }
                        }
                    }
                }
            }
            catch { }
            finally
            {
                if (handle != 0)
                {
                    try { RmEndSession(handle); } catch { }
                }
            }

            return names;
        }
    }

    public static class SafeModeWinPeHelper
    {
        public const string OFFLINE_SW_NAME = "DC_OFFLINE_SW";
        public const string OFFLINE_SYS_NAME = "DC_OFFLINE_SYS";
        public const string OFFLINE_USER_NAME = "DC_OFFLINE_USER";

        public static bool IsWinPeEnvironment()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\MiniNT"))
                {
                    if (k != null) return true;
                }
                string sysRoot = Environment.GetEnvironmentVariable("SystemRoot") ?? "";
                if (sysRoot.StartsWith("X:\\", StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
            return false;
        }

        public static bool IsOfflineHiveMounted()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(OFFLINE_SW_NAME))
                {
                    return k != null;
                }
            }
            catch { return false; }
        }

        public static string DetectOfflineWindowsRoot()
        {
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
                    string win = Path.Combine(d.Name, "Windows");
                    string sw = Path.Combine(win, @"System32\Config\SOFTWARE");
                    if (File.Exists(sw) && !d.Name.StartsWith("X:", StringComparison.OrdinalIgnoreCase))
                        return d.Name.TrimEnd('\\');
                }
            }
            catch { }
            return "";
        }

        public static bool MountOfflineWindowsHives(string driveRoot, out string message)
        {
            message = "";
            try
            {
                if (string.IsNullOrEmpty(driveRoot)) driveRoot = DetectOfflineWindowsRoot();
                if (string.IsNullOrEmpty(driveRoot))
                {
                    message = "Không tìm thấy phân vùng Windows đích để mount Registry Offline.";
                    return false;
                }

                string swFile = Path.Combine(driveRoot + "\\", @"Windows\System32\Config\SOFTWARE");
                string sysFile = Path.Combine(driveRoot + "\\", @"Windows\System32\Config\SYSTEM");
                if (!File.Exists(swFile) || !File.Exists(sysFile))
                {
                    message = "Không tìm thấy file hive SOFTWARE / SYSTEM tại " + driveRoot;
                    return false;
                }

                UnloadOfflineWindowsHives();

                int c1, c2;
                string o1 = UninstallerUtil.RunProcessCapture("reg.exe", string.Format("load HKLM\\{0} \"{1}\"", OFFLINE_SW_NAME, swFile), 8000, out c1);
                string o2 = UninstallerUtil.RunProcessCapture("reg.exe", string.Format("load HKLM\\{0} \"{1}\"", OFFLINE_SYS_NAME, sysFile), 8000, out c2);

                // Mount thêm NTUSER.DAT đầu tiên tìm được trong Users
                string usersDir = Path.Combine(driveRoot + "\\", "Users");
                if (Directory.Exists(usersDir))
                {
                    foreach (string uDir in Directory.GetDirectories(usersDir))
                    {
                        string fn = Path.GetFileName(uDir).ToLower();
                        if (fn == "public" || fn == "default" || fn == "default user" || fn == "all users") continue;
                        string ntUser = Path.Combine(uDir, "NTUSER.DAT");
                        if (File.Exists(ntUser))
                        {
                            int c3;
                            UninstallerUtil.RunProcessCapture("reg.exe", string.Format("load HKLM\\{0} \"{1}\"", OFFLINE_USER_NAME, ntUser), 8000, out c3);
                            if (c3 == 0) break;
                        }
                    }
                }

                if (c1 == 0 && c2 == 0)
                {
                    message = "Đã nạp thành công Registry Offline từ " + driveRoot + "\\Windows!";
                    return true;
                }
                message = "Lỗi mount Hive: " + o1 + " " + o2;
                return false;
            }
            catch (Exception ex)
            {
                message = "Lỗi: " + ex.Message;
                return false;
            }
        }

        public static void UnloadOfflineWindowsHives()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            int c;
            UninstallerUtil.RunProcessCapture("reg.exe", "unload HKLM\\" + OFFLINE_SW_NAME, 5000, out c);
            UninstallerUtil.RunProcessCapture("reg.exe", "unload HKLM\\" + OFFLINE_SYS_NAME, 5000, out c);
            UninstallerUtil.RunProcessCapture("reg.exe", "unload HKLM\\" + OFFLINE_USER_NAME, 5000, out c);
        }

        public static bool QueueForSafeModeAndReboot(string appName, List<string> paths, List<string> regKeys, List<string> serviceNames, out string message)
        {
            message = "";
            try
            {
                var lines = new List<string>();
                lines.Add("APP|" + (appName ?? "StubbornApp"));
                if (serviceNames != null)
                {
                    foreach (string s in serviceNames.Distinct(StringComparer.OrdinalIgnoreCase))
                        if (!string.IsNullOrEmpty(s)) lines.Add("SVC|" + s);
                }
                if (paths != null)
                {
                    foreach (string p in paths.Distinct(StringComparer.OrdinalIgnoreCase))
                        if (!string.IsNullOrEmpty(p)) lines.Add("PATH|" + p);
                }
                if (regKeys != null)
                {
                    foreach (string k in regKeys.Distinct(StringComparer.OrdinalIgnoreCase))
                        if (!string.IsNullOrEmpty(k)) lines.Add("REG|" + k);
                }

                File.WriteAllLines(UninstallerUtil.SafeModeQueuePath, lines.ToArray(), Encoding.UTF8);

                string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                Registry.SetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce",
                    "*DriverCheckerSafeClean", "\"" + exePath + "\" /safemode-clean");

                int exitBcd;
                string outBcd = UninstallerUtil.RunProcessCapture("bcdedit.exe", "/set {current} safeboot minimal", 6000, out exitBcd);
                if (exitBcd != 0)
                {
                    message = "Không thể đặt cờ Safe Mode (bcdedit): " + outBcd;
                    return false;
                }

                Logger.Log("Đã xếp lịch dọn qua Safe Mode cho " + appName + " và khởi động lại.");
                Process.Start("shutdown.exe", "/r /t 4 /c \"DriverChecker đang chuyển vào Safe Mode để diệt app cứng đầu và sẽ tự quay lại Windows.\"");
                message = "Đang khởi động lại vào Safe Mode...";
                return true;
            }
            catch (Exception ex)
            {
                message = "Lỗi cấu hình Safe Mode: " + ex.Message;
                return false;
            }
        }

        public static void ExecuteSafeModeQueueOnBoot()
        {
            Logger.Log("=== BẮT ĐẦU DỌN TỰ ĐỘNG TRONG SAFE MODE (/safemode-clean) ===");
            try
            {
                if (File.Exists(UninstallerUtil.SafeModeQueuePath))
                {
                    string[] lines = File.ReadAllLines(UninstallerUtil.SafeModeQueuePath, Encoding.UTF8);
                    foreach (string raw in lines)
                    {
                        int sep = raw.IndexOf('|');
                        if (sep <= 0) continue;
                        string type = raw.Substring(0, sep);
                        string val = raw.Substring(sep + 1).Trim();
                        if (string.IsNullOrEmpty(val)) continue;

                        try
                        {
                            if (type == "SVC")
                            {
                                int c;
                                UninstallerUtil.RunProcessCapture("sc.exe", "stop \"" + val + "\"", 4000, out c);
                                UninstallerUtil.RunProcessCapture("sc.exe", "delete \"" + val + "\"", 4000, out c);
                                CrapwareBuster.DeleteRegistryPath("HKLM\\SYSTEM\\CurrentControlSet\\Services\\" + val);
                                Logger.Log("[SafeMode] Đã xóa Service/Driver: " + val);
                            }
                            else if (type == "PATH")
                            {
                                CrapwareBuster.ForceTakeOwnershipAndGrantAcl(val);
                                if (File.Exists(val)) File.Delete(val);
                                else if (Directory.Exists(val)) Directory.Delete(val, true);
                                Logger.Log("[SafeMode] Đã xóa Path: " + val);
                            }
                            else if (type == "REG")
                            {
                                CrapwareBuster.DeleteRegistryPath(val);
                                Logger.Log("[SafeMode] Đã xóa Registry: " + val);
                            }
                        }
                        catch (Exception exItem)
                        {
                            Logger.Log("[SafeMode] Lỗi mục " + val + ": " + exItem.Message);
                        }
                    }

                    try { File.Delete(UninstallerUtil.SafeModeQueuePath); } catch { }
                }
            }
            catch { }
            finally
            {
                RestoreNormalBootFlag();
                Logger.Log("[SafeMode] Đã gỡ cờ safeboot, khởi động lại về Windows bình thường...");
                try
                {
                    Process.Start("shutdown.exe", "/r /t 4 /c \"Đã dọn sạch trong Safe Mode! Máy tính đang quay lại Windows bình thường.\"");
                }
                catch { }
            }
        }

        public static bool RestoreNormalBootFlag()
        {
            int c;
            UninstallerUtil.RunProcessCapture("bcdedit.exe", "/deletevalue {current} safeboot", 5000, out c);
            return c == 0;
        }

        public static bool IsWpbtBlocked()
        {
            try
            {
                object val = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager", "DisableWpbtExecution", 0);
                return val != null && Convert.ToInt32(val) == 1;
            }
            catch { return false; }
        }

        public static bool SetWpbtBlock(bool enable)
        {
            try
            {
                Registry.SetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager",
                    "DisableWpbtExecution", enable ? 1 : 0, RegistryValueKind.DWord);
                return true;
            }
            catch { return false; }
        }
    }

    public static class CrapwareBuster
    {
        private const int MOVEFILE_DELAY_UNTIL_REBOOT = 0x4;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool MoveFileEx(string lpExistingFileName, string lpNewFileName, int dwFlags);

        public static int KillProcessesRelatedToApp(InstalledAppEntry app, string[] extraKeywords)
        {
            int killed = 0;
            int myPid = Process.GetCurrentProcess().Id;
            var kws = BuildAppKeywords(app, extraKeywords);
            string locLower = (app != null && !string.IsNullOrEmpty(app.InstallLocation)) ? app.InstallLocation.ToLower().TrimEnd('\\') : "";

            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.Id == myPid || p.Id <= 4) continue;
                        string pname = p.ProcessName.ToLower();
                        if (pname == "explorer" || pname == "winlogon" || pname == "csrss" || pname == "lsass" || pname == "services" || pname == "svchost")
                            continue;

                        bool match = false;
                        string modPath = "";
                        try { modPath = p.MainModule.FileName.ToLower(); } catch { }

                        if (!string.IsNullOrEmpty(locLower) && locLower.Length > 5 && !string.IsNullOrEmpty(modPath) && modPath.StartsWith(locLower))
                            match = true;

                        if (!match)
                        {
                            foreach (string kw in kws)
                            {
                                if (kw.Length >= 4 && (pname.Contains(kw) || modPath.Contains(kw)))
                                {
                                    match = true;
                                    break;
                                }
                            }
                        }

                        if (match)
                        {
                            int c;
                            UninstallerUtil.RunProcessCapture("taskkill.exe", "/F /T /PID " + p.Id, 4000, out c);
                            try { if (!p.HasExited) p.Kill(); } catch { }
                            killed++;
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return killed;
        }

        public static List<RemnantItem> FindMatchingServicesAndTasks(InstalledAppEntry app, string[] extraKeywords)
        {
            var found = new List<RemnantItem>();
            var kws = BuildAppKeywords(app, extraKeywords);
            string locLower = (app != null && !string.IsNullOrEmpty(app.InstallLocation)) ? app.InstallLocation.ToLower().TrimEnd('\\') : "";

            // 1. Services & Kernel Drivers từ Registry (nhanh hơn WMI và quét được cả Safe Mode / Offline Hive)
            string svcSubKey = SafeModeWinPeHelper.IsOfflineHiveMounted()
                ? (SafeModeWinPeHelper.OFFLINE_SYS_NAME + @"\ControlSet001\Services")
                : @"SYSTEM\CurrentControlSet\Services";

            try
            {
                using (var svcRoot = Registry.LocalMachine.OpenSubKey(svcSubKey))
                {
                    if (svcRoot != null)
                    {
                        foreach (string svcName in svcRoot.GetSubKeyNames())
                        {
                            try
                            {
                                using (var sk = svcRoot.OpenSubKey(svcName))
                                {
                                    if (sk == null) continue;
                                    string imgPath = (sk.GetValue("ImagePath") ?? "").ToString().Trim();
                                    string dispName = (sk.GetValue("DisplayName") ?? "").ToString().Trim();
                                    int svcType = 16;
                                    try { svcType = Convert.ToInt32(sk.GetValue("Type") ?? 16); } catch { }
                                    bool isDriver = (svcType == 1 || svcType == 2);

                                    string combined = (svcName + " " + dispName + " " + imgPath).ToLower();
                                    if (combined.Contains("\\windows\\system32\\drivers\\") && !MatchesKeywords(svcName.ToLower() + " " + dispName.ToLower(), kws))
                                        continue;

                                    bool match = (!string.IsNullOrEmpty(locLower) && locLower.Length > 5 && imgPath.ToLower().Contains(locLower))
                                                 || MatchesKeywords(combined, kws);
                                    if (match)
                                    {
                                        found.Add(new RemnantItem
                                        {
                                            Kind = isDriver ? "Driver" : "Service",
                                            Path = svcName,
                                            Detail = (isDriver ? "[Kernel Driver .sys] " : "[Windows Service] ") + dispName + " -> " + imgPath,
                                            ConfidenceScore = (!string.IsNullOrEmpty(locLower) && imgPath.ToLower().Contains(locLower)) ? 98 : 85,
                                            ConfidenceLabel = UninstallerUtil.ConfidenceFromScore((!string.IsNullOrEmpty(locLower) && imgPath.ToLower().Contains(locLower)) ? 98 : 85),
                                            Checked = true,
                                            IsOfflineHive = SafeModeWinPeHelper.IsOfflineHiveMounted()
                                        });
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            // 2. Scheduled Tasks
            if (!SafeModeWinPeHelper.IsWinPeEnvironment())
            {
                try
                {
                    int c;
                    string csv = UninstallerUtil.RunProcessCapture("schtasks.exe", "/Query /FO CSV /V", 6000, out c);
                    string[] lines = csv.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    var seenTasks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 1; i < lines.Length; i++)
                    {
                        string l = lines[i];
                        string lower = l.ToLower();
                        if (lower.Contains("\\microsoft\\windows\\")) continue;

                        bool match = (!string.IsNullOrEmpty(locLower) && locLower.Length > 5 && lower.Contains(locLower))
                                     || MatchesKeywords(lower, kws);
                        if (!match) continue;

                        int firstComma = l.IndexOf("\",");
                        if (firstComma > 2)
                        {
                            string[] cols = l.Split(',');
                            if (cols.Length >= 9)
                            {
                                string tn = cols[1].Trim('"');
                                if (!string.IsNullOrEmpty(tn) && tn.StartsWith("\\") && seenTasks.Add(tn))
                                {
                                    found.Add(new RemnantItem
                                    {
                                        Kind = "ScheduledTask",
                                        Path = tn,
                                        Detail = "Tác vụ lập lịch tự chạy: " + tn,
                                        ConfidenceScore = 90,
                                        ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(90),
                                        Checked = true
                                    });
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            return found;
        }

        public static bool StopAndRemoveServiceOrDriver(string serviceName, bool isOffline)
        {
            if (string.IsNullOrEmpty(serviceName)) return false;
            try
            {
                if (!isOffline)
                {
                    int c;
                    UninstallerUtil.RunProcessCapture("sc.exe", "stop \"" + serviceName + "\"", 5000, out c);
                    try
                    {
                        using (var sc = new ServiceController(serviceName))
                        {
                            if (sc.Status != ServiceControllerStatus.Stopped)
                                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(3));
                        }
                    }
                    catch { }
                    UninstallerUtil.RunProcessCapture("sc.exe", "delete \"" + serviceName + "\"", 5000, out c);
                    DeleteRegistryPath("HKLM\\SYSTEM\\CurrentControlSet\\Services\\" + serviceName);
                    return true;
                }
                else
                {
                    return DeleteRegistryPath("HKLM\\" + SafeModeWinPeHelper.OFFLINE_SYS_NAME + "\\ControlSet001\\Services\\" + serviceName);
                }
            }
            catch { return false; }
        }

        public static bool DeleteScheduledTask(string taskName)
        {
            int c;
            UninstallerUtil.RunProcessCapture("schtasks.exe", "/Delete /TN \"" + taskName + "\" /F", 5000, out c);
            return c == 0;
        }

        public static void ForceTakeOwnershipAndGrantAcl(string targetPath)
        {
            if (string.IsNullOrEmpty(targetPath)) return;
            try
            {
                int c;
                if (Directory.Exists(targetPath))
                {
                    UninstallerUtil.RunProcessCapture("takeown.exe", "/F \"" + targetPath + "\" /R /D Y", 8000, out c);
                    UninstallerUtil.RunProcessCapture("icacls.exe", "\"" + targetPath + "\" /grant *S-1-5-32-544:F /T /C /Q", 8000, out c);
                    ClearReadOnlyAttributesRecursive(targetPath);
                }
                else if (File.Exists(targetPath))
                {
                    UninstallerUtil.RunProcessCapture("takeown.exe", "/F \"" + targetPath + "\"", 5000, out c);
                    UninstallerUtil.RunProcessCapture("icacls.exe", "\"" + targetPath + "\" /grant *S-1-5-32-544:F /C /Q", 5000, out c);
                    try { File.SetAttributes(targetPath, FileAttributes.Normal); } catch { }
                }
            }
            catch { }
        }

        private static void ClearReadOnlyAttributesRecursive(string dir)
        {
            try
            {
                File.SetAttributes(dir, FileAttributes.Normal);
                foreach (string f in Directory.GetFiles(dir))
                {
                    try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                }
                foreach (string d in Directory.GetDirectories(dir))
                {
                    ClearReadOnlyAttributesRecursive(d);
                }
            }
            catch { }
        }

        public static bool ScheduleDeleteOnReboot(string path)
        {
            try { return MoveFileEx(path, null, MOVEFILE_DELAY_UNTIL_REBOOT); }
            catch { return false; }
        }

        public static bool DeleteRegistryPath(string fullRegPath)
        {
            if (string.IsNullOrEmpty(fullRegPath)) return false;
            try
            {
                RegistryKey root;
                string subPath;
                if (!SplitRegistryPath(fullRegPath, out root, out subPath)) return false;
                using (root)
                {
                    int lastSlash = subPath.LastIndexOf('\\');
                    if (lastSlash <= 0) return false;
                    string parentPath = subPath.Substring(0, lastSlash);
                    string keyName = subPath.Substring(lastSlash + 1);
                    using (var parent = root.OpenSubKey(parentPath, true))
                    {
                        if (parent == null) return false;
                        parent.DeleteSubKeyTree(keyName, false);
                        return true;
                    }
                }
            }
            catch { return false; }
        }

        public static bool SplitRegistryPath(string fullPath, out RegistryKey rootKey, out string subPath)
        {
            rootKey = null;
            subPath = "";
            if (string.IsNullOrEmpty(fullPath)) return false;
            int idx = fullPath.IndexOf('\\');
            if (idx <= 0) return false;
            string hive = fullPath.Substring(0, idx).ToUpper();
            subPath = fullPath.Substring(idx + 1);

            if (hive == "HKLM" || hive == "HKEY_LOCAL_MACHINE")
                rootKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
            else if (hive == "HKCU" || hive == "HKEY_CURRENT_USER")
                rootKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
            else if (hive == "HKCR" || hive == "HKEY_CLASSES_ROOT")
                rootKey = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Default);
            else if (hive == "HKU" || hive == "HKEY_USERS")
                rootKey = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Default);

            return rootKey != null;
        }

        public static List<string> BuildAppKeywords(InstalledAppEntry app, string[] extraKeywords)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (app != null)
            {
                AddCleanTokens(set, app.Name);
                if (!string.IsNullOrEmpty(app.Publisher) && !app.Publisher.ToLower().Contains("portable") && !app.Publisher.ToLower().Contains("microsoft"))
                    AddCleanTokens(set, app.Publisher);
                if (!string.IsNullOrEmpty(app.InstallLocation))
                {
                    string folder = Path.GetFileName(app.InstallLocation.TrimEnd('\\'));
                    if (!string.IsNullOrEmpty(folder) && folder.Length >= 4) set.Add(folder.ToLower());
                }
                if (!string.IsNullOrEmpty(app.ExecutablePath))
                {
                    string exeBase = Path.GetFileNameWithoutExtension(app.ExecutablePath);
                    if (!string.IsNullOrEmpty(exeBase) && exeBase.Length >= 4) set.Add(exeBase.ToLower());
                }
            }
            if (extraKeywords != null)
            {
                foreach (string k in extraKeywords)
                {
                    if (!string.IsNullOrEmpty(k) && k.Trim().Length >= 4) set.Add(k.Trim().ToLower());
                }
            }
            return set.ToList();
        }

        private static void AddCleanTokens(HashSet<string> set, string input)
        {
            if (string.IsNullOrEmpty(input)) return;
            string[] parts = input.Split(new char[] { ' ', '-', '_', '(', ')', '.', '/', ',' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string raw in parts)
            {
                string w = raw.Trim().ToLower();
                if (w.Length < 4) continue;
                if (w == "windows" || w == "microsoft" || w == "software" || w == "program" || w == "edition" || w == "version" || w == "setup" || w == "client" || w == "player" || w == "steam" || w == "inc." || w == "corp")
                    continue;
                set.Add(w);
            }
        }

        private static bool MatchesKeywords(string textLower, List<string> kws)
        {
            foreach (string kw in kws)
            {
                if (textLower.Contains(kw)) return true;
            }
            return false;
        }
    }

    public static class HijackAndPersistenceCleaner
    {
        public static List<RemnantItem> ScanHijacksAndPersistence()
        {
            var list = new List<RemnantItem>();

            // 1. Shortcut (.lnk) Hijacks (Desktop, Taskbar Pinned, Start Menu)
            ScanShortcutHijacks(list);

            // 2. Browser Forced Extensions & Policy Hijacks
            ScanBrowserPolicies(list);

            // 3. Hosts File & Hidden Proxy Hijacks
            ScanHostsAndProxy(list);

            // 4. WMI Event Subscription Persistence
            ScanWmiSubscriptions(list);

            // 5. Windows Defender Tamper Policies
            ScanDefenderTamper(list);

            return list;
        }

        private static void ScanShortcutHijacks(List<RemnantItem> list)
        {
            var dirs = new List<string>();
            dirs.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            dirs.Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"));
            dirs.Add(Environment.GetFolderPath(Environment.SpecialFolder.Programs));

            object wsh = null;
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return;
                wsh = Activator.CreateInstance(t);

                foreach (string d in dirs)
                {
                    if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) continue;
                    string[] lnks = Directory.GetFiles(d, "*.lnk", SearchOption.AllDirectories);
                    foreach (string lnk in lnks)
                    {
                        try
                        {
                            dynamic sc = ((dynamic)wsh).CreateShortcut(lnk);
                            string target = ((string)sc.TargetPath ?? "").ToLower();
                            string args = ((string)sc.Arguments ?? "").Trim();
                            string argsLower = args.ToLower();

                            bool isBrowser = target.EndsWith("chrome.exe") || target.EndsWith("msedge.exe") ||
                                             target.EndsWith("browser.exe") || target.EndsWith("firefox.exe") || target.EndsWith("brave.exe");

                            if (isBrowser && (argsLower.Contains("http://") || argsLower.Contains("https://") ||
                                argsLower.Contains("--load-extension") || argsLower.Contains("--homepage")))
                            {
                                list.Add(new RemnantItem
                                {
                                    Kind = "ShortcutHijack",
                                    Path = lnk,
                                    Detail = "Shortcut trình duyệt bị chèn tham số lạ: " + args,
                                    ConfidenceScore = 96,
                                    ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(96),
                                    Checked = true
                                });
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        private static void ScanBrowserPolicies(List<RemnantItem> list)
        {
            string[] policyPaths = new string[]
            {
                @"SOFTWARE\Policies\Google\Chrome\ExtensionInstallForcelist",
                @"SOFTWARE\Policies\Microsoft\Edge\ExtensionInstallForcelist",
                @"SOFTWARE\Policies\BraveSoftware\Brave\ExtensionInstallForcelist",
                @"SOFTWARE\Policies\CocCoc\Browser\ExtensionInstallForcelist"
            };

            foreach (string pp in policyPaths)
            {
                InspectPolicyKey(RegistryHive.LocalMachine, "HKLM", pp, list);
                InspectPolicyKey(RegistryHive.CurrentUser, "HKCU", pp, list);
            }

            string[] hpPaths = new string[]
            {
                @"SOFTWARE\Policies\Google\Chrome",
                @"SOFTWARE\Policies\Microsoft\Edge"
            };
            foreach (string hp in hpPaths)
            {
                foreach (var hivePair in new[] { Tuple.Create(RegistryHive.LocalMachine, "HKLM"), Tuple.Create(RegistryHive.CurrentUser, "HKCU") })
                {
                    try
                    {
                        using (var baseK = RegistryKey.OpenBaseKey(hivePair.Item1, RegistryView.Default))
                        using (var k = baseK.OpenSubKey(hp))
                        {
                            if (k == null) continue;
                            foreach (string valName in new[] { "HomepageLocation", "NewTabPageLocation", "DefaultSearchProviderSearchURL" })
                            {
                                object v = k.GetValue(valName);
                                if (v != null && !string.IsNullOrEmpty(v.ToString()))
                                {
                                    list.Add(new RemnantItem
                                    {
                                        Kind = "BrowserPolicy",
                                        Path = hivePair.Item2 + "\\" + hp + "|" + valName,
                                        Detail = "Policy ép trang chủ/tìm kiếm: " + valName + " = " + v.ToString(),
                                        ConfidenceScore = 88,
                                        ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(88),
                                        Checked = true
                                    });
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
        }

        private static void InspectPolicyKey(RegistryHive hive, string hiveShort, string subPath, List<RemnantItem> list)
        {
            try
            {
                using (var baseK = RegistryKey.OpenBaseKey(hive, RegistryView.Default))
                using (var k = baseK.OpenSubKey(subPath))
                {
                    if (k == null) return;
                    if (k.GetValueNames().Length > 0)
                    {
                        list.Add(new RemnantItem
                        {
                            Kind = "BrowserPolicy",
                            Path = hiveShort + "\\" + subPath,
                            Detail = string.Format("Khóa ExtensionInstallForcelist ({0} extension bị ép cài)", k.GetValueNames().Length),
                            ConfidenceScore = 95,
                            ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(95),
                            Checked = true
                        });
                    }
                }
            }
            catch { }
        }

        private static void ScanHostsAndProxy(List<RemnantItem> list)
        {
            try
            {
                string hostsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts");
                if (File.Exists(hostsPath))
                {
                    int customEntries = 0;
                    foreach (string line in File.ReadAllLines(hostsPath))
                    {
                        string t = line.Trim();
                        if (string.IsNullOrEmpty(t) || t.StartsWith("#")) continue;
                        if (t.Contains("localhost")) continue;
                        customEntries++;
                    }
                    if (customEntries >= 8)
                    {
                        list.Add(new RemnantItem
                        {
                            Kind = "HostsProxy",
                            Path = hostsPath,
                            Detail = string.Format("File hosts chứa {0} dòng điều hướng/chặn domain (thường do Crack/PUP thêm)", customEntries),
                            ConfidenceScore = 60,
                            ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(60),
                            Checked = false
                        });
                    }
                }
            }
            catch { }

            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings"))
                {
                    if (k != null)
                    {
                        int pe = Convert.ToInt32(k.GetValue("ProxyEnable") ?? 0);
                        string ps = (k.GetValue("ProxyServer") ?? "").ToString();
                        string ac = (k.GetValue("AutoConfigURL") ?? "").ToString();
                        if (pe == 1 && !string.IsNullOrEmpty(ps))
                        {
                            list.Add(new RemnantItem
                            {
                                Kind = "HostsProxy",
                                Path = "PROXY_WININET|" + ps,
                                Detail = "Hệ thống đang bật Proxy ẩn: " + ps,
                                ConfidenceScore = 72,
                                ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(72),
                                Checked = false
                            });
                        }
                        if (!string.IsNullOrEmpty(ac))
                        {
                            list.Add(new RemnantItem
                            {
                                Kind = "HostsProxy",
                                Path = "PROXY_PAC|" + ac,
                                Detail = "Phát hiện PAC AutoConfigURL: " + ac,
                                ConfidenceScore = 75,
                                ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(75),
                                Checked = false
                            });
                        }
                    }
                }
            }
            catch { }
        }

        private static void ScanWmiSubscriptions(List<RemnantItem> list)
        {
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\subscription", "SELECT Name, CommandLineTemplate FROM CommandLineEventConsumer"))
                {
                    foreach (ManagementObject o in s.Get())
                    {
                        string name = (o["Name"] ?? "").ToString();
                        string cmd = (o["CommandLineTemplate"] ?? "").ToString();
                        if (string.Equals(name, "SCM Event Log Consumer", StringComparison.OrdinalIgnoreCase)) continue;
                        list.Add(new RemnantItem
                        {
                            Kind = "WmiPersistence",
                            Path = "WMI_CONSUMER|" + name,
                            Detail = "WMI AutoRun ẩn: " + name + " -> " + cmd,
                            ConfidenceScore = 92,
                            ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(92),
                            Checked = true
                        });
                    }
                }
            }
            catch { }
        }

        private static void ScanDefenderTamper(List<RemnantItem> list)
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows Defender"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("DisableAntiSpyware");
                        if (v != null && v.ToString() == "1")
                        {
                            list.Add(new RemnantItem
                            {
                                Kind = "BrowserPolicy",
                                Path = @"HKLM\SOFTWARE\Policies\Microsoft\Windows Defender|DisableAntiSpyware",
                                Detail = "Policy DisableAntiSpyware=1 đang tắt Windows Defender (thường do Crack/PUP đặt)",
                                ConfidenceScore = 94,
                                ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(94),
                                Checked = true
                            });
                        }
                    }
                }
            }
            catch { }
        }

        public static bool CleanHijackItem(RemnantItem item)
        {
            if (item == null) return false;
            try
            {
                if (item.Kind == "ShortcutHijack" && File.Exists(item.Path))
                {
                    Type t = Type.GetTypeFromProgID("WScript.Shell");
                    dynamic wsh = Activator.CreateInstance(t);
                    dynamic sc = wsh.CreateShortcut(item.Path);
                    sc.Arguments = "";
                    sc.Save();
                    return true;
                }
                else if (item.Kind == "BrowserPolicy")
                {
                    if (item.Path.Contains("|"))
                    {
                        string[] parts = item.Path.Split('|');
                        RegistryKey root;
                        string sub;
                        if (CrapwareBuster.SplitRegistryPath(parts[0], out root, out sub))
                        {
                            using (root)
                            using (var k = root.OpenSubKey(sub, true))
                            {
                                if (k != null) k.DeleteValue(parts[1], false);
                                return true;
                            }
                        }
                    }
                    else
                    {
                        return CrapwareBuster.DeleteRegistryPath(item.Path);
                    }
                }
                else if (item.Kind == "HostsProxy")
                {
                    if (item.Path.StartsWith("PROXY_WININET|"))
                    {
                        Registry.SetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Internet Settings", "ProxyEnable", 0);
                        return true;
                    }
                    else if (item.Path.StartsWith("PROXY_PAC|"))
                    {
                        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", true))
                        {
                            if (k != null) k.DeleteValue("AutoConfigURL", false);
                        }
                        return true;
                    }
                    else if (File.Exists(item.Path))
                    {
                        File.Copy(item.Path, item.Path + ".bak_" + DateTime.Now.ToString("yyyyMMddHHmmss"), true);
                        File.WriteAllText(item.Path, "127.0.0.1 localhost\r\n::1 localhost\r\n", Encoding.ASCII);
                        return true;
                    }
                }
                else if (item.Kind == "WmiPersistence" && item.Path.StartsWith("WMI_CONSUMER|"))
                {
                    string cName = item.Path.Substring("WMI_CONSUMER|".Length);
                    using (var s = new ManagementObjectSearcher(@"root\subscription", "SELECT * FROM CommandLineEventConsumer WHERE Name='" + cName.Replace("'", "''") + "'"))
                    {
                        foreach (ManagementObject o in s.Get()) o.Delete();
                    }
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static string RunPostUninstallIntegrityCheck()
        {
            var sb = new StringBuilder();
            bool issues = false;
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows Defender"))
                {
                    if (k != null && (k.GetValue("DisableAntiSpyware") ?? "0").ToString() == "1")
                    {
                        issues = true;
                        sb.Append("Cảnh báo: DisableAntiSpyware=1; ");
                    }
                }
                using (var sc = new ServiceController("WinDefend"))
                {
                    if (sc.Status != ServiceControllerStatus.Running)
                        sb.Append("WinDefend=" + sc.Status + "; ");
                }
            }
            catch { }

            if (!issues && sb.Length == 0) return "Đạt chuẩn: Defender & Dịch vụ bảo mật bình thường";
            return sb.ToString().Trim();
        }
    }
}
