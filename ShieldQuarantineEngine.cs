using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace DriverChecker
{
    public static class QuarantineManager
    {
        public static QuarantineBatch QuarantineItems(
            string appName,
            string reason,
            List<RemnantItem> items,
            bool permanentDelete,
            out int successCount,
            out int failedCount,
            out long freedBytes,
            out List<RemnantItem> lockedOrStubborn)
        {
            successCount = 0;
            failedCount = 0;
            freedBytes = 0;
            lockedOrStubborn = new List<RemnantItem>();

            string batchId = DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + UninstallerUtil.SanitizeName(appName);
            string batchDir = Path.Combine(UninstallerUtil.QuarantineRoot, batchId);
            string filesDir = Path.Combine(batchDir, "files");

            var batch = new QuarantineBatch
            {
                BatchId = batchId,
                AppName = appName,
                Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                Reason = reason,
                QuarantineFolder = batchDir
            };

            if (!permanentDelete)
            {
                Directory.CreateDirectory(batchDir);
                Directory.CreateDirectory(filesDir);
            }

            int idx = 0;
            foreach (var item in items)
            {
                if (!item.Checked) continue;
                idx++;
                bool ok = false;

                try
                {
                    if (item.Kind == "Service" || item.Kind == "Driver")
                    {
                        if (!permanentDelete && !item.IsOfflineHive)
                        {
                            string regOut = Path.Combine(batchDir, "svc_" + idx + ".reg");
                            int c;
                            UninstallerUtil.RunProcessCapture("reg.exe", "export \"HKLM\\SYSTEM\\CurrentControlSet\\Services\\" + item.Path + "\" \"" + regOut + "\" /y", 5000, out c);
                            if (File.Exists(regOut))
                            {
                                batch.Items.Add(new QuarantineEntryRecord
                                {
                                    Kind = "RegistryKey",
                                    OriginalPath = "HKLM\\SYSTEM\\CurrentControlSet\\Services\\" + item.Path,
                                    BackupRelPath = "svc_" + idx + ".reg",
                                    Detail = item.Detail
                                });
                            }
                        }
                        ok = CrapwareBuster.StopAndRemoveServiceOrDriver(item.Path, item.IsOfflineHive);
                    }
                    else if (item.Kind == "ScheduledTask")
                    {
                        ok = CrapwareBuster.DeleteScheduledTask(item.Path);
                    }
                    else if (item.Kind == "ShortcutHijack" || item.Kind == "BrowserPolicy" || item.Kind == "HostsProxy" || item.Kind == "WmiPersistence")
                    {
                        ok = HijackAndPersistenceCleaner.CleanHijackItem(item);
                    }
                    else if (item.Kind == "RegistryKey")
                    {
                        if (!permanentDelete)
                        {
                            string regOut = Path.Combine(batchDir, "reg_" + idx + ".reg");
                            int c;
                            UninstallerUtil.RunProcessCapture("reg.exe", "export \"" + item.Path + "\" \"" + regOut + "\" /y", 5000, out c);
                            if (File.Exists(regOut))
                            {
                                batch.Items.Add(new QuarantineEntryRecord
                                {
                                    Kind = "RegistryKey",
                                    OriginalPath = item.Path,
                                    BackupRelPath = "reg_" + idx + ".reg",
                                    Detail = item.Detail
                                });
                            }
                        }
                        ok = CrapwareBuster.DeleteRegistryPath(item.Path);
                    }
                    else if (item.Kind == "RegistryValue")
                    {
                        int sep = item.Path.IndexOf('|');
                        if (sep > 0)
                        {
                            string keyPath = item.Path.Substring(0, sep);
                            string valName = item.Path.Substring(sep + 1);
                            if (!permanentDelete)
                            {
                                string regOut = Path.Combine(batchDir, "regv_" + idx + ".reg");
                                int c;
                                UninstallerUtil.RunProcessCapture("reg.exe", "export \"" + keyPath + "\" \"" + regOut + "\" /y", 5000, out c);
                                if (File.Exists(regOut))
                                {
                                    batch.Items.Add(new QuarantineEntryRecord
                                    {
                                        Kind = "RegistryKey",
                                        OriginalPath = keyPath,
                                        BackupRelPath = "regv_" + idx + ".reg",
                                        Detail = item.Detail
                                    });
                                }
                            }
                            RegistryKey root;
                            string sub;
                            if (CrapwareBuster.SplitRegistryPath(keyPath, out root, out sub))
                            {
                                using (root)
                                using (var k = root.OpenSubKey(sub, true))
                                {
                                    if (k != null) { k.DeleteValue(valName, false); ok = true; }
                                }
                            }
                        }
                    }
                    else if (item.Kind == "File" || item.Kind == "Folder")
                    {
                        bool exists = (item.Kind == "Folder") ? Directory.Exists(item.Path) : File.Exists(item.Path);
                        if (!exists)
                        {
                            ok = true;
                        }
                        else
                        {
                            long sz = item.SizeBytes > 0 ? item.SizeBytes : (item.Kind == "Folder" ? UninstallerUtil.GetDirectorySizeSafe(item.Path, 500) : new FileInfo(item.Path).Length);
                            if (permanentDelete)
                            {
                                ok = TryForceDeleteFs(item.Path, item.Kind == "Folder");
                            }
                            else
                            {
                                string rel = Path.Combine("files", idx + "_" + UninstallerUtil.SanitizeName(Path.GetFileName(item.Path.TrimEnd('\\'))));
                                string dest = Path.Combine(batchDir, rel);
                                ok = TryMoveToQuarantineFs(item.Path, dest, item.Kind == "Folder");
                                if (ok)
                                {
                                    batch.Items.Add(new QuarantineEntryRecord
                                    {
                                        Kind = item.Kind,
                                        OriginalPath = item.Path,
                                        BackupRelPath = rel,
                                        SizeBytes = sz,
                                        Detail = item.Detail
                                    });
                                    batch.TotalSizeBytes += sz;
                                }
                            }
                            if (ok) freedBytes += sz;
                        }
                    }
                }
                catch { ok = false; }

                if (ok)
                {
                    successCount++;
                }
                else
                {
                    failedCount++;
                    lockedOrStubborn.Add(item);
                }
            }

            if (!permanentDelete)
            {
                if (batch.Items.Count > 0) SaveBatchManifest(batch);
                else
                {
                    try { if (Directory.Exists(batchDir)) Directory.Delete(batchDir, true); } catch { }
                }
            }

            return batch;
        }

        private static bool TryForceDeleteFs(string path, bool isDir)
        {
            try
            {
                if (isDir) Directory.Delete(path, true);
                else File.Delete(path);
                return true;
            }
            catch
            {
                try
                {
                    CrapwareBuster.ForceTakeOwnershipAndGrantAcl(path);
                    if (isDir) Directory.Delete(path, true);
                    else File.Delete(path);
                    return true;
                }
                catch { return false; }
            }
        }

        private static bool TryMoveToQuarantineFs(string srcPath, string destPath, bool isDir)
        {
            try
            {
                if (TryMoveFsCore(srcPath, destPath, isDir)) return true;
                CrapwareBuster.ForceTakeOwnershipAndGrantAcl(srcPath);
                return TryMoveFsCore(srcPath, destPath, isDir);
            }
            catch { return false; }
        }

        private static bool TryMoveFsCore(string srcPath, string destPath, bool isDir)
        {
            string sRoot = Path.GetPathRoot(srcPath) ?? "";
            string dRoot = Path.GetPathRoot(destPath) ?? "";
            if (string.Equals(sRoot, dRoot, StringComparison.OrdinalIgnoreCase))
            {
                if (isDir) Directory.Move(srcPath, destPath);
                else File.Move(srcPath, destPath);
                return true;
            }
            else
            {
                if (isDir)
                {
                    CopyDirRecursive(srcPath, destPath);
                    Directory.Delete(srcPath, true);
                }
                else
                {
                    File.Copy(srcPath, destPath, true);
                    File.Delete(srcPath);
                }
                return true;
            }
        }

        private static void CopyDirRecursive(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src))
            {
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            }
            foreach (string d in Directory.GetDirectories(src))
            {
                CopyDirRecursive(d, Path.Combine(dst, Path.GetFileName(d)));
            }
        }

        private static void SaveBatchManifest(QuarantineBatch batch)
        {
            string mPath = Path.Combine(batch.QuarantineFolder, "manifest.dat");
            var lines = new List<string>();
            lines.Add("BATCH|" + batch.BatchId + "|" + batch.Timestamp + "|" + batch.AppName.Replace("|", "/") + "|" + batch.Reason.Replace("|", "/") + "|" + batch.TotalSizeBytes);
            foreach (var it in batch.Items)
            {
                lines.Add(string.Format("ITEM|{0}|{1}|{2}|{3}|{4}",
                    it.Kind,
                    it.OriginalPath.Replace("|", ""),
                    it.BackupRelPath.Replace("|", ""),
                    it.SizeBytes,
                    (it.Detail ?? "").Replace("|", "/")));
            }
            File.WriteAllLines(mPath, lines.ToArray(), Encoding.UTF8);
        }

        public static List<QuarantineBatch> LoadAllBatches()
        {
            var list = new List<QuarantineBatch>();
            try
            {
                foreach (string dir in Directory.GetDirectories(UninstallerUtil.QuarantineRoot))
                {
                    string mPath = Path.Combine(dir, "manifest.dat");
                    if (!File.Exists(mPath)) continue;
                    try
                    {
                        var b = new QuarantineBatch();
                        b.QuarantineFolder = dir;
                        foreach (string raw in File.ReadAllLines(mPath, Encoding.UTF8))
                        {
                            string[] cols = raw.Split('|');
                            if (cols.Length >= 6 && cols[0] == "BATCH")
                            {
                                b.BatchId = cols[1];
                                b.Timestamp = cols[2];
                                b.AppName = cols[3];
                                b.Reason = cols[4];
                                long sz;
                                if (long.TryParse(cols[5], out sz)) b.TotalSizeBytes = sz;
                            }
                            else if (cols.Length >= 5 && cols[0] == "ITEM")
                            {
                                long sz = 0;
                                long.TryParse(cols[4], out sz);
                                b.Items.Add(new QuarantineEntryRecord
                                {
                                    Kind = cols[1],
                                    OriginalPath = cols[2],
                                    BackupRelPath = cols[3],
                                    SizeBytes = sz,
                                    Detail = cols.Length >= 6 ? cols[5] : ""
                                });
                            }
                        }
                        if (!string.IsNullOrEmpty(b.BatchId)) list.Add(b);
                    }
                    catch { }
                }
            }
            catch { }
            return list.OrderByDescending(x => x.Timestamp).ToList();
        }

        public static bool RestoreBatch(QuarantineBatch batch, out int restoredCount)
        {
            restoredCount = 0;
            if (batch == null) return false;
            foreach (var it in batch.Items)
            {
                try
                {
                    string src = Path.Combine(batch.QuarantineFolder, it.BackupRelPath);
                    if (it.Kind == "RegistryKey" && File.Exists(src))
                    {
                        int c;
                        UninstallerUtil.RunProcessCapture("reg.exe", "import \"" + src + "\"", 6000, out c);
                        if (c == 0) restoredCount++;
                    }
                    else if (it.Kind == "Folder" && Directory.Exists(src))
                    {
                        string parent = Path.GetDirectoryName(it.OriginalPath);
                        if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent)) Directory.CreateDirectory(parent);
                        if (!Directory.Exists(it.OriginalPath))
                        {
                            TryMoveFsCore(src, it.OriginalPath, true);
                            restoredCount++;
                        }
                    }
                    else if (it.Kind == "File" && File.Exists(src))
                    {
                        string parent = Path.GetDirectoryName(it.OriginalPath);
                        if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent)) Directory.CreateDirectory(parent);
                        TryMoveFsCore(src, it.OriginalPath, false);
                        restoredCount++;
                    }
                }
                catch { }
            }

            if (restoredCount > 0)
            {
                try { Directory.Delete(batch.QuarantineFolder, true); } catch { }
                return true;
            }
            return false;
        }

        public static bool DeleteBatchPermanently(QuarantineBatch batch)
        {
            if (batch == null || string.IsNullOrEmpty(batch.QuarantineFolder)) return false;
            return TryForceDeleteFs(batch.QuarantineFolder, true);
        }
    }

    public static class FourLayerShieldManager
    {
        public static List<ShieldRule> LoadRules()
        {
            var list = new List<ShieldRule>();
            try
            {
                if (!File.Exists(UninstallerUtil.ShieldFilePath)) return list;
                foreach (string raw in File.ReadAllLines(UninstallerUtil.ShieldFilePath, Encoding.UTF8))
                {
                    string[] c = raw.Split('|');
                    if (c.Length < 11) continue;
                    var r = new ShieldRule();
                    r.RuleId = c[0];
                    r.ExeName = c[1];
                    r.TargetPath = c[2];
                    r.Description = c[3];
                    r.CreatedAt = c[4];
                    r.Enabled = (c[5] == "1");
                    r.LayerIfeo = (c[6] == "1");
                    r.LayerSrp = (c[7] == "1");
                    r.LayerNtfs = (c[8] == "1");
                    r.LayerWatchdog = (c[9] == "1");
                    r.SrpGuid = c[10];
                    int hits = 0;
                    if (c.Length >= 12) int.TryParse(c[11], out hits);
                    r.BlockedHits = hits;
                    list.Add(r);
                }
            }
            catch { }
            return list;
        }

        public static void SaveRules(List<ShieldRule> rules)
        {
            try
            {
                var lines = new List<string>();
                foreach (var r in rules)
                {
                    lines.Add(string.Join("|", new string[]
                    {
                        r.RuleId,
                        (r.ExeName ?? "").Replace("|", ""),
                        (r.TargetPath ?? "").Replace("|", ""),
                        (r.Description ?? "").Replace("|", "/"),
                        r.CreatedAt,
                        r.Enabled ? "1" : "0",
                        r.LayerIfeo ? "1" : "0",
                        r.LayerSrp ? "1" : "0",
                        r.LayerNtfs ? "1" : "0",
                        r.LayerWatchdog ? "1" : "0",
                        r.SrpGuid,
                        r.BlockedHits.ToString()
                    }));
                }
                File.WriteAllLines(UninstallerUtil.ShieldFilePath, lines.ToArray(), Encoding.UTF8);
            }
            catch { }
        }

        public static ShieldRule ApplyFourLayerBlock(string exeName, string targetPath, string description)
        {
            var rules = LoadRules();
            var rule = new ShieldRule
            {
                ExeName = string.IsNullOrEmpty(exeName) ? "" : Path.GetFileName(exeName.Trim()),
                TargetPath = (targetPath ?? "").Trim(),
                Description = string.IsNullOrEmpty(description) ? "Chống tái nhiễm App rác / Crack" : description
            };

            // Lớp 1: IFEO Debugger Block
            if (!string.IsNullOrEmpty(rule.ExeName))
            {
                try
                {
                    Registry.SetValue(
                        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\" + rule.ExeName,
                        "Debugger",
                        "cmd.exe /c exit 5");
                    rule.LayerIfeo = true;
                }
                catch { rule.LayerIfeo = false; }
            }
            else rule.LayerIfeo = false;

            // Lớp 2: SRP Path Rule (Software Restriction Policies)
            string srpItem = !string.IsNullOrEmpty(rule.TargetPath) ? rule.TargetPath : rule.ExeName;
            if (!string.IsNullOrEmpty(srpItem))
            {
                try
                {
                    Registry.SetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Safer\CodeIdentifiers", "DefaultLevel", 0x40000, RegistryValueKind.DWord);
                    Registry.SetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Safer\CodeIdentifiers", "TransparentEnabled", 1, RegistryValueKind.DWord);
                    string pKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\Safer\CodeIdentifiers\0\Paths\" + rule.SrpGuid;
                    Registry.SetValue(pKey, "ItemData", srpItem, RegistryValueKind.String);
                    Registry.SetValue(pKey, "SaferFlags", 0, RegistryValueKind.DWord);
                    Registry.SetValue(pKey, "Description", "DriverChecker 4-Layer Shield: " + rule.Description, RegistryValueKind.String);
                    rule.LayerSrp = true;
                }
                catch { rule.LayerSrp = false; }
            }
            else rule.LayerSrp = false;

            // Lớp 3: NTFS Deny Execute & Write ACL (nếu đường dẫn tồn tại hoặc tạo thư mục khóa)
            if (!string.IsNullOrEmpty(rule.TargetPath) && (Directory.Exists(rule.TargetPath) || File.Exists(rule.TargetPath)))
            {
                rule.LayerNtfs = SetNtfsDenyExecute(rule.TargetPath, true);
            }
            else
            {
                rule.LayerNtfs = false;
            }

            // Lớp 4: Watchdog Active
            rule.LayerWatchdog = true;
            rules.Add(rule);
            SaveRules(rules);
            Logger.Log("Đã kích hoạt Lá chắn 4 lớp cho: " + rule.ExeName + " | " + rule.TargetPath);
            return rule;
        }

        public static void RemoveFourLayerBlock(string ruleId)
        {
            var rules = LoadRules();
            var target = rules.FirstOrDefault(r => r.RuleId == ruleId);
            if (target == null) return;

            if (!string.IsNullOrEmpty(target.ExeName))
            {
                CrapwareBuster.DeleteRegistryPath(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\" + target.ExeName);
            }
            if (!string.IsNullOrEmpty(target.SrpGuid))
            {
                CrapwareBuster.DeleteRegistryPath(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Safer\CodeIdentifiers\0\Paths\" + target.SrpGuid);
            }
            if (!string.IsNullOrEmpty(target.TargetPath) && (Directory.Exists(target.TargetPath) || File.Exists(target.TargetPath)))
            {
                SetNtfsDenyExecute(target.TargetPath, false);
            }

            rules.Remove(target);
            SaveRules(rules);
        }

        private static bool SetNtfsDenyExecute(string path, bool addDeny)
        {
            try
            {
                var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
                if (Directory.Exists(path))
                {
                    DirectorySecurity ds = Directory.GetAccessControl(path);
                    var rule = new FileSystemAccessRule(everyone, FileSystemRights.ExecuteFile | FileSystemRights.WriteData,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Deny);
                    if (addDeny) ds.AddAccessRule(rule);
                    else ds.RemoveAccessRuleAll(rule);
                    Directory.SetAccessControl(path, ds);
                    return true;
                }
                else if (File.Exists(path))
                {
                    FileSecurity fs = File.GetAccessControl(path);
                    var rule = new FileSystemAccessRule(everyone, FileSystemRights.ExecuteFile | FileSystemRights.WriteData, AccessControlType.Deny);
                    if (addDeny) fs.AddAccessRule(rule);
                    else fs.RemoveAccessRuleAll(rule);
                    File.SetAccessControl(path, fs);
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static int RunWatchdogSweepOnce()
        {
            var rules = LoadRules();
            if (rules.Count == 0) return 0;

            int blockedCount = 0;
            bool dirty = false;
            var activeRules = rules.Where(r => r.Enabled && r.LayerWatchdog).ToList();
            if (activeRules.Count == 0) return 0;

            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        string pname = (p.ProcessName + ".exe").ToLower();
                        string fullMod = "";
                        try { fullMod = p.MainModule.FileName.ToLower(); } catch { }

                        foreach (var r in activeRules)
                        {
                            bool hit = (!string.IsNullOrEmpty(r.ExeName) && string.Equals(pname, r.ExeName, StringComparison.OrdinalIgnoreCase)) ||
                                       (!string.IsNullOrEmpty(r.TargetPath) && !string.IsNullOrEmpty(fullMod) && fullMod.StartsWith(r.TargetPath.ToLower()));
                            if (hit)
                            {
                                try { p.Kill(); } catch { }
                                r.BlockedHits++;
                                blockedCount++;
                                dirty = true;
                                Logger.Log("[Watchdog 4-Layer] Đã chặn tiến trình tái nhiễm: " + pname + " (" + r.RuleId + ")");
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }

            if (dirty) SaveRules(rules);
            return blockedCount;
        }

        public static bool SetWatchdogStartupTask(bool enable)
        {
            int c;
            if (enable)
            {
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                string args = "/Create /TN \"DriverChecker_ShieldWatchdog\" /TR \"\\\"" + exe + "\\\" /watchdog\" /SC ONLOGON /RL HIGHEST /F";
                UninstallerUtil.RunProcessCapture("schtasks.exe", args, 6000, out c);
                return c == 0;
            }
            else
            {
                UninstallerUtil.RunProcessCapture("schtasks.exe", "/Delete /TN \"DriverChecker_ShieldWatchdog\" /F", 5000, out c);
                return c == 0;
            }
        }
    }

    public static class UninstallReportGenerator
    {
        public static void ExportHtmlAndTxt(
            string basePathWithoutExt,
            UninstallSessionSummary summary,
            List<RemnantItem> processedRemnants,
            List<ShieldRule> activeShields,
            out string htmlPath,
            out string txtPath)
        {
            htmlPath = basePathWithoutExt + ".html";
            txtPath = basePathWithoutExt + ".txt";

            // 1. TXT Report
            var txt = new StringBuilder();
            txt.AppendLine("======================================================================");
            txt.AppendLine("  BIÊN BẢN NGHIỆM THU GỠ PHẦN MỀM & DIỆT RÁC TẬN GỐC (DRIVER CHECKER)");
            txt.AppendLine("======================================================================");
            txt.AppendLine("Máy tính      : " + Environment.MachineName + " (" + Environment.UserName + ")");
            txt.AppendLine("Thời gian     : " + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"));
            txt.AppendLine("Mục tiêu xử lý: " + summary.TargetAppName);
            txt.AppendLine("Chế độ        : " + summary.ModeUsed);
            txt.AppendLine("Hậu kiểm      : " + summary.PostCheckStatus);
            txt.AppendLine("----------------------------------------------------------------------");
            txt.AppendLine(string.Format("Tiến trình đã diệt: {0} | Service/Driver gỡ: {1} | Task xóa: {2}",
                summary.ProcessesKilled, summary.ServicesRemoved, summary.TasksRemoved));
            txt.AppendLine(string.Format("Cách ly: {0} mục | Xóa hẳn: {1} mục | Hijack dọn: {2} | Giải phóng: {3}",
                summary.RemnantsQuarantined, summary.RemnantsDeleted, summary.HijacksCleaned, UninstallerUtil.FormatBytes(summary.BytesFreed)));
            txt.AppendLine();
            txt.AppendLine("--- CHI TIẾT TÀN DƯ & HIJACK ĐÃ XỬ LÝ ---");
            if (processedRemnants != null)
            {
                foreach (var r in processedRemnants)
                {
                    txt.AppendLine(string.Format("[{0}] ({1}) {2} - {3}", r.Kind, r.ConfidenceLabel, r.Path, r.Detail));
                }
            }
            txt.AppendLine();
            txt.AppendLine("--- LÁ CHẮN 4 LỚP ĐANG BẬT ---");
            if (activeShields != null)
            {
                foreach (var s in activeShields)
                {
                    txt.AppendLine(string.Format("- {0} | Path: {1} | IFEO:{2} SRP:{3} NTFS:{4} Watchdog:{5}",
                        s.ExeName, s.TargetPath, s.LayerIfeo, s.LayerSrp, s.LayerNtfs, s.LayerWatchdog));
                }
            }
            File.WriteAllText(txtPath, txt.ToString(), Encoding.UTF8);

            // 2. HTML Report
            var html = new StringBuilder();
            html.AppendLine("<!DOCTYPE html><html lang=\"vi\"><head><meta charset=\"utf-8\">");
            html.AppendLine("<title>Biên bản Diệt rác & Gỡ phần mềm - " + System.Net.WebUtility.HtmlEncode(Environment.MachineName) + "</title>");
            html.AppendLine("<style>");
            html.AppendLine("body{font-family:'Segoe UI',Arial,sans-serif;background:#f8fafc;color:#0f172a;margin:0;padding:28px}");
            html.AppendLine(".wrap{max-width:1000px;margin:auto;background:#fff;border:1px solid #cbd5e1;border-radius:12px;padding:28px;box-shadow:0 4px 16px rgba(15,23,42,.06)}");
            html.AppendLine("h1{margin:0 0 6px;color:#1d4ed8;font-size:22px} .sub{color:#475569;margin-bottom:20px;font-size:13px}");
            html.AppendLine(".grid{display:grid;grid-template-columns:repeat(4,1fr);gap:12px;margin-bottom:22px}");
            html.AppendLine(".kpi{background:#f1f5f9;border-radius:8px;padding:12px;border-left:4px solid #2563eb}");
            html.AppendLine(".kpi .v{font-size:20px;font-weight:700;color:#0f172a} .kpi .l{font-size:12px;color:#64748b}");
            html.AppendLine("table{width:100%;border-collapse:collapse;margin-bottom:22px;font-size:13px}");
            html.AppendLine("th,td{border:1px solid #e2e8f0;padding:8px 10px;text-align:left;vertical-align:top}");
            html.AppendLine("th{background:#f1f5f9;font-weight:600}");
            html.AppendLine(".badge{display:inline-block;padding:2px 8px;border-radius:99px;font-size:11px;font-weight:600;background:#dbeafe;color:#1e40af}");
            html.AppendLine(".ok{color:#15803d;font-weight:600}");
            html.AppendLine(".sign{display:flex;justify-content:space-between;margin-top:32px;padding-top:16px;border-top:1px dashed #cbd5e1}");
            html.AppendLine("</style></head><body><div class=\"wrap\">");
            html.AppendLine("<h1>BIÊN BẢN NGHIỆM THU GỠ PHẦN MỀM &amp; DIỆT RÁC TẬN GỐC</h1>");
            html.AppendLine("<div class=\"sub\">Máy tính: <b>" + System.Net.WebUtility.HtmlEncode(Environment.MachineName) + "</b> | Thời gian: <b>" + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss") + "</b> | Mục tiêu: <b>" + System.Net.WebUtility.HtmlEncode(summary.TargetAppName) + "</b> | Hậu kiểm: <span class=\"ok\">" + System.Net.WebUtility.HtmlEncode(summary.PostCheckStatus) + "</span></div>");
            html.AppendLine("<div class=\"grid\">");
            html.AppendLine("<div class=\"kpi\"><div class=\"v\">" + (summary.RemnantsQuarantined + summary.RemnantsDeleted) + "</div><div class=\"l\">Tàn dư đã xử lý</div></div>");
            html.AppendLine("<div class=\"kpi\"><div class=\"v\">" + (summary.ProcessesKilled + summary.ServicesRemoved + summary.TasksRemoved) + "</div><div class=\"l\">Tiến trình / Service / Task</div></div>");
            html.AppendLine("<div class=\"kpi\"><div class=\"v\">" + summary.HijacksCleaned + "</div><div class=\"l\">Hijack trình duyệt/WMI</div></div>");
            html.AppendLine("<div class=\"kpi\"><div class=\"v\">" + UninstallerUtil.FormatBytes(summary.BytesFreed) + "</div><div class=\"l\">Dung lượng giải phóng</div></div>");
            html.AppendLine("</div>");

            html.AppendLine("<h3>1. Danh sách Tàn dư, Service/Driver &amp; Hijack đã xử lý</h3><table><thead><tr><th>Loại</th><th>Độ tin cậy</th><th>Đường dẫn / Khóa</th><th>Chi tiết</th></tr></thead><tbody>");
            if (processedRemnants != null && processedRemnants.Count > 0)
            {
                foreach (var r in processedRemnants)
                {
                    html.AppendLine("<tr><td><span class=\"badge\">" + System.Net.WebUtility.HtmlEncode(r.Kind) + "</span></td><td>" +
                        System.Net.WebUtility.HtmlEncode(r.ConfidenceLabel) + "</td><td><code>" +
                        System.Net.WebUtility.HtmlEncode(r.Path) + "</code></td><td>" +
                        System.Net.WebUtility.HtmlEncode(r.Detail) + "</td></tr>");
                }
            }
            else
            {
                html.AppendLine("<tr><td colspan=\"4\">Không có mục tàn dư bổ sung nào trong phiên này.</td></tr>");
            }
            html.AppendLine("</tbody></table>");

            html.AppendLine("<h3>2. Lá chắn Chống tái nhiễm 4 lớp đang kích hoạt</h3><table><thead><tr><th>File thực thi</th><th>Đường dẫn chặn</th><th>Các lớp bảo vệ</th></tr></thead><tbody>");
            if (activeShields != null && activeShields.Count > 0)
            {
                foreach (var s in activeShields)
                {
                    string layers = string.Format("IFEO:{0} | SRP:{1} | NTFS:{2} | Watchdog:{3}",
                        s.LayerIfeo ? "ON" : "-", s.LayerSrp ? "ON" : "-", s.LayerNtfs ? "ON" : "-", s.LayerWatchdog ? "ON" : "-");
                    html.AppendLine("<tr><td><b>" + System.Net.WebUtility.HtmlEncode(s.ExeName) + "</b></td><td><code>" +
                        System.Net.WebUtility.HtmlEncode(s.TargetPath) + "</code></td><td>" + layers + "</td></tr>");
                }
            }
            else
            {
                html.AppendLine("<tr><td colspan=\"3\">Chưa kích hoạt quy tắc chặn tái nhiễm nào.</td></tr>");
            }
            html.AppendLine("</tbody></table>");

            html.AppendLine("<div class=\"sign\"><div><b>Kỹ thuật viên xử lý</b><br><br><br>______________________</div><div><b>Khách hàng nghiệm thu</b><br><br><br>______________________</div></div>");
            html.AppendLine("</div></body></html>");
            File.WriteAllText(htmlPath, html.ToString(), Encoding.UTF8);
        }
    }
}
