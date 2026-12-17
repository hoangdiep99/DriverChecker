using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;

namespace DriverChecker
{
    public class InstalledAppEntry
    {
        public string Id;
        public string Name;
        public string Publisher;
        public string Version;
        public string SourceType;        // Win32, Store/AppX, Steam, Scoop, Portable, Registry Ghost, WinPE Offline
        public string InstallLocation;
        public string UninstallString;
        public string QuietUninstallString;
        public string RegistryKeyPath;
        public string PackageFullName;
        public string ExecutablePath;
        public long EstimatedSizeKB;
        public string InstallDate;
        public int RiskScore;            // 0-100
        public string RiskLevel;         // An toàn, Nghi ngờ PUP, Nguy hiểm / Crack
        public string RiskReason;
        public bool HasUninstallTemplate;
        public string MatchedTemplateName;
        public bool IsOfflineHive;
        public bool IsMainboardBloatware;
        public string MainboardVendor;

        public InstalledAppEntry()
        {
            Id = Guid.NewGuid().ToString("N");
            Name = "";
            Publisher = "";
            Version = "";
            SourceType = "Win32";
            InstallLocation = "";
            UninstallString = "";
            QuietUninstallString = "";
            RegistryKeyPath = "";
            PackageFullName = "";
            ExecutablePath = "";
            EstimatedSizeKB = 0;
            InstallDate = "";
            RiskScore = 0;
            RiskLevel = "An toàn";
            RiskReason = "";
            HasUninstallTemplate = false;
            MatchedTemplateName = "";
            IsOfflineHive = false;
            IsMainboardBloatware = false;
            MainboardVendor = "";
        }
    }

    public class RemnantItem
    {
        public string Kind;              // File, Folder, RegistryKey, RegistryValue, Service, Driver, ScheduledTask, ShortcutHijack, BrowserPolicy, WmiPersistence, HostsProxy
        public string Path;
        public string Detail;
        public int ConfidenceScore;      // 0-100
        public string ConfidenceLabel;   // Cao (90%+), Trung bình (60-89%), Thấp (<60%)
        public long SizeBytes;
        public bool IsLocked;
        public string LockingProcesses;
        public bool Checked;
        public bool IsOfflineHive;

        public RemnantItem()
        {
            Kind = "File";
            Path = "";
            Detail = "";
            ConfidenceScore = 70;
            ConfidenceLabel = "Trung bình";
            SizeBytes = 0;
            IsLocked = false;
            LockingProcesses = "";
            Checked = false;
            IsOfflineHive = false;
        }
    }

    public class QuarantineEntryRecord
    {
        public string Kind;          // File, Folder, RegistryKey, RegistryValue, Service
        public string OriginalPath;
        public string BackupRelPath;
        public long SizeBytes;
        public string Detail;

        public QuarantineEntryRecord()
        {
            Kind = "";
            OriginalPath = "";
            BackupRelPath = "";
            SizeBytes = 0;
            Detail = "";
        }
    }

    public class QuarantineBatch
    {
        public string BatchId;
        public string AppName;
        public string Timestamp;
        public string Reason;
        public string QuarantineFolder;
        public long TotalSizeBytes;
        public List<QuarantineEntryRecord> Items;

        public QuarantineBatch()
        {
            BatchId = "";
            AppName = "";
            Timestamp = "";
            Reason = "";
            QuarantineFolder = "";
            TotalSizeBytes = 0;
            Items = new List<QuarantineEntryRecord>();
        }
    }

    public class UninstallTemplate
    {
        public string TemplateId;
        public string AppNamePattern;
        public string PublisherPattern;
        public string Source;        // Built-in / Monitor
        public string CreatedAt;
        public List<string> FolderPatterns;
        public List<string> RegistryKeys;
        public List<string> ServiceNames;
        public List<string> TaskPatterns;
        public List<string> ProcessNames;

        public UninstallTemplate()
        {
            TemplateId = Guid.NewGuid().ToString("N").Substring(0, 10);
            AppNamePattern = "";
            PublisherPattern = "";
            Source = "Monitor";
            CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            FolderPatterns = new List<string>();
            RegistryKeys = new List<string>();
            ServiceNames = new List<string>();
            TaskPatterns = new List<string>();
            ProcessNames = new List<string>();
        }
    }

    public class ShieldRule
    {
        public string RuleId;
        public string ExeName;
        public string TargetPath;
        public string Description;
        public string CreatedAt;
        public bool Enabled;
        public bool LayerIfeo;
        public bool LayerSrp;
        public bool LayerNtfs;
        public bool LayerWatchdog;
        public string SrpGuid;
        public int BlockedHits;

