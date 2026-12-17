using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace DriverChecker
{
    public class InstallSnapshotState
    {
        public DateTime CapturedAt;
        public HashSet<string> Directories;
        public HashSet<string> RegistryKeys;
        public HashSet<string> Services;

        public InstallSnapshotState()
        {
            CapturedAt = DateTime.Now;
            Directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            RegistryKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Services = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public class RealtimeKernelEtwSession : IDisposable
    {
        private const string SESSION_NAME = "DriverChecker_InstallMon_ETW";
        private const uint WNODE_FLAG_TRACED_GUID = 0x00020000;
        private const uint EVENT_TRACE_REAL_TIME_MODE = 0x00000100;
        private const uint PROCESS_TRACE_MODE_REAL_TIME = 0x00000100;
        private const uint PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000;
        private const uint EVENT_CONTROL_CODE_ENABLE_PROVIDER = 1;
        private const byte TRACE_LEVEL_INFORMATION = 4;

        private static readonly Guid KernelFileProvider = new Guid("EDD08927-9CC4-4E65-B970-C2560FB5C289");
        private static readonly Guid KernelRegProvider = new Guid("70EB4F03-C1DE-4F73-A051-33D13D5413BD");

        [StructLayout(LayoutKind.Sequential)]
        private struct WNODE_HEADER
        {
            public uint BufferSize;
            public uint ProviderId;
            public ulong HistoricalContext;
            public long TimeStamp;
            public Guid Guid;
            public uint ClientContext;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct EVENT_TRACE_PROPERTIES
        {
            public WNODE_HEADER Wnode;
            public uint BufferSize;
            public uint MinimumBuffers;
            public uint MaximumBuffers;
            public uint MaximumFileSize;
            public uint LogFileMode;
            public uint FlushTimer;
            public uint EnableFlags;
            public int AgeLimit;
            public uint NumberOfBuffers;
            public uint FreeBuffers;
            public uint EventsLost;
            public uint BuffersWritten;
            public uint LogBuffersLost;
            public uint RealTimeBuffersLost;
            public IntPtr LoggerThreadId;
            public uint LogFileNameOffset;
            public uint LoggerNameOffset;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string LoggerName;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_HEADER
        {
            public ushort Size;
            public ushort HeaderType;
            public ushort Flags;
            public ushort EventProperty;
            public uint ThreadId;
            public uint ProcessId;
            public long TimeStamp;
            public Guid ProviderId;
            public ulong EventDescriptor;
            public ulong ProcessorTime;
            public Guid ActivityId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_RECORD
        {
            public EVENT_HEADER EventHeader;
            public ushort BufferIndex;
            public ushort ProcessorNumber;
            public ulong ExtendedDataCount;
            public ushort UserDataLength;
            public IntPtr ExtendedData;
            public IntPtr UserData;
            public IntPtr UserContext;
        }

        private delegate void EventRecordCallback(ref EVENT_RECORD eventRecord);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct EVENT_TRACE_LOGFILEW
        {
            [MarshalAs(UnmanagedType.LPWStr)]
            public string LogFileName;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string LoggerName;
            public long CurrentTime;
            public uint BuffersRead;
            public uint ProcessTraceMode;
            public EVENT_TRACE CurrentEvent;
            public TRACE_LOGFILE_HEADER LogfileHeader;
            public IntPtr BufferCallback;
            public uint BufferSize;
            public uint Filled;
            public uint EventsLost;
            public EventRecordCallback EventRecordCallback;
            public uint IsKernelTrace;
            public IntPtr Context;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_TRACE
        {
            public ulong Header1; public ulong Header2; public ulong Header3; public ulong Header4;
            public ulong Header5; public ulong Header6;
            public uint InstanceId;
            public uint ParentInstanceId;
            public Guid ParentGuid;
            public IntPtr MofData;
            public uint MofLength;
            public uint ClientContext;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TRACE_LOGFILE_HEADER
        {
            public uint BufferSize;
            public uint Version;
            public uint ProviderVersion;
            public uint NumberOfProcessors;
            public long EndTime;
            public uint TimerResolution;
            public uint MaximumFileSize;
            public uint LogFileMode;
            public uint BuffersWritten;
            public Guid LogInstanceGuid;
            public IntPtr LoggerName;
            public IntPtr LogFileName;
            public IntPtr TimeZone1; public IntPtr TimeZone2; public IntPtr TimeZone3; public IntPtr TimeZone4;
            public IntPtr TimeZone5; public IntPtr TimeZone6; public IntPtr TimeZone7; public IntPtr TimeZone8;
            public IntPtr TimeZone9; public IntPtr TimeZone10; public IntPtr TimeZone11;
            public long BootTime;
            public long PerfFreq;
            public long StartTime;
            public uint ReservedFlags;
            public uint BuffersLost;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint StartTraceW(out ulong SessionHandle, string SessionName, ref EVENT_TRACE_PROPERTIES Properties);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ControlTraceW(ulong SessionHandle, string SessionName, ref EVENT_TRACE_PROPERTIES Properties, uint ControlCode);

        [DllImport("advapi32.dll")]
        private static extern uint EnableTraceEx2(ulong TraceHandle, ref Guid ProviderId, uint ControlCode, byte Level, ulong MatchAnyKeyword, ulong MatchAllKeyword, uint Timeout, IntPtr EnableParameters);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern ulong OpenTraceW(ref EVENT_TRACE_LOGFILEW Logfile);

        [DllImport("advapi32.dll")]
        private static extern uint ProcessTrace(ulong[] HandleArray, uint HandleCount, IntPtr StartTime, IntPtr EndTime);

        [DllImport("advapi32.dll")]
        private static extern uint CloseTrace(ulong TraceHandle);

        private ulong _sessionHandle = 0;
        private ulong _traceHandle = 0;
        private Thread _thread;
        private volatile bool _running = false;
        private EventRecordCallback _keepAliveDelegate;
        private readonly HashSet<int> _trackedPids;
        private readonly Action<string, string> _onEvent;

        public bool IsActive { get; private set; }

        public RealtimeKernelEtwSession(HashSet<int> trackedPids, Action<string, string> onEvent)
        {
            _trackedPids = trackedPids;
            _onEvent = onEvent;
        }

        public bool Start()
        {
            if (!UninstallerUtil.IsAdministrator()) return false;
            try
            {
                StopPrevious();
                EVENT_TRACE_PROPERTIES props = CreateProps();
                uint res = StartTraceW(out _sessionHandle, SESSION_NAME, ref props);
                if (res != 0) return false;

                Guid fGuid = KernelFileProvider;
                Guid rGuid = KernelRegProvider;
                EnableTraceEx2(_sessionHandle, ref fGuid, EVENT_CONTROL_CODE_ENABLE_PROVIDER, TRACE_LEVEL_INFORMATION, 0x10UL | 0x20UL | 0x1000UL, 0, 0, IntPtr.Zero);
                EnableTraceEx2(_sessionHandle, ref rGuid, EVENT_CONTROL_CODE_ENABLE_PROVIDER, TRACE_LEVEL_INFORMATION, 0xFFFFFFFFUL, 0, 0, IntPtr.Zero);

                _keepAliveDelegate = new EventRecordCallback(OnEventRecord);
                var log = new EVENT_TRACE_LOGFILEW();
                log.LoggerName = SESSION_NAME;
                log.ProcessTraceMode = PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_EVENT_RECORD;
                log.EventRecordCallback = _keepAliveDelegate;

                _traceHandle = OpenTraceW(ref log);
                if (_traceHandle == ulong.MaxValue || _traceHandle == 0)
                {
                    Dispose();
                    return false;
                }

                _running = true;
                IsActive = true;
                _thread = new Thread(delegate()
                {
                    try
                    {
                        ProcessTrace(new ulong[] { _traceHandle }, 1, IntPtr.Zero, IntPtr.Zero);
                    }
                    catch { }
                });
                _thread.IsBackground = true;
                _thread.Start();
                return true;
            }
            catch
            {
                Dispose();
                return false;
            }
        }

        private void OnEventRecord(ref EVENT_RECORD rec)
        {
            if (!_running) return;
            try
            {
                int pid = (int)rec.EventHeader.ProcessId;
                bool tracked = false;
                lock (_trackedPids) { tracked = _trackedPids.Contains(pid); }
                if (!tracked || rec.UserData == IntPtr.Zero || rec.UserDataLength < 8) return;

                string extracted = ExtractUnicodePath(rec.UserData, rec.UserDataLength);
                if (string.IsNullOrEmpty(extracted)) return;

                if (rec.EventHeader.ProviderId == KernelFileProvider)
                {
                    _onEvent("ETW-File", extracted);
                }
                else if (rec.EventHeader.ProviderId == KernelRegProvider)
                {
                    _onEvent("ETW-Reg", extracted);
                }
            }
            catch { }
        }

        private static string ExtractUnicodePath(IntPtr ptr, ushort len)
        {
            try
            {
                int max = Math.Min((int)len, 512);
                byte[] buf = new byte[max];
                Marshal.Copy(ptr, buf, 0, max);
                // Tìm chuỗi UTF-16LE dài hợp lệ chứa '\'
                int bestStart = -1;
                int bestLen = 0;
                int curStart = -1;
                for (int i = 0; i + 1 < max; i += 2)
                {
                    char ch = (char)(buf[i] | (buf[i + 1] << 8));
                    bool valid = (ch >= 32 && ch <= 126) || (ch >= 0x00C0 && ch <= 0x1EF9);
                    if (valid)
                    {
                        if (curStart < 0) curStart = i;
                    }
                    else
                    {
                        if (curStart >= 0 && (i - curStart) > bestLen)
                        {
                            bestStart = curStart;
                            bestLen = i - curStart;
                        }
                        curStart = -1;
                    }
                }
                if (curStart >= 0 && (max - curStart) > bestLen)
                {
                    bestStart = curStart;
                    bestLen = max - curStart;
                }
                if (bestStart >= 0 && bestLen >= 12)
                {
                    string s = Encoding.Unicode.GetString(buf, bestStart, bestLen).Trim('\0', ' ');
                    if (s.Contains("\\")) return s;
                }
            }
            catch { }
            return "";
        }

        private static EVENT_TRACE_PROPERTIES CreateProps()
        {
            var props = new EVENT_TRACE_PROPERTIES();
            props.Wnode.BufferSize = (uint)Marshal.SizeOf(typeof(EVENT_TRACE_PROPERTIES));
            props.Wnode.Guid = Guid.NewGuid();
            props.Wnode.ClientContext = 1;
            props.Wnode.Flags = WNODE_FLAG_TRACED_GUID;
            props.BufferSize = 64;
            props.MinimumBuffers = 4;
            props.MaximumBuffers = 32;
            props.LogFileMode = EVENT_TRACE_REAL_TIME_MODE;
            props.LoggerNameOffset = (uint)Marshal.OffsetOf(typeof(EVENT_TRACE_PROPERTIES), "LoggerName");
            return props;
        }

        private static void StopPrevious()
        {
            try
            {
                var p = CreateProps();
                ControlTraceW(0, SESSION_NAME, ref p, 1);
            }
            catch { }
        }

        public void Dispose()
        {
            _running = false;
            IsActive = false;
            try { if (_traceHandle != 0) CloseTrace(_traceHandle); } catch { }
            _traceHandle = 0;
            try
            {
                if (_sessionHandle != 0)
                {
                    var p = CreateProps();
                    ControlTraceW(_sessionHandle, SESSION_NAME, ref p, 1);
                }
            }
            catch { }
            _sessionHandle = 0;
        }
    }

    public class InstallMonitorSession : IDisposable
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll")]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr hObject);

        private IntPtr _jobHandle = IntPtr.Zero;
        private RealtimeKernelEtwSession _etw;
        private InstallSnapshotState _before;
        private Process _rootProc;
        private readonly HashSet<int> _trackedPids = new HashSet<int>();
        private readonly List<string> _etwPaths = new List<string>();
        private readonly List<string> _etwRegs = new List<string>();
        private readonly HashSet<string> _etwSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public string ModeDescription { get; private set; }
        public bool IsRunning { get; private set; }
        public string InstallerPath { get; private set; }

        public bool StartInstaller(string installerPath, bool preferEtw, Action<string> onLiveLog)
        {
            InstallerPath = installerPath;
            _before = CaptureSnapshot();

            _jobHandle = CreateJobObject(IntPtr.Zero, null);
            var psi = new ProcessStartInfo(installerPath);
            psi.UseShellExecute = true;
            _rootProc = Process.Start(psi);
            if (_rootProc == null) return false;

            lock (_trackedPids) { _trackedPids.Add(_rootProc.Id); }
            if (_jobHandle != IntPtr.Zero && _jobHandle != new IntPtr(-1))
            {
                try { AssignProcessToJobObject(_jobHandle, _rootProc.Handle); } catch { }
            }

            bool etwStarted = false;
            if (preferEtw && UninstallerUtil.IsAdministrator())
            {
                _etw = new RealtimeKernelEtwSession(_trackedPids, delegate(string kind, string path)
                {
                    lock (_etwSeen)
                    {
                        if (_etwSeen.Add(kind + "|" + path))
                        {
                            if (kind == "ETW-File") _etwPaths.Add(path);
                            else _etwRegs.Add(path);
                            if (onLiveLog != null && _etwSeen.Count <= 300)
                                onLiveLog("[" + kind + "] " + path);
                        }
                    }
                });
                etwStarted = _etw.Start();
            }

            ModeDescription = etwStarted
                ? "Kernel ETW Realtime + Job Object + Snapshot Diff"
                : "Job Object + Snapshot Diff (Fallback An toàn)";
            IsRunning = true;
            if (onLiveLog != null) onLiveLog("Đang giám sát (" + ModeDescription + ") PID=" + _rootProc.Id);
            return true;
        }

        public void RefreshTrackedChildProcesses()
        {
            if (_rootProc == null) return;
            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.StartTime >= _before.CapturedAt.AddSeconds(-2))
                        {
                            lock (_trackedPids) { _trackedPids.Add(p.Id); }
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        public UninstallTemplate StopAndBuildTemplate(string appName, out List<RemnantItem> capturedItems)
        {
            IsRunning = false;
            capturedItems = new List<RemnantItem>();
            if (_etw != null) { _etw.Dispose(); _etw = null; }

            var after = CaptureSnapshot();
            var tpl = new UninstallTemplate();
            tpl.AppNamePattern = string.IsNullOrEmpty(appName) ? Path.GetFileNameWithoutExtension(InstallerPath) : appName;
            tpl.Source = "Monitor (" + ModeDescription + ")";

            foreach (string d in after.Directories)
            {
                if (!_before.Directories.Contains(d))
                {
                    tpl.FolderPatterns.Add(d);
                    capturedItems.Add(new RemnantItem
                    {
                        Kind = "Folder",
                        Path = d,
                        Detail = "Thư mục mới phát sinh khi cài đặt",
                        ConfidenceScore = 98,
                        ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(98),
                        SizeBytes = UninstallerUtil.GetDirectorySizeSafe(d, 500),
                        Checked = true
                    });
                }
            }

            foreach (string rk in after.RegistryKeys)
            {
                if (!_before.RegistryKeys.Contains(rk))
                {
                    tpl.RegistryKeys.Add(rk);
                    capturedItems.Add(new RemnantItem
                    {
                        Kind = "RegistryKey",
                        Path = rk,
                        Detail = "Khóa Registry mới phát sinh",
                        ConfidenceScore = 98,
                        ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(98),
                        Checked = true
                    });
                }
            }

            foreach (string sv in after.Services)
            {
                if (!_before.Services.Contains(sv))
                {
                    tpl.ServiceNames.Add(sv);
                    capturedItems.Add(new RemnantItem
                    {
                        Kind = "Service",
                        Path = sv,
                        Detail = "Service / Driver mới phát sinh",
                        ConfidenceScore = 99,
                        ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(99),
                        Checked = true
                    });
                }
            }

            // Bổ sung đường dẫn từ ETW nếu có folder chứa file thực tế chưa nằm trong Snapshot
            lock (_etwSeen)
            {
                foreach (string ep in _etwPaths)
                {
                    if (ep.StartsWith("\\Device\\HarddiskVolume", StringComparison.OrdinalIgnoreCase)) continue;
                    if (File.Exists(ep) || Directory.Exists(ep))
                    {
                        string dir = Directory.Exists(ep) ? ep : Path.GetDirectoryName(ep);
                        if (!string.IsNullOrEmpty(dir) && !tpl.FolderPatterns.Contains(dir) &&
                            !dir.ToLower().Contains("\\windows\\") && !dir.ToLower().Contains("\\temp\\"))
                        {
                            tpl.FolderPatterns.Add(dir);
                        }
                    }
                }
            }

            InstallMonitorEngine.SaveTemplate(tpl);
            Dispose();
            return tpl;
        }

        private static InstallSnapshotState CaptureSnapshot()
        {
            var st = new InstallSnapshotState();
            string[] roots = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            };

            foreach (string r in roots)
            {
                if (string.IsNullOrEmpty(r) || !Directory.Exists(r)) continue;
                try
                {
                    foreach (string sub in Directory.GetDirectories(r))
                        st.Directories.Add(sub);
                }
                catch { }
            }

            SnapshotRegSubkeys(Registry.LocalMachine, "HKLM", @"SOFTWARE", st.RegistryKeys);
            SnapshotRegSubkeys(Registry.LocalMachine, "HKLM", @"SOFTWARE\WOW6432Node", st.RegistryKeys);
            SnapshotRegSubkeys(Registry.CurrentUser, "HKCU", @"Software", st.RegistryKeys);
            SnapshotRegSubkeys(Registry.LocalMachine, "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", st.RegistryKeys);
            SnapshotRegSubkeys(Registry.LocalMachine, "HKLM", @"SYSTEM\CurrentControlSet\Services", st.Services);
            return st;
        }

        private static void SnapshotRegSubkeys(RegistryKey baseKey, string prefix, string path, HashSet<string> target)
        {
            try
            {
                using (var k = baseKey.OpenSubKey(path))
                {
                    if (k == null) return;
                    foreach (string sub in k.GetSubKeyNames())
                    {
                        if (prefix == "HKLM" && path.EndsWith("Services")) target.Add(sub);
                        else target.Add(prefix + "\\" + path + "\\" + sub);
                    }
                }
            }
            catch { }
        }

        public void Dispose()
        {
            if (_etw != null) { _etw.Dispose(); _etw = null; }
            if (_jobHandle != IntPtr.Zero && _jobHandle != new IntPtr(-1))
            {
                try { CloseHandle(_jobHandle); } catch { }
                _jobHandle = IntPtr.Zero;
            }
        }
    }

    public static class InstallMonitorEngine
    {
        private static readonly HashSet<string> ProtectedSystemFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft", "Windows", "Windows NT", "WindowsApps", "Common Files", "Internet Explorer",
            "Windows Defender", "WindowsPowerShell", "Reference Assemblies", "MSBuild", "dotnet",
            "Intel", "AMD", "NVIDIA Corporation", "Realtek", "Packages", "Temp", "Google", "Mozilla",
            "DriverChecker", "Package Cache", "USOPrivate", "USOShared"
        };

        public static void EnsureBuiltInTemplates()
        {
            try
            {
                string marker = Path.Combine(UninstallerUtil.TemplatesRoot, "_seeded_v2.flag");
                if (File.Exists(marker)) return;

                var presets = new List<UninstallTemplate>();

                var kms = new UninstallTemplate
                {
                    TemplateId = "builtin_kmspico",
                    AppNamePattern = "KMSpico",
                    PublisherPattern = "TeamDaz",
                    Source = "Built-in"
                };
                kms.FolderPatterns.Add(@"%ProgramFiles%\KMSpico");
                kms.FolderPatterns.Add(@"%ProgramData%\KMSpico");
                kms.ServiceNames.Add("Service KMSELDI");
                kms.TaskPatterns.Add("AutoPico");
                presets.Add(kms);

                var seg = new UninstallTemplate
                {
                    TemplateId = "builtin_segurazo",
                    AppNamePattern = "Segurazo",
                    PublisherPattern = "Digital Communications",
                    Source = "Built-in"
                };
                seg.FolderPatterns.Add(@"%ProgramFiles(x86)%\Segurazo");
                seg.FolderPatterns.Add(@"%ProgramData%\Segurazo");
                seg.ServiceNames.Add("SegurazoSvc");
                seg.ServiceNames.Add("SegurazoKD");
                seg.ServiceNames.Add("SegurazoIC");
                presets.Add(seg);

                var rav = new UninstallTemplate
                {
                    TemplateId = "builtin_rav",
                    AppNamePattern = "RAV Endpoint",
                    PublisherPattern = "ReasonLabs",
                    Source = "Built-in"
                };
                rav.FolderPatterns.Add(@"%ProgramFiles%\RAV Endpoint Protection");
                rav.FolderPatterns.Add(@"%ProgramData%\ReasonLabs");
                rav.ServiceNames.Add("rsProtectedSvc");
                rav.ServiceNames.Add("rsEngineSvc");
                presets.Add(rav);

                var iobit = new UninstallTemplate
                {
                    TemplateId = "builtin_driverbooster",
                    AppNamePattern = "Driver Booster",
                    PublisherPattern = "IObit",
                    Source = "Built-in"
                };
                iobit.FolderPatterns.Add(@"%ProgramFiles(x86)%\IObit\Driver Booster");
                iobit.FolderPatterns.Add(@"%AppData%\IObit\Driver Booster");
                iobit.ServiceNames.Add("DriverBoosterService");
                presets.Add(iobit);

                // Bản khuôn App rác hãng Mainboard (ASUS / Gigabyte / MSI / ASRock)
                var asusAc = new UninstallTemplate
                {
                    TemplateId = "builtin_asus_armoury",
                    AppNamePattern = "Armoury Crate",
                    PublisherPattern = "ASUS",
                    Source = "Built-in (Mainboard)"
                };
                asusAc.FolderPatterns.Add(@"%ProgramFiles%\ASUS\Armoury Crate");
                asusAc.FolderPatterns.Add(@"%ProgramFiles(x86)%\ASUS\Armoury Device");
                asusAc.FolderPatterns.Add(@"%ProgramFiles(x86)%\LightingService");
                asusAc.FolderPatterns.Add(@"%ProgramData%\ASUS");
                asusAc.ServiceNames.Add("ArmouryCrateService");
                asusAc.ServiceNames.Add("ArmouryCrateControlInterface");
                asusAc.ServiceNames.Add("AsusCertService");
                asusAc.ServiceNames.Add("LightingService");
                asusAc.ServiceNames.Add("ASUSOptimization");
                asusAc.ServiceNames.Add("AsIO3");
                presets.Add(asusAc);

                var gbtCc = new UninstallTemplate
                {
                    TemplateId = "builtin_gigabyte_gcc",
                    AppNamePattern = "Gigabyte Control Center",
                    PublisherPattern = "GIGABYTE",
                    Source = "Built-in (Mainboard)"
                };
                gbtCc.FolderPatterns.Add(@"%ProgramFiles%\GIGABYTE\Control Center");
                gbtCc.FolderPatterns.Add(@"%ProgramFiles(x86)%\GIGABYTE\AppCenter");
                gbtCc.FolderPatterns.Add(@"%ProgramData%\GIGABYTE");
                gbtCc.ServiceNames.Add("GBT_Service");
                gbtCc.ServiceNames.Add("GIGABYTE Update Service");
                gbtCc.ServiceNames.Add("gdrv2");
                gbtCc.ServiceNames.Add("gdrv3");
                presets.Add(gbtCc);

                var msiCc = new UninstallTemplate
                {
                    TemplateId = "builtin_msi_center",
                    AppNamePattern = "MSI Center",
                    PublisherPattern = "Micro-Star",
                    Source = "Built-in (Mainboard)"
                };
                msiCc.FolderPatterns.Add(@"%ProgramFiles(x86)%\MSI");
                msiCc.FolderPatterns.Add(@"%ProgramFiles%\MSI");
                msiCc.FolderPatterns.Add(@"%ProgramData%\MSI");
                msiCc.ServiceNames.Add("MSI_Center_Service");
                msiCc.ServiceNames.Add("MSI_Central_Service");
                msiCc.ServiceNames.Add("Mystic_Light_Service");
                msiCc.ServiceNames.Add("NTIOLib_X64");
                msiCc.ServiceNames.Add("RTCore64");
                presets.Add(msiCc);

                var asrock = new UninstallTemplate
                {
                    TemplateId = "builtin_asrock_util",
                    AppNamePattern = "ASRock",
                    PublisherPattern = "ASRock",
                    Source = "Built-in (Mainboard)"
                };
                asrock.FolderPatterns.Add(@"%ProgramFiles(x86)%\ASRock Utility");
                asrock.FolderPatterns.Add(@"%ProgramData%\ASRock");
                asrock.ServiceNames.Add("AsrPolychromeRGB");
                asrock.ServiceNames.Add("ASRockAutoDriverInstaller");
                presets.Add(asrock);

                foreach (var t in presets) SaveTemplate(t);
                File.WriteAllText(marker, DateTime.Now.ToString("o"));
            }
            catch { }
        }

        public static void SaveTemplate(UninstallTemplate tpl)
        {
            if (tpl == null) return;
            try
            {
                string file = Path.Combine(UninstallerUtil.TemplatesRoot, UninstallerUtil.SanitizeName(tpl.AppNamePattern) + "_" + tpl.TemplateId + ".template");
                var lines = new List<string>();
                lines.Add("ID|" + tpl.TemplateId);
                lines.Add("NAME|" + tpl.AppNamePattern);
                lines.Add("PUB|" + tpl.PublisherPattern);
                lines.Add("SRC|" + tpl.Source);
                lines.Add("DATE|" + tpl.CreatedAt);
                foreach (string f in tpl.FolderPatterns.Distinct(StringComparer.OrdinalIgnoreCase)) lines.Add("DIR|" + f);
                foreach (string r in tpl.RegistryKeys.Distinct(StringComparer.OrdinalIgnoreCase)) lines.Add("REG|" + r);
                foreach (string s in tpl.ServiceNames.Distinct(StringComparer.OrdinalIgnoreCase)) lines.Add("SVC|" + s);
                foreach (string t in tpl.TaskPatterns.Distinct(StringComparer.OrdinalIgnoreCase)) lines.Add("TSK|" + t);
                foreach (string p in tpl.ProcessNames.Distinct(StringComparer.OrdinalIgnoreCase)) lines.Add("PRC|" + p);
                File.WriteAllLines(file, lines.ToArray(), Encoding.UTF8);
            }
            catch { }
        }

        public static List<UninstallTemplate> LoadAllTemplates()
        {
            EnsureBuiltInTemplates();
            var list = new List<UninstallTemplate>();
            try
            {
                foreach (string f in Directory.GetFiles(UninstallerUtil.TemplatesRoot, "*.template"))
                {
                    try
                    {
                        var t = new UninstallTemplate();
                        foreach (string raw in File.ReadAllLines(f, Encoding.UTF8))
                        {
                            int sep = raw.IndexOf('|');
                            if (sep <= 0) continue;
                            string k = raw.Substring(0, sep);
                            string v = raw.Substring(sep + 1);
                            if (k == "ID") t.TemplateId = v;
                            else if (k == "NAME") t.AppNamePattern = v;
                            else if (k == "PUB") t.PublisherPattern = v;
                            else if (k == "SRC") t.Source = v;
                            else if (k == "DATE") t.CreatedAt = v;
                            else if (k == "DIR") t.FolderPatterns.Add(v);
                            else if (k == "REG") t.RegistryKeys.Add(v);
                            else if (k == "SVC") t.ServiceNames.Add(v);
                            else if (k == "TSK") t.TaskPatterns.Add(v);
                            else if (k == "PRC") t.ProcessNames.Add(v);
                        }
                        if (!string.IsNullOrEmpty(t.AppNamePattern)) list.Add(t);
                    }
                    catch { }
                }
            }
            catch { }
            return list;
        }

        public static UninstallTemplate FindMatchingTemplate(string appName, string publisher, List<UninstallTemplate> templates)
        {
            if (templates == null || string.IsNullOrEmpty(appName)) return null;
            string al = appName.ToLower();
            foreach (var t in templates)
            {
                string pat = (t.AppNamePattern ?? "").ToLower();
                if (pat.Length >= 3 && (al.Contains(pat) || pat.Contains(al))) return t;
            }
            return null;
        }

        public static List<RemnantItem> ScanRemnantsForApp(InstalledAppEntry app, MftSessionCache mftCache)
        {
            var remnants = new List<RemnantItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var templates = LoadAllTemplates();
            var tpl = FindMatchingTemplate(app.Name, app.Publisher, templates);
            var kws = CrapwareBuster.BuildAppKeywords(app, null);

            // 1. Khớp Bản khuôn gỡ nhanh (nếu có)
            if (tpl != null)
            {
                foreach (string rawDir in tpl.FolderPatterns)
                {
                    string d = Environment.ExpandEnvironmentVariables(rawDir);
                    if (Directory.Exists(d) && seen.Add("FS|" + d))
                    {
                        remnants.Add(CreateFsRemnant(d, true, 98, "Từ Bản khuôn gỡ nhanh: " + tpl.AppNamePattern));
                    }
                }
                foreach (string rk in tpl.RegistryKeys)
                {
                    if (RegistryKeyExists(rk) && seen.Add("REG|" + rk))
                    {
                        remnants.Add(new RemnantItem
                        {
                            Kind = "RegistryKey",
                            Path = rk,
                            Detail = "Khóa Registry trong Bản khuôn",
                            ConfidenceScore = 98,
                            ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(98),
                            Checked = true
                        });
                    }
                }
            }

            // 2. Thư mục cài đặt chính & khóa Registry Uninstall
            if (!string.IsNullOrEmpty(app.InstallLocation) && Directory.Exists(app.InstallLocation) && seen.Add("FS|" + app.InstallLocation))
            {
                remnants.Add(CreateFsRemnant(app.InstallLocation, true, 99, "Thư mục cài đặt gốc của ứng dụng"));
            }
            if (!string.IsNullOrEmpty(app.RegistryKeyPath) && RegistryKeyExists(app.RegistryKeyPath) && seen.Add("REG|" + app.RegistryKeyPath))
            {
                remnants.Add(new RemnantItem
                {
                    Kind = "RegistryKey",
                    Path = app.RegistryKeyPath,
                    Detail = "Khóa đăng ký Uninstall trong Registry",
                    ConfidenceScore = 99,
                    ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(99),
                    Checked = true,
                    IsOfflineHive = app.IsOfflineHive
                });
            }

            // 3. Quét thư mục tàn dư trong $MFT cache & AppData/ProgramData
            if (mftCache != null && kws.Count > 0)
            {
                foreach (string path in MftFastScanner.SearchPathsByKeywords(mftCache, kws.ToArray(), true, 60))
                {
                    if (IsUnsafeSystemPath(path)) continue;
                    if (!seen.Add("FS|" + path)) continue;
                    int score = ScorePathConfidence(path, app.Name, app.Publisher);
                    if (score >= 45)
                        remnants.Add(CreateFsRemnant(path, true, score, "Phát hiện qua NTFS $MFT / Chỉ mục"));
                }
            }

            // Kiểm tra trực tiếp các thư mục phổ biến
            string[] commonParents = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs)
            };
            foreach (string parent in commonParents)
            {
                if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) continue;
                try
                {
                    foreach (string sub in Directory.GetDirectories(parent))
                    {
                        if (IsUnsafeSystemPath(sub)) continue;
                        string fn = Path.GetFileName(sub).ToLower();
                        foreach (string kw in kws)
                        {
                            if (kw.Length >= 4 && fn.Contains(kw) && seen.Add("FS|" + sub))
                            {
                                int score = ScorePathConfidence(sub, app.Name, app.Publisher);
                                remnants.Add(CreateFsRemnant(sub, true, score, "Tàn dư cấu hình / cache trong hệ thống"));
                                break;
                            }
                        }
                    }
                }
                catch { }
            }

            // 4. Quét Registry tàn dư HKLM / HKCU / Run / AppPaths
            ScanRegistryRemnants(kws, app.Name, remnants, seen);

            // 5. Quét Service, Driver nhân & Scheduled Task
            foreach (var stItem in CrapwareBuster.FindMatchingServicesAndTasks(app, tpl != null ? tpl.ServiceNames.ToArray() : null))
            {
                if (seen.Add(stItem.Kind + "|" + stItem.Path))
                    remnants.Add(stItem);
            }

            // 6. Kiểm tra File Lock qua Restart Manager cho thư mục tin cậy cao
            foreach (var r in remnants)
            {
                if ((r.Kind == "Folder" || r.Kind == "File") && r.ConfidenceScore >= 80)
                {
                    List<int> pids;
                    var procs = RestartManagerHelper.FindLockingProcesses(r.Path, out pids);
                    if (procs.Count > 0)
                    {
                        r.IsLocked = true;
                        r.LockingProcesses = string.Join(", ", procs.ToArray());
                        r.Detail += " [Đang bị khóa: " + r.LockingProcesses + "]";
                    }
                }
            }

            return remnants.OrderByDescending(x => x.ConfidenceScore).ThenBy(x => x.Kind).ToList();
        }

        public static List<RemnantItem> ScanOrphanRemnants(List<InstalledAppEntry> installedApps)
        {
            var orphans = new List<RemnantItem>();
            var activeTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var app in installedApps)
            {
                if (app.SourceType == "Registry Ghost") continue;
                if (!string.IsNullOrEmpty(app.InstallLocation))
                    activeTokens.Add(Path.GetFileName(app.InstallLocation.TrimEnd('\\')));
                foreach (string tok in CrapwareBuster.BuildAppKeywords(app, null))
                    activeTokens.Add(tok);
            }

            string[] probeRoots = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            };

            foreach (string root in probeRoots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                try
                {
                    foreach (string dir in Directory.GetDirectories(root))
                    {
                        string name = Path.GetFileName(dir);
                        if (ProtectedSystemFolders.Contains(name)) continue;
                        if (name.StartsWith("Windows", StringComparison.OrdinalIgnoreCase) || name.StartsWith(".")) continue;

                        string lower = name.ToLower();
                        bool hasActiveApp = false;
                        foreach (string tok in activeTokens)
                        {
                            if (tok.Length >= 4 && (lower.Contains(tok) || tok.Contains(lower)))
                            {
                                hasActiveApp = true;
                                break;
                            }
                        }

                        if (!hasActiveApp)
                        {
                            long bytes = UninstallerUtil.GetDirectorySizeSafe(dir, 300);
                            if (bytes > 0)
                            {
                                orphans.Add(new RemnantItem
                                {
                                    Kind = "Folder",
                                    Path = dir,
                                    Detail = "Thư mục mồ côi (không khớp phần mềm nào đang cài)",
                                    ConfidenceScore = root.Contains("Program Files") ? 72 : 62,
                                    ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(root.Contains("Program Files") ? 72 : 62),
                                    SizeBytes = bytes,
                                    Checked = false
                                });
                            }
                        }
                    }
                }
                catch { }
            }

            return orphans.OrderByDescending(x => x.SizeBytes).Take(120).ToList();
        }

        private static RemnantItem CreateFsRemnant(string path, bool isDir, int score, string detail)
        {
            long sz = isDir ? UninstallerUtil.GetDirectorySizeSafe(path, 500) : (File.Exists(path) ? new FileInfo(path).Length : 0);
            return new RemnantItem
            {
                Kind = isDir ? "Folder" : "File",
                Path = path,
                Detail = detail,
                ConfidenceScore = score,
                ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(score),
                SizeBytes = sz,
                Checked = (score >= 78)
            };
        }

        private static void ScanRegistryRemnants(List<string> kws, string appName, List<RemnantItem> remnants, HashSet<string> seen)
        {
            var targets = new[]
            {
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM", @"SOFTWARE"),
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM", @"SOFTWARE\WOW6432Node"),
                Tuple.Create(RegistryHive.CurrentUser, RegistryView.Default, "HKCU", @"Software")
            };

            foreach (var t in targets)
            {
                try
                {
                    using (var baseK = RegistryKey.OpenBaseKey(t.Item1, t.Item2))
                    using (var root = baseK.OpenSubKey(t.Item4))
                    {
                        if (root == null) continue;
                        foreach (string sub in root.GetSubKeyNames())
                        {
                            string sl = sub.ToLower();
                            if (sl == "microsoft" || sl == "classes" || sl == "policies" || sl == "clients" || sl == "wow6432node" || sl == "driverchecker") continue;
                            foreach (string kw in kws)
                            {
                                if (kw.Length >= 4 && sl.Contains(kw))
                                {
                                    string full = t.Item3 + "\\" + t.Item4 + "\\" + sub;
                                    if (seen.Add("REG|" + full))
                                    {
                                        int score = string.Equals(sl, (appName ?? "").ToLower()) ? 95 : 82;
                                        remnants.Add(new RemnantItem
                                        {
                                            Kind = "RegistryKey",
                                            Path = full,
                                            Detail = "Khóa cấu hình ứng dụng trong Registry",
                                            ConfidenceScore = score,
                                            ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(score),
                                            Checked = score >= 80
                                        });
                                    }
                                    break;
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            // Run / RunOnce Startup entries
            string[] runPaths = new string[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce"
            };
            foreach (string rp in runPaths)
            {
                CheckRunValues(RegistryHive.LocalMachine, "HKLM", rp, kws, remnants, seen);
                CheckRunValues(RegistryHive.CurrentUser, "HKCU", rp, kws, remnants, seen);
            }
        }

        private static void CheckRunValues(RegistryHive hive, string shortHive, string subPath, List<string> kws, List<RemnantItem> remnants, HashSet<string> seen)
        {
            try
            {
                using (var baseK = RegistryKey.OpenBaseKey(hive, RegistryView.Default))
                using (var k = baseK.OpenSubKey(subPath))
                {
                    if (k == null) return;
                    foreach (string valName in k.GetValueNames())
                    {
                        string data = (k.GetValue(valName) ?? "").ToString();
                        string comb = (valName + " " + data).ToLower();
                        foreach (string kw in kws)
                        {
                            if (kw.Length >= 4 && comb.Contains(kw))
                            {
                                string full = shortHive + "\\" + subPath + "|" + valName;
                                if (seen.Add("REGV|" + full))
                                {
                                    remnants.Add(new RemnantItem
                                    {
                                        Kind = "RegistryValue",
                                        Path = full,
                                        Detail = "Giá trị tự khởi động cùng Windows: " + valName + " = " + data,
                                        ConfidenceScore = 93,
                                        ConfidenceLabel = UninstallerUtil.ConfidenceFromScore(93),
                                        Checked = true
                                    });
                                }
                                break;
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private static bool RegistryKeyExists(string fullPath)
        {
            try
            {
                RegistryKey root;
                string sub;
                if (!CrapwareBuster.SplitRegistryPath(fullPath, out root, out sub)) return false;
                using (root)
                using (var k = root.OpenSubKey(sub))
                {
                    return k != null;
                }
            }
            catch { return false; }
        }

        private static int ScorePathConfidence(string path, string appName, string publisher)
        {
            string fn = Path.GetFileName(path.TrimEnd('\\')).ToLower();
            string al = (appName ?? "").ToLower();
            string pl = (publisher ?? "").ToLower();
            if (!string.IsNullOrEmpty(al) && (fn == al || al.Contains(fn))) return 92;
            if (path.ToLower().Contains("\\program files")) return 86;
            if (path.ToLower().Contains("\\appdata\\") || path.ToLower().Contains("\\programdata\\")) return 82;
            if (!string.IsNullOrEmpty(pl) && fn.Contains(pl)) return 64;
            return 52;
        }

        private static bool IsUnsafeSystemPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return true;
            string p = path.ToLower().TrimEnd('\\');
            if (p.Length <= 3) return true;
            if (p == @"c:\windows" || p.StartsWith(@"c:\windows\") || p.Contains("\\system32") || p.Contains("\\syswow64")) return true;
            if (p.EndsWith("\\program files") || p.EndsWith("\\program files (x86)") || p.EndsWith("\\programdata") ||
                p.EndsWith("\\appdata") || p.EndsWith("\\appdata\\local") || p.EndsWith("\\appdata\\roaming")) return true;
            string folder = Path.GetFileName(p);
            if (ProtectedSystemFolders.Contains(folder)) return true;
            return false;
        }
    }
}
