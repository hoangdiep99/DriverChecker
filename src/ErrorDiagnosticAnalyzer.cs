using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DriverChecker
{
    public class AppErrorDiagnosticItem
    {
        public DateTime SortTime;
        public string TimeText;
        public string SourceKind;      // Event Viewer, WER Crash, Exit Code, App Log
        public string AppOrSource;
        public string ErrorCodeDisplay;
        public string CauseOrModule;
        public string FixSteps;
        public string QuickFixAction;  // VCREDIST_DX, SFC_DISM, NETFX, UNINSTALL_CLEAN, DRIVER_UPDATE, NONE

        public AppErrorDiagnosticItem()
        {
            SortTime = DateTime.MinValue;
            TimeText = "";
            SourceKind = "Event Viewer";
            AppOrSource = "";
            ErrorCodeDisplay = "";
            CauseOrModule = "";
            FixSteps = "";
            QuickFixAction = "NONE";
        }
    }

    public static class ErrorDiagnosticAnalyzer
    {
        public static List<AppErrorDiagnosticItem> ScanAllErrorSources()
        {
            var items = new List<AppErrorDiagnosticItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Đọc Windows Event Viewer (Application + System, chỉ lấy lỗi liên quan app/service/driver)
            ReadEventLogChannel(
                "Application",
                "*[System[(Level=1 or Level=2) and Provider[@Name='Application Error' or @Name='Windows Error Reporting' or @Name='.NET Runtime' or @Name='SideBySide' or @Name='MsiInstaller']]]",
                35, items, seen);

            ReadEventLogChannel(
                "System",
                "*[System[(Level=1 or Level=2) and Provider[@Name='Service Control Manager' or @Name='Microsoft-Windows-Kernel-Power' or @Name='BugCheck']]]",
                20, items, seen);

            // 2. Đọc Windows Error Reporting (Report.wer) & %LocalAppData%\CrashDumps
            ReadWerAndCrashDumps(items, seen);

            // 3. Đọc file DriverChecker.log (các dòng Lỗi / Thất bại / ExitCode gần nhất)
            ReadDriverCheckerLogErrors(items, seen);

            return items.OrderByDescending(x => x.SortTime).Take(80).ToList();
        }

        private static void ReadEventLogChannel(string logName, string xpath, int maxCount, List<AppErrorDiagnosticItem> items, HashSet<string> seen)
        {
            try
            {
                var query = new EventLogQuery(logName, PathType.LogName, xpath);
                query.ReverseDirection = true;

                using (var reader = new EventLogReader(query))
                {
                    int taken = 0;
                    EventRecord rec;
                    while (taken < maxCount && (rec = reader.ReadEvent()) != null)
                    {
                        using (rec)
                        {
                            try
                            {
                                DateTime dt = rec.TimeCreated.HasValue ? rec.TimeCreated.Value : DateTime.Now;
                                string provider = rec.ProviderName ?? logName;
                                int evId = rec.Id;
                                string desc = "";
                                try { desc = rec.FormatDescription() ?? ""; } catch { }
                                if (string.IsNullOrEmpty(desc) && rec.Properties != null && rec.Properties.Count > 0)
                                {
                                    var sb = new StringBuilder();
                                    foreach (var p in rec.Properties)
                                    {
                                        if (p != null && p.Value != null) sb.Append(p.Value.ToString()).Append(" | ");
                                    }
                                    desc = sb.ToString();
                                }

                                AppErrorDiagnosticItem item = ParseEventToDiagnostic(dt, provider, evId, desc);
                                if (item != null)
                                {
                                    string key = item.TimeText + "|" + item.AppOrSource + "|" + item.ErrorCodeDisplay;
                                    if (seen.Add(key))
                                    {
                                        items.Add(item);
                                        taken++;
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }
        }

        private static AppErrorDiagnosticItem ParseEventToDiagnostic(DateTime dt, string provider, int evId, string desc)
        {
            string d = desc ?? "";
            string appName = provider;
            string modName = "";
            string rawCode = "Event " + evId;

            if (provider.Equals("Application Error", StringComparison.OrdinalIgnoreCase) || evId == 1000)
            {
                string mApp = ExtractField(d, @"(?:Faulting application name|Tên ứng dụng bị lỗi)\s*:\s*([^,\r\n]+)");
                if (!string.IsNullOrEmpty(mApp)) appName = mApp.Trim();
                else appName = FirstExeInText(d, provider);

                string mMod = ExtractField(d, @"(?:Faulting module name|Tên mô-đun bị lỗi)\s*:\s*([^,\r\n]+)");
                if (!string.IsNullOrEmpty(mMod)) modName = mMod.Trim();

                string mCode = ExtractField(d, @"(?:Exception code|Mã ngoại lệ)\s*:\s*(0x[0-9a-fA-F]+)");
                if (!string.IsNullOrEmpty(mCode)) rawCode = mCode.ToUpper();
            }
            else if (provider.IndexOf("MsiInstaller", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                appName = ExtractField(d, @"Product:\s*([^\-\r\n]+)");
                if (string.IsNullOrEmpty(appName)) appName = "Trình cài đặt MSI";
                string mStatus = ExtractField(d, @"(?:error status|trạng thái lỗi)\s*:\s*(\d+)");
                if (!string.IsNullOrEmpty(mStatus) && mStatus != "0") rawCode = "MSI " + mStatus;
                else
                {
                    var mHex = Regex.Match(d, @"\b(160[23]|161[89]|1625|1638|1722)\b");
                    if (mHex.Success) rawCode = "MSI " + mHex.Groups[1].Value;
                }
            }
            else if (provider.IndexOf(".NET Runtime", StringComparison.OrdinalIgnoreCase) >= 0 || evId == 1026)
            {
                string mExe = FirstExeInText(d, ".NET App");
                appName = mExe;
                var mEx = Regex.Match(d, @"Exception Info:\s*([^\r\n]+)");
                modName = mEx.Success ? mEx.Groups[1].Value.Trim() : ".NET Runtime Error (Event 1026)";
                rawCode = "0xE0434352 (Event 1026)";
            }
            else if (provider.IndexOf("SideBySide", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                appName = FirstExeInText(d, "SideBySide / VC++");
                modName = "Thiếu / xung đột thư viện Visual C++ CRT (Event " + evId + ")";
                rawCode = "SxS Event " + evId;
            }
            else if (provider.IndexOf("Windows Error Reporting", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string mApp = ExtractField(d, @"P1:\s*([^\r\n]+)");
                if (string.IsNullOrEmpty(mApp)) mApp = FirstExeInText(d, "");
                if (string.IsNullOrEmpty(mApp)) return null;
                appName = mApp.Trim();
                var mHex = Regex.Match(d, @"\b(0x[0-9a-fA-F]{6,8}|c0000[0-9a-fA-F]{3})\b", RegexOptions.IgnoreCase);
                if (mHex.Success) rawCode = mHex.Groups[1].Value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? mHex.Groups[1].Value : ("0x" + mHex.Groups[1].Value.ToUpper());
            }
            else if (provider.IndexOf("Service Control Manager", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string svc = ExtractField(d, @"The (.+?) service ");
                appName = string.IsNullOrEmpty(svc) ? "Windows Service" : ("Service: " + svc.Trim());
                var mCode = Regex.Match(d, @"(0x[0-9a-fA-F]+|%%\d+)");
                if (mCode.Success) rawCode = mCode.Groups[1].Value;
            }
            else if (provider.IndexOf("Kernel-Power", StringComparison.OrdinalIgnoreCase) >= 0 && evId == 41)
            {
                appName = "Hệ thống (Sập nguồn / Reboot đột ngột)";
                rawCode = "Kernel-Power 41";
            }

            string meaning, fix, action;
            ResolveErrorAndFix(rawCode, modName + " " + d, evId, provider, out meaning, out fix, out action);

            return new AppErrorDiagnosticItem
            {
                SortTime = dt,
                TimeText = dt.ToString("dd/MM HH:mm:ss"),
                SourceKind = "Event Viewer",
                AppOrSource = appName.Trim(),
                ErrorCodeDisplay = rawCode,
                CauseOrModule = string.IsNullOrEmpty(modName) ? meaning : (modName + " — " + meaning),
                FixSteps = fix,
                QuickFixAction = action
            };
        }

        private static void ReadWerAndCrashDumps(List<AppErrorDiagnosticItem> items, HashSet<string> seen)
        {
            var werRoots = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\WER\ReportArchive"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\WER\ReportArchive")
            };

            foreach (string root in werRoots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                try
                {
                    var dirs = new DirectoryInfo(root).GetDirectories()
                        .OrderByDescending(x => x.LastWriteTime)
                        .Take(15);
                    foreach (var d in dirs)
                    {
                        string werFile = Path.Combine(d.FullName, "Report.wer");
                        if (!File.Exists(werFile)) continue;
                        try
                        {
                            string txt = File.ReadAllText(werFile, Encoding.Unicode);
                            if (!txt.Contains("AppName=")) txt = File.ReadAllText(werFile, Encoding.UTF8);

                            string appName = ExtractField(txt, @"AppName=([^\r\n]+)");
                            if (string.IsNullOrEmpty(appName)) continue;
                            string modName = ExtractField(txt, @"Sig\[3\]\.Value=([^\r\n]+)");
                            string exCode = ExtractField(txt, @"Sig\[6\]\.Value=([^\r\n]+)");
                            if (string.IsNullOrEmpty(exCode)) continue;
                            if (!exCode.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) exCode = "0x" + exCode.ToUpper();

                            string meaning, fix, action;
                            ResolveErrorAndFix(exCode, modName, 0, "WER", out meaning, out fix, out action);

                            string tStr = d.LastWriteTime.ToString("dd/MM HH:mm:ss");
                            string key = tStr + "|" + appName + "|" + exCode;
                            if (seen.Add(key))
                            {
                                items.Add(new AppErrorDiagnosticItem
                                {
                                    SortTime = d.LastWriteTime,
                                    TimeText = tStr,
                                    SourceKind = "WER Crash",
                                    AppOrSource = appName.Trim(),
                                    ErrorCodeDisplay = exCode,
                                    CauseOrModule = string.IsNullOrEmpty(modName) ? meaning : (modName.Trim() + " — " + meaning),
                                    FixSteps = fix,
                                    QuickFixAction = action
                                });
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }

            string dumpDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrashDumps");
            if (Directory.Exists(dumpDir))
            {
                try
                {
                    var dmps = new DirectoryInfo(dumpDir).GetFiles("*.dmp")
                        .OrderByDescending(x => x.LastWriteTime)
                        .Take(10);
                    foreach (var fi in dmps)
                    {
                        string appName = fi.Name;
                        int dot = appName.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                        if (dot > 0) appName = appName.Substring(0, dot + 4);
                        string tStr = fi.LastWriteTime.ToString("dd/MM HH:mm:ss");
                        string key = tStr + "|" + appName + "|CrashDump";
                        if (seen.Add(key))
                        {
                            items.Add(new AppErrorDiagnosticItem
                            {
                                SortTime = fi.LastWriteTime,
                                TimeText = tStr,
                                SourceKind = "CrashDump (.dmp)",
                                AppOrSource = appName,
                                ErrorCodeDisplay = "App Crash Dump",
                                CauseOrModule = "File crash dump tại %LocalAppData%\\CrashDumps\\" + fi.Name,
                                FixSteps = "Kiểm tra lại phiên bản ứng dụng, cập nhật Visual C++ AIO / Driver VGA hoặc dùng tab Gỡ app & Diệt rác để cài lại sạch.",
                                QuickFixAction = "VCREDIST_DX"
                            });
                        }
                    }
                }
                catch { }
            }
        }

        private static void ReadDriverCheckerLogErrors(List<AppErrorDiagnosticItem> items, HashSet<string> seen)
        {
            try
            {
                if (string.IsNullOrEmpty(Logger.LogPath) || !File.Exists(Logger.LogPath)) return;
                string[] allLines = File.ReadAllLines(Logger.LogPath, Encoding.UTF8);
                int start = Math.Max(0, allLines.Length - 200);
                for (int i = allLines.Length - 1; i >= start; i--)
                {
                    string line = allLines[i];
                    string lower = line.ToLower();
                    if (!lower.Contains("lỗi") && !lower.Contains("thất bại") && !lower.Contains("exit") && !lower.Contains("exception"))
                        continue;

                    var tm = Regex.Match(line, @"^\[(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})\]\s*(.+)$");
                    DateTime dt = DateTime.Now;
                    string msg = line;
                    if (tm.Success)
                    {
                        DateTime.TryParse(tm.Groups[1].Value, out dt);
                        msg = tm.Groups[2].Value;
                    }

                    string code = "App Log";
                    var cm = Regex.Match(msg, @"(0x[0-9a-fA-F]{4,8}|exit\s*code[:=]?\s*-?\d+)", RegexOptions.IgnoreCase);
                    if (cm.Success) code = cm.Groups[1].Value;

                    string meaning, fix, action;
                    ResolveErrorAndFix(code, msg, 0, "DriverChecker.log", out meaning, out fix, out action);

                    string tStr = dt.ToString("dd/MM HH:mm:ss");
                    string key = tStr + "|Log|" + msg;
                    if (seen.Add(key))
                    {
                        items.Add(new AppErrorDiagnosticItem
                        {
                            SortTime = dt,
                            TimeText = tStr,
                            SourceKind = "DriverChecker Log",
                            AppOrSource = "Nhật ký thực thi",
                            ErrorCodeDisplay = code,
                            CauseOrModule = msg,
                            FixSteps = fix,
                            QuickFixAction = action
                        });
                        if (items.Count >= 90) break;
                    }
                }
            }
            catch { }
        }

        public static AppErrorDiagnosticItem AnalyzeExitCodeFromExe(string exePath, int exitCode)
        {
            string appName = Path.GetFileName(exePath);
            uint uCode = unchecked((uint)exitCode);
            string codeDisp = exitCode == 0
                ? "0 (Thành công)"
                : string.Format("{0} (0x{1:X8})", exitCode, uCode);

            string meaning, fix, action;
            if (exitCode == 0)
            {
                meaning = "Ứng dụng thoát bình thường, không trả về mã lỗi.";
                fix = "Không cần sửa. Nếu app tự đóng ngay, hãy kiểm tra thêm tab Event Viewer phía dưới để xem có lỗi ngầm không.";
                action = "NONE";
            }
            else
            {
                ResolveErrorAndFix("0x" + uCode.ToString("X8") + " " + exitCode, exePath, 0, appName, out meaning, out fix, out action);
            }

            return new AppErrorDiagnosticItem
            {
                SortTime = DateTime.Now,
                TimeText = DateTime.Now.ToString("dd/MM HH:mm:ss"),
                SourceKind = "Exit Code",
                AppOrSource = appName,
                ErrorCodeDisplay = codeDisp,
                CauseOrModule = meaning,
                FixSteps = fix,
                QuickFixAction = action
            };
        }

        public static void ResolveErrorAndFix(
            string rawCode,
            string contextText,
            int eventId,
            string provider,
            out string meaning,
            out string fixSteps,
            out string quickFixAction)
        {
            string c = (rawCode ?? "").ToUpper();
            string ctx = (contextText ?? "").ToLower();

            // Chuẩn hóa số nguyên âm sang mã Hex 32-bit nếu có (vd: -1073741701 -> C000007B)
            var numMatch = Regex.Match(c, @"(-\d{5,12})");
            if (numMatch.Success)
            {
                int iv;
                if (int.TryParse(numMatch.Groups[1].Value, out iv))
                    c += " 0X" + unchecked((uint)iv).ToString("X8");
            }

            if (c.Contains("C000007B"))
            {
                meaning = "Xung đột DLL 32-bit/64-bit hoặc thiếu Visual C++ / DirectX (0xC000007B)";
                fixSteps = "1) Cài lại trọn bộ Visual C++ All-in-One (x86 + x64) và DirectX End-User Runtimes (bấm nút Fix nhanh).\n2) Nếu vừa chép file .dll rời từ mạng vào thư mục app hoặc System32, hãy xóa file .dll chép tay đó đi.";
                quickFixAction = "VCREDIST_DX";
            }
            else if (c.Contains("C0000135") || ctx.Contains("vcruntime") || ctx.Contains("msvcp") || ctx.Contains("msvcr") || ctx.Contains("d3dx") || ctx.Contains("xinput") || provider.IndexOf("SideBySide", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                meaning = "Thiếu thư viện DLL / Visual C++ / DirectX / .NET cần thiết để mở app";
                fixSteps = "1) Bấm nút Fix nhanh để cài Visual C++ AIO + DirectX.\n2) Kiểm tra Windows Security / Antivirus xem file .dll của app có bị cách ly nhầm không.\n3) Nếu báo thiếu .NET 3.5, bật lại tính năng .NET Framework trong Windows.";
                quickFixAction = "VCREDIST_DX";
            }
            else if (c.Contains("C0000142"))
            {
                meaning = "Lỗi khởi tạo DLL hệ thống (STATUS_DLL_INIT_FAILED - 0xC0000142)";
                fixSteps = "1) Tắt chế độ Compatibility (Chuột phải .exe -> Properties -> Compatibility -> bỏ tích Run this program in compatibility mode).\n2) Chạy 'sfc /scannow' để sửa file hệ thống Windows.\n3) Nếu là bản crack/plugin lỗi, gỡ sạch bằng tab Gỡ app & cài bản chuẩn.";
                quickFixAction = "SFC_DISM";
            }
            else if (c.Contains("C0000005"))
            {
                meaning = "Lỗi truy cập bộ nhớ trái phép (Access Violation - 0xC0000005)";
                fixSteps = "1) Xem tên Module gây lỗi: nếu là nvoglv/nvlddmkm/atikmdag -> cập nhật lại Driver Card màn hình.\n2) Nếu là plugin bên thứ 3 (như Photoshop/Premiere plug-in) -> tạm gỡ plugin đó.\n3) Chạy SFC / DISM sửa file hệ thống và kiểm tra RAM nếu lỗi xảy ra trên nhiều app.";
                quickFixAction = (ctx.Contains("nv") || ctx.Contains("amd") || ctx.Contains("ati") || ctx.Contains("igd")) ? "DRIVER_UPDATE" : "SFC_DISM";
            }
            else if (c.Contains("C0000409"))
            {
                meaning = "Tràn bộ đệm / Hỏng file cấu hình AppData của ứng dụng (0xC0000409)";
                fixSteps = "1) Đổi tên hoặc xóa thư mục cache của app trong %LocalAppData% và %AppData%.\n2) Chạy SFC kiểm tra file hệ thống Windows.\n3) Nếu vẫn lỗi, gỡ sạch app ở tab Gỡ app & Diệt rác rồi cài lại.";
                quickFixAction = "UNINSTALL_CLEAN";
            }
            else if (c.Contains("E0434352") || eventId == 1026 || ctx.Contains("clr.dll") || ctx.Contains("coreclr"))
            {
                meaning = "Ứng dụng .NET gặp ngoại lệ chưa xử lý (Crash .NET Runtime)";
                fixSteps = "1) Bật/cài đặt lại .NET Framework 3.5 / 4.8 hoặc .NET Desktop Runtime theo yêu cầu của phần mềm.\n2) Chạy với quyền Administrator hoặc xóa file config người dùng bị hỏng.";
                quickFixAction = "NETFX";
            }
            else if (c.Contains("80070005"))
            {
                meaning = "Bị từ chối quyền truy cập (Access Denied - 0x80070005)";
                fixSteps = "1) Bấm chuột phải vào app chọn Run as administrator.\n2) Dùng công cụ phá quyền / kiểm tra Antivirus có đang khóa thư mục cài đặt hoặc AppData không.";
                quickFixAction = "NONE";
            }
            else if (c.Contains("MSI 1603") || c.Contains("1603"))
            {
                meaning = "Lỗi cài đặt MSI nghiêm trọng (Exit Code 1603)";
                fixSteps = "1) Vào tab Gỡ app & Diệt rác gỡ sạch phiên bản cũ / gói Bóng ma còn sót.\n2) Khởi động lại máy để giải phóng file bị khóa, giải phóng ổ C: và cài lại bằng quyền Admin.";
                quickFixAction = "UNINSTALL_CLEAN";
            }
            else if (c.Contains("MSI 1618") || c.Contains("1618"))
            {
                meaning = "Đang có tiến trình cài đặt khác chạy song song (Exit Code 1618)";
                fixSteps = "Chờ bộ cài đang chạy hoàn tất hoặc mở Task Manager tắt các tiến trình msiexec.exe bị treo rồi cài lại.";
                quickFixAction = "NONE";
            }
            else if (c.Contains("KERNEL-POWER 41") || eventId == 41)
            {
                meaning = "Máy bị tắt nguồn đột ngột hoặc sập nguồn trước khi tắt Windows đúng cách";
                fixSteps = "Kiểm tra nguồn PSU/Pin laptop, nhiệt độ CPU/GPU, ổ cắm điện hoặc xung đột driver (Fast Startup).";
                quickFixAction = "NONE";
            }
            else if (provider.IndexOf("Service Control Manager", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                meaning = "Dịch vụ hệ thống / Driver nền khởi chạy thất bại hoặc dừng đột ngột";
                fixSteps = "Bấm nút \"🔧 Tắt/Manual Service\" để chuyển Service/Driver lỗi này sang chế độ Manual (khuyên dùng) hoặc Tắt hẳn (Disabled), hết báo lỗi đỏ lúc khởi động Windows.";
                quickFixAction = "FIX_SERVICE";
            }
            else
            {
                meaning = "Lỗi thực thi ứng dụng / hệ thống (" + rawCode + ")";
                fixSteps = "1) Chạy thử bằng quyền Admin.\n2) Bổ sung Visual C++ AIO + DirectX nếu thiếu thư viện.\n3) Nếu lỗi lặp lại, kiểm tra hệ thống bằng SFC /scannow hoặc gỡ cài lại sạch qua tab Gỡ app.";
                quickFixAction = "VCREDIST_DX";
            }
        }

        private static readonly HashSet<string> ProtectedCoreServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "RpcSs", "DcomLaunch", "LSM", "EventLog", "PlugPlay", "Winmgmt", "Schedule",
            "BFE", "MpsSvc", "Dhcp", "Dnscache", "nsi", "LanmanWorkstation", "Power",
            "ProfSvc", "SamSs", "WinDefend", "CryptSvc", "BrokerInfrastructure", "CoreMessagingRegistrar"
        };

        public static bool ResolveAndConfigureService(string displayOrServiceLabel, bool disableMode, out string resolvedServiceName, out string detailMsg)
        {
            resolvedServiceName = "";
            detailMsg = "";
            string raw = (displayOrServiceLabel ?? "").Trim();
            if (raw.StartsWith("Service:", StringComparison.OrdinalIgnoreCase))
            {
                raw = raw.Substring(8).Trim();
            }
            if (string.IsNullOrEmpty(raw))
            {
                detailMsg = "Không xác định được tên Service từ dòng lỗi này.";
                return false;
            }

            try
            {
                using (var servicesKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                {
                    if (servicesKey != null)
                    {
                        string[] subNames = servicesKey.GetSubKeyNames();
                        string prefixMatch = "";
                        string containsMatch = "";

                        for (int i = 0; i < subNames.Length; i++)
                        {
                            string keyName = subNames[i];
                            if (string.Equals(keyName, raw, StringComparison.OrdinalIgnoreCase))
                            {
                                resolvedServiceName = keyName;
                                break;
                            }

                            try
                            {
                                using (var sk = servicesKey.OpenSubKey(keyName))
                                {
                                    if (sk == null) continue;
                                    string disp = (sk.GetValue("DisplayName") ?? "").ToString().Trim();
                                    if (string.IsNullOrEmpty(disp)) continue;

                                    if (string.Equals(disp, raw, StringComparison.OrdinalIgnoreCase))
                                    {
                                        resolvedServiceName = keyName;
                                        break;
                                    }
                                    if (string.IsNullOrEmpty(prefixMatch) &&
                                        (disp.StartsWith(raw, StringComparison.OrdinalIgnoreCase) || raw.StartsWith(disp, StringComparison.OrdinalIgnoreCase)))
                                    {
                                        prefixMatch = keyName;
                                    }
                                    else if (string.IsNullOrEmpty(containsMatch) &&
                                        disp.IndexOf(raw, StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        containsMatch = keyName;
                                    }
                                }
                            }
                            catch { }
                        }

                        if (string.IsNullOrEmpty(resolvedServiceName))
                        {
                            resolvedServiceName = !string.IsNullOrEmpty(prefixMatch) ? prefixMatch : containsMatch;
                        }
                    }
                }
            }
            catch { }

            if (string.IsNullOrEmpty(resolvedServiceName))
            {
                detailMsg = "Không tìm thấy Service/Driver \"" + raw + "\" trong hệ thống (có thể đã được gỡ trước đó).";
                return false;
            }

            if (ProtectedCoreServices.Contains(resolvedServiceName))
            {
                detailMsg = "Service \"" + resolvedServiceName + "\" là dịch vụ lõi quan trọng của Windows nên app từ chối tắt để đảm bảo an toàn.";
                return false;
            }

            string targetMode = disableMode ? "disabled" : "demand";
            int exitCode;
            string scOut = UninstallerUtil.RunProcessCapture("sc.exe",
                string.Format("config \"{0}\" start= {1}", resolvedServiceName, targetMode), 6000, out exitCode);

            if (exitCode == 0)
            {
                detailMsg = string.Format("Đã chuyển Service \"{0}\" sang chế độ {1}.",
                    resolvedServiceName, disableMode ? "Disabled (Tắt hẳn)" : "Manual (Chỉ chạy khi cần)");
                return true;
            }

            // Fallback ghi trực tiếp Registry Start (3 = Manual, 4 = Disabled) cho Kernel Driver / Service đặc biệt
            try
            {
                using (var sk = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + resolvedServiceName, true))
                {
                    if (sk != null)
                    {
                        sk.SetValue("Start", disableMode ? 4 : 3, Microsoft.Win32.RegistryValueKind.DWord);
                        detailMsg = string.Format("Đã cập nhật Registry cho Service/Driver \"{0}\" sang chế độ {1}.",
                            resolvedServiceName, disableMode ? "Disabled (Tắt hẳn)" : "Manual (Chỉ chạy khi cần)");
                        return true;
                    }
                }
            }
            catch { }

            detailMsg = "Không thể chỉnh Service \"" + resolvedServiceName + "\" (cần quyền Administrator). Chi tiết: " + (scOut ?? "").Trim();
            return false;
        }

        private static string ExtractField(string text, string pattern)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var m = Regex.Match(text, pattern, RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }

        private static string FirstExeInText(string text, string fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            var m = Regex.Match(text, @"([A-Za-z0-9_\-\.]+\.exe)", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : fallback;
        }
    }
}