        public ShieldRule()
        {
            RuleId = Guid.NewGuid().ToString("N").Substring(0, 8);
            ExeName = "";
            TargetPath = "";
            Description = "";
            CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            Enabled = true;
            LayerIfeo = true;
            LayerSrp = true;
            LayerNtfs = true;
            LayerWatchdog = true;
            SrpGuid = "{" + Guid.NewGuid().ToString("D").ToUpper() + "}";
            BlockedHits = 0;
        }
    }

    public class UninstallSessionSummary
    {
        public string TargetAppName;
        public string ModeUsed;
        public DateTime StartedAt;
        public DateTime FinishedAt;
        public int ProcessesKilled;
        public int ServicesRemoved;
        public int TasksRemoved;
        public int RemnantsQuarantined;
        public int RemnantsDeleted;
        public int HijacksCleaned;
        public long BytesFreed;
        public bool ScheduledForRebootOrSafeMode;
        public string PostCheckStatus;
        public List<string> Notes;

        public UninstallSessionSummary()
        {
            TargetAppName = "";
            ModeUsed = "";
            StartedAt = DateTime.Now;
            FinishedAt = DateTime.Now;
            PostCheckStatus = "Chưa chạy";
            Notes = new List<string>();
        }
    }

    public static class UninstallerUtil
    {
        public static string DataRoot
        {
            get
            {
                string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                if (string.IsNullOrEmpty(pd)) pd = AppDomain.CurrentDomain.BaseDirectory;
                string root = Path.Combine(pd, "DriverChecker");
                try { if (!Directory.Exists(root)) Directory.CreateDirectory(root); } catch { }
                return root;
            }
        }

        public static string QuarantineRoot
        {
            get
            {
                string dir = Path.Combine(DataRoot, "Quarantine");
                try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch { }
                return dir;
            }
        }

        public static string TemplatesRoot
        {
            get
            {
                string dir = Path.Combine(DataRoot, "Templates");
                try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch { }
                return dir;
            }
        }

        public static string ShieldFilePath
        {
            get { return Path.Combine(DataRoot, "shield_rules.dat"); }
        }

        public static string SafeModeQueuePath
        {
            get { return Path.Combine(DataRoot, "safemode_queue.dat"); }
        }

        public static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal p = new WindowsPrincipal(id);
                    return p.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes >= 1073741824L) return string.Format("{0:F2} GB", bytes / 1073741824.0);
            if (bytes >= 1048576L) return string.Format("{0:F1} MB", bytes / 1048576.0);
            if (bytes >= 1024L) return string.Format("{0:F1} KB", bytes / 1024.0);
            return bytes + " B";
        }

        public static string SanitizeName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "item";
            var sb = new StringBuilder();
            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                bool bad = false;
                for (int j = 0; j < invalid.Length; j++)
                {
                    if (ch == invalid[j]) { bad = true; break; }
                }
                sb.Append(bad ? '_' : ch);
            }
            string res = sb.ToString().Trim();
            if (res.Length > 64) res = res.Substring(0, 64);
            return string.IsNullOrEmpty(res) ? "item" : res;
        }

        public static string RunProcessCapture(string fileName, string arguments, int timeoutMs, out int exitCode)
        {
            exitCode = -1;
            try
            {
                var psi = new ProcessStartInfo(fileName, arguments);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                using (var p = Process.Start(psi))
                {
                    string outTxt = p.StandardOutput.ReadToEnd();
                    string errTxt = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        return outTxt + "\n" + errTxt;
                    }
                    exitCode = p.ExitCode;
                    return string.IsNullOrEmpty(errTxt) ? outTxt : (outTxt + "\n" + errTxt);
                }
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        public static long GetDirectorySizeSafe(string dirPath, int maxFiles)
        {
            long total = 0;
            int count = 0;
            try
            {
                if (!Directory.Exists(dirPath)) return 0;
                var stack = new Stack<string>();
                stack.Push(dirPath);
                while (stack.Count > 0 && count < maxFiles)
                {
                    string cur = stack.Pop();
                    try
                    {
                        foreach (string f in Directory.GetFiles(cur))
                        {
                            try { total += new FileInfo(f).Length; } catch { }
                            count++;
                            if (count >= maxFiles) break;
                        }
                        foreach (string d in Directory.GetDirectories(cur))
                        {
                            FileAttributes attr = File.GetAttributes(d);
                            if ((attr & FileAttributes.ReparsePoint) == 0) stack.Push(d);
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return total;
        }

        public static string ConfidenceFromScore(int score)
        {
            if (score >= 85) return "Cao (" + score + "%)";
            if (score >= 55) return "Trung bình (" + score + "%)";
            return "Thấp (" + score + "%)";
        }
    }
}
