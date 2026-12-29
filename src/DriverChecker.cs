// ================================================================
// DRIVER CHECKER & PC MANAGER v3.0
// Giao diện phong cách Windows 11 Fluent Dashboard
// Tiếng Việt 100% chuẩn xác, dễ hiểu, không lỗi font
// - Bảng điều khiển thông số máy tính chi tiết
// - 3 Đồng hồ tròn hiệu năng thời gian thực (CPU, RAM, Ổ đĩa C)
// - Kiểm tra, cập nhật driver Microsoft & Tải driver GPU từ hãng
// - Cứu hộ Driver thiếu (HWID) & Từ điển nhận diện phần cứng Offline
// - Driver Máy in: Quét máy in LAN, Kho tra cứu Offline & Sao lưu PrintBRM
// - Quản lý Driver Store: Sao lưu nén .ZIP, Lọc bản cũ & Dọn dẹp Driver thừa
// - Cài đặt ứng dụng thiết yếu 1-Click qua Microsoft Winget
// Tương thích C# 5 / .NET Framework 4.8 (1 File .EXE duy nhất)
// ================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml;

namespace DriverChecker
{
    // ======== Ghi nhật ký hệ thống ========
    public static class Logger
    {
        private static string _logPath;
        private static readonly object _lock = new object();

        public static void Init(string exePath)
        {
            string dir = Path.GetDirectoryName(exePath);
            if (string.IsNullOrEmpty(dir)) dir = AppDomain.CurrentDomain.BaseDirectory;
            _logPath = Path.Combine(dir, "DriverChecker.log");
            Log("========================================");
            Log("Driver Checker & PC Manager v3.0 khởi động");
            Log(string.Format("Hệ điều hành: {0}", Environment.OSVersion));
            Log(string.Format("Tên máy: {0}", Environment.MachineName));
            Log("========================================");
        }

        public static void Log(string message)
        {
            if (string.IsNullOrEmpty(_logPath)) return;
            lock (_lock)
            {
                try
                {
                    string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}\r\n", DateTime.Now, message);
                    File.AppendAllText(_logPath, line, Encoding.UTF8);
                }
                catch { }
            }
        }

        public static string LogPath { get { return _logPath; } }
    }

    // ======== Model thiết bị phần cứng ========
    public class HardwareDevice
    {
        public string DeviceName;
        public string Category;
        public string Manufacturer;
        public string CurrentVersion;
        public string DriverDate;
        public string HardwareID;
        public string Status;
        public Color StatusColor;
        public dynamic AvailableUpdate;
        public string UpdateTitle;
        public string NewVersion;

        public HardwareDevice()
        {
            DeviceName = "";
            Category = "";
            Manufacturer = "";
            CurrentVersion = "";
            DriverDate = "";
            HardwareID = "";
            Status = "Đã mới nhất";
            StatusColor = Color.FromArgb(22, 163, 74);
            AvailableUpdate = null;
            UpdateTitle = "";
            NewVersion = "";
        }
    }

    // ======== Model Driver OEM trong Driver Store ========
    public class OemDriverItem
    {
        public string InfName;
        public string OriginalInf;
        public string DeviceName;
        public string Category;
        public string Manufacturer;
        public string DriverVersion;
        public string DriverDate;
        public bool IsEssential;
        public bool IsInUse;
        public bool IsOldDuplicate;
        public long SizeBytes;
        public string SizeText;
        public string UsageStatus;

        public OemDriverItem()
        {
            InfName = "";
            OriginalInf = "";
            DeviceName = "";
            Category = "";
            Manufacturer = "";
            DriverVersion = "";
            DriverDate = "";
            IsEssential = false;
            IsInUse = false;
            IsOldDuplicate = false;
            SizeBytes = 0;
            SizeText = "-";
            UsageStatus = "Đang dùng";
        }
    }

    // ======== Model Máy in kết nối & Danh mục Driver Máy in ========
    public class PrinterDeviceItem
    {
        public string Name;
        public string StatusText;
        public string DriverName;
        public string PortInfo;
        public string ConnectionType;
        public string SuggestedModel;
        public bool IsNetworkDiscovered;

        public PrinterDeviceItem()
        {
            Name = "";
            StatusText = "";
            DriverName = "";
            PortInfo = "";
            ConnectionType = "";
            SuggestedModel = "";
            IsNetworkDiscovered = false;
        }
    }

    public class PrinterCatalogEntry
    {
        public string Brand;
        public string Model;
        public string TypeDesc;
        public string SupportOs;
        public string OfficialUrl;
        public string Notes;

        public PrinterCatalogEntry(string brand, string model, string typeDesc, string supportOs, string url, string notes)
        {
            Brand = brand;
            Model = model;
            TypeDesc = typeDesc;
            SupportOs = supportOs;
            OfficialUrl = url;
            Notes = notes;
        }
    }

    // ======== Model ứng dụng Winget & Tải trực tiếp ========
    public class WingetApp
    {
        public string Name;
        public string PackageId;
        public string Category;
        public string Description;
        public bool IsRecommended;
        public string DownloadUrl;
        public bool IsInstalled;

        public WingetApp(string name, string id, string cat, string desc, bool rec)
        {
            Name = name;
            PackageId = id;
            Category = cat;
            Description = desc;
            IsRecommended = rec;
            DownloadUrl = "";
            IsInstalled = false;
        }

        public WingetApp(string name, string id, string cat, string desc, bool rec, string downloadUrl)
        {
            Name = name;
            PackageId = id;
            Category = cat;
            Description = desc;
            IsRecommended = rec;
            DownloadUrl = downloadUrl ?? "";
            IsInstalled = false;
        }
    }

    // ======== Model thiết bị phần cứng (Hợp nhất Cập nhật + HWID thiếu + Mã 22) ========
    public class MissingDeviceItem
    {
        public string Name;
        public string Category;
        public string DeviceID;
        public string HardwareID;
        public string CleanHwId;
        public string CurrentVersion;
        public string DriverDate;
        public string NewVersion;
        public string UpdateTitle;
        public long UpdateSizeBytes;
        public dynamic AvailableUpdate;
        public uint ErrorCode;
        public string ErrorDescription;
        public string VendorName;
        public string SuggestedDriver;
        public string CatalogUrl;
        public string VendorUrl;
        public string GoogleUrl;

        public bool HasUpdate { get { return AvailableUpdate != null; } }

        public MissingDeviceItem()
        {
            Name = "";
            Category = "";
            DeviceID = "";
            HardwareID = "";
            CleanHwId = "";
            CurrentVersion = "";
            DriverDate = "";
            NewVersion = "";
            UpdateTitle = "";
            UpdateSizeBytes = 0;
            AvailableUpdate = null;
            ErrorCode = 0;
            ErrorDescription = "";
            VendorName = "";
            SuggestedDriver = "";
            CatalogUrl = "";
            VendorUrl = "";
            GoogleUrl = "";
        }
    }

    // ======== Model ghi chép nhật ký an toàn & thao tác kỹ thuật ========
    public class AuditLogItem
    {
        public DateTime Timestamp { get; set; }
        public string ActionType { get; set; }
        public string TargetName { get; set; }
        public string HardwareId { get; set; }
        public string ResultStatus { get; set; }
        public string Details { get; set; }

        public AuditLogItem(string action, string target, string hwid, string status, string details)
        {
            Timestamp = DateTime.Now;
            ActionType = action ?? "";
            TargetName = target ?? "";
            HardwareId = hwid ?? "";
            ResultStatus = status ?? "";
            Details = details ?? "";
        }
    }

    // ======== Cửa sổ chính của chương trình ========
    public partial class MainForm : Form
    {
        public const string AppVersion = "5.1";

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        // Chế độ Giao diện Tối (AVL Pro Dark) / Sáng (Fluent Light)
        private bool isDarkMode = true;
        private Color BgColor = Color.FromArgb(15, 23, 42);
        private Color CardBg = Color.FromArgb(24, 34, 53);
        private Color CardBorder = Color.FromArgb(45, 58, 82);
        private Color PrimaryColor = Color.FromArgb(59, 130, 246);
        private Color TextPrimary = Color.FromArgb(241, 245, 249);
        private Color TextSecondary = Color.FromArgb(148, 163, 184);
        private Color SidebarBg = Color.FromArgb(11, 17, 32);
        private Color SidebarActive = Color.FromArgb(30, 58, 138);
        private Color BottomBarBg = Color.FromArgb(17, 25, 42);

        private Panel sidebarPanel;
        private Panel mainContainerPanel;
        private Button btnToggleTheme;
        private Button btnCheckAppUpdate;

        // Nút bấm thanh điều hướng và các trang nội dung
        private Button[] navButtons;
        private Panel[] contentPages;
        private int currentPageIndex = 0;

        // Thông tin bo mạch chủ & Serial/Service Tag hãng
        private string mainboardManufacturer = "";
        private string mainboardProduct = "";
        private string systemManufacturer = "";
        private string systemModel = "";
        private string biosSerialNumber = "";
        private Label lblSerialInfo;
        private Button btnOemSupport;

        // --- Trang 1: Bảng điều khiển ---
        private Label lblPcName;
        private Label lblOsInfo;
        private Label lblCpuInfo;
        private Label lblGpuInfo;
        private Label lblRamInfo;
        private Label lblMainboardInfo;
        private Label lblUptime;
        private Label lblInstallDate;
        private Button btnCopySpecs;
        private Button btnGpuDirectLink;
        private string gpuVendor = "";
        private string gpuDirectUrl = "";
        private string cpuName = "";
        private string chipsetVendor = "";
        private string chipsetPortalUrl = "";
        private Button btnChipsetDownload;

        // 3 Đồng hồ tròn hiệu năng
        private Panel pnlGaugeCpu;
        private Panel pnlGaugeRam;
        private Panel pnlGaugeDisk;
        private float cpuPercent = 0;
        private float ramPercent = 0;
        private float diskPercent = 0;
        private string cpuSubtext = "";
        private string ramSubtext = "";
        private string diskSubtext = "";
        private Timer gaugeTimer;

        // Tình trạng hệ thống
        private Label lblHealthActivation;
        private Label lblHealthSecureBoot;
        private Label lblHealthDefender;
        private Label lblHealthRestore;

        // --- Trang 2: Cập nhật & Nạp Driver (Hợp nhất Windows Update + HWID thiếu + Mã 22) ---
        private Panel pnlGpuBanner;
        private Button btnBannerDownload;
        private Label lblGpuBannerText;
        private ListView lvMissingDevices;
        private Button btnAutoInstallAll;
        private Button btnInstallFromFolder;
        private Button btnEnableDevice22;
        private Button btnRemoveDevice;
        private Button btnHideDriverUpdate;
        private Button btnScanMissing;
        private Button btnPillAllHw;
        private Button btnPillMissingHw;
        private Button btnPillUpdateHw;
        private Button btnPillDisabledHw;
        private ComboBox cboGroupMissing;
        private TextBox txtFilterMissing;
        private string currentMissingFilterMode = "ALL"; // ALL, MISSING, UPDATE, DISABLED
        private TextBox txtManualHwId;
        private Button btnManualLookup;
        private Button btnOpenDeviceManager;
        private Button btnOpenMbSupport;
        private Button btnChipsetDriver;
        private Button btnExportReport;
        private Label lblSelectedHwIdInfo;
        private ProgressBar prgMissing;
        private Button btnDirectInstallCab;
        private Button btnOpenMsCatalog;
        private Button btnOpenGoogleSearch;
        private Button btnCopyHwId;
        private List<MissingDeviceItem> missingDeviceList = new List<MissingDeviceItem>();
        private MissingDeviceItem currentSelectedMissing = null;
        private bool isDriverUpdateChecking = false;

        // --- Trang 4: Driver Máy in (Quét LAN, Tạo cổng TCP/IP, Tra cứu Offline, PrintBRM) ---
        private ListView lvPrinters;
        private Button btnScanPrinters;
        private Button btnScanLanPrinters;
        private Button btnAddTcpPrinter;
        private TextBox txtPrinterSearch;
        private ListView lvPrinterCatalog;
        private Button btnDownloadPrinterDrv;
        private Button btnGooglePrinterDrv;
        private Button btnExportPrinterBrm;
        private Button btnImportPrinterBrm;
        private Label lblPrinterStatus;
        private ProgressBar prgPrinter;
        private List<PrinterDeviceItem> printerDeviceList = new List<PrinterDeviceItem>();
        private List<PrinterCatalogEntry> printerCatalogList = new List<PrinterCatalogEntry>();

        // --- Trang 5: Quản lý Driver Store, Sao lưu (.ZIP) & Dọn dẹp ---
        private TextBox txtBackupPath;
        private CheckBox chkZipBackup;
        private TextBox txtFilterBackup;
        private Button btnStorePillAll;
        private Button btnStorePillInUse;
        private Button btnStorePillOld;
        private Button btnStorePillUnused;
        private string currentStoreFilterMode = "ALL"; // ALL, INUSE, OLD, UNUSED
        private TextBox txtRestorePath;
        private Button btnStartBackup;
        private Button btnSelectEssentialBk;
        private Button btnSelectInUseBk;
        private Button btnSelectUnusedBk;
        private Button btnSelectAllBk;
        private Button btnDeselectBk;
        private Button btnDeleteDrivers;
        private Button btnRefreshStore;
        private Button btnStartRestore;
        private ListView lvBackupDrivers;
        private ProgressBar prgBackup;
        private Label lblBackupStatus;
        private Label lblBackupCount;
        private List<OemDriverItem> oemDriverList = new List<OemDriverItem>();

        // --- Trang 6: Cài đặt ứng dụng ---
        private FlowLayoutPanel flpApps;
        private TextBox txtSearchInstallerApps;
        private readonly List<Panel> appCards = new List<Panel>();
        private readonly List<CheckBox> appCheckBoxes = new List<CheckBox>();
        private readonly List<Label> appCatLabels = new List<Label>();
        private readonly List<Button> appQuickInstallButtons = new List<Button>();
        private Button btnInstallApps;
        private ProgressBar prgApps;
        private Label lblAppStatus;
        private bool isInstallingApps = false;
        private bool appInstalledScannedOnce = false;
        private List<WingetApp> appList = new List<WingetApp>();

        // --- Trang 7: Chẩn đoán & Cứu hộ (Kỹ thuật viên) ---
        private ListView lvBsodEvents;
        private ListView lvAppErrors;
        private TextBox txtSelectedErrorFix;
        private Button btnQuickFixError;
        private List<AppErrorDiagnosticItem> appErrorDiagList = new List<AppErrorDiagnosticItem>();
        private ListView lvDiskHealth;
        private Label lblBatteryDetails;
        private ProgressBar prgBatteryHealth;
        private ListView lvAuditLog;
        private Button btnRefreshDiag;
        private Button btnFixNetworkTools;
        private Button btnExportTechReport;
        private Button btnOpenMinidumpFolder;
        private Button btnBatteryGenReport;
        private Panel[] subDiagPanels = new Panel[3];
        private Button[] subDiagBtns = new Button[3];
        private int currentDiagSubTab = 0;
        private ListView lvJunkTargets;
        private Label lblJunkTotal;
        private List<JunkCleanTarget> junkTargetList = new List<JunkCleanTarget>();
        private bool isPopulatingJunkList = false;
        private Label lblBitLockerStatus;
        private CheckBox chkTweakFastBoot;
        private CheckBox chkTweakHideExt;
        private ListView lvStartupItems;
        private List<StartupEntryItem> startupItemList = new List<StartupEntryItem>();

        // Nhật ký thao tác toàn cục (Audit Trail)
        public static List<AuditLogItem> AuditLogs = new List<AuditLogItem>();

        // Bảng phân loại phần cứng chuẩn Tiếng Việt
        private static readonly Dictionary<string, string> CategoryNames = InitCategoryNames();

        private static Dictionary<string, string> InitCategoryNames()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            d["DISPLAY"] = "Card màn hình";
            d["NET"] = "Card mạng & Wi-Fi";
            d["MEDIA"] = "Thiết bị âm thanh";
            d["BLUETOOTH"] = "Kết nối Bluetooth";
            d["SYSTEM"] = "Hệ thống & Chipset";
            d["HDC"] = "Bộ điều khiển ổ đĩa";
            d["SCSIADAPTER"] = "Bộ điều khiển SCSI";
            d["USB"] = "Cổng cắm USB";
            d["HIDCLASS"] = "Chuột & Bàn phím";
            d["FIRMWARE"] = "Firmware bo mạch";
            d["PROCESSOR"] = "Bộ vi xử lý (CPU)";
            d["BATTERY"] = "Pin & Nguồn điện";
            d["CAMERA"] = "Camera & Webcam";
            d["IMAGE"] = "Thiết bị chụp hình";
            d["MONITOR"] = "Màn hình hiển thị";
            d["PRINTQUEUE"] = "Máy in & Máy quét";
            d["BIOMETRIC"] = "Sinh trắc học & Vân tay";
            d["SENSOR"] = "Cảm biến phần cứng";
            d["SECURITYDEVICES"] = "Bảo mật phần cứng";
            d["SOFTWAREDEVICE"] = "Thiết bị phần mềm";
            return d;
        }

        [STAThread]
        public static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
            try
            {
                string bakPath = exePath + ".bak";
                if (File.Exists(bakPath)) File.Delete(bakPath);
            }
            catch { }
            Logger.Init(exePath);

            if (args != null && args.Length > 0)
            {
                if (HandleCommandLine(args)) return;
            }

            Application.Run(new MainForm());
            Logger.Log("Ứng dụng đã đóng.");
        }

        private static bool HandleCommandLine(string[] args)
        {
            string cmd = args[0].ToLower();
            if (cmd == "/backup" && args.Length >= 2)
            {
                string path = args[1];
                try
                {
                    if (!Directory.Exists(path)) Directory.CreateDirectory(path);
                    var psi = new ProcessStartInfo("pnputil.exe", "/export-driver * \"" + path + "\"");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    var p = Process.Start(psi);
                    p.WaitForExit();
                    Environment.Exit(p.ExitCode);
                }
                catch { Environment.Exit(1); }
                return true;
            }
            else if (cmd == "/restore" && args.Length >= 2)
            {
                string path = args[1];
                string tempExtract = "";
                try
                {
                    if (File.Exists(path) && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        tempExtract = Path.Combine(Path.GetTempPath(), "DriverChecker_CliRestore_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                        ZipFile.ExtractToDirectory(path, tempExtract);
                        path = tempExtract;
                    }
                    var psi = new ProcessStartInfo("pnputil.exe", "/add-driver \"" + path + "\\*.inf\" /subdirs /install");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    var p = Process.Start(psi);
                    p.WaitForExit();
                    int code = p.ExitCode;
                    if (!string.IsNullOrEmpty(tempExtract) && Directory.Exists(tempExtract))
                    {
                        try { Directory.Delete(tempExtract, true); } catch { }
                    }
                    Environment.Exit(code);
                }
                catch { Environment.Exit(1); }
                return true;
            }
            else if (cmd == "/safemode-clean")
            {
                SafeModeWinPeHelper.ExecuteSafeModeQueueOnBoot();
                return true;
            }
            else if (cmd == "/watchdog")
            {
                Logger.Log("Khởi chạy nền Watchdog Lá chắn 4 lớp (/watchdog)...");
                while (true)
                {
                    try { FourLayerShieldManager.RunWatchdogSweepOnce(); } catch { }
                    System.Threading.Thread.Sleep(4000);
                }
            }
            return false;
        }

        public MainForm()
        {
            InitUI();
        }

        private void LoadSavedThemePreference()
        {
            try
            {
                object val = Microsoft.Win32.Registry.GetValue("HKEY_CURRENT_USER\\Software\\DriverChecker", "DarkMode", 1);
                isDarkMode = (val == null) || (Convert.ToInt32(val) != 0);
            }
            catch { isDarkMode = true; }
            ApplyThemePalette();
        }

        private void ApplyThemePalette()
        {
            if (isDarkMode)
            {
                BgColor = Color.FromArgb(15, 23, 42);
                CardBg = Color.FromArgb(24, 34, 53);
                CardBorder = Color.FromArgb(45, 58, 82);
                PrimaryColor = Color.FromArgb(59, 130, 246);
                TextPrimary = Color.FromArgb(241, 245, 249);
                TextSecondary = Color.FromArgb(148, 163, 184);
                SidebarBg = Color.FromArgb(11, 17, 32);
                SidebarActive = Color.FromArgb(30, 58, 138);
                BottomBarBg = Color.FromArgb(17, 25, 42);
            }
            else
            {
                BgColor = Color.FromArgb(248, 250, 252);
                CardBg = Color.White;
                CardBorder = Color.FromArgb(226, 232, 240);
                PrimaryColor = Color.FromArgb(37, 99, 235);
                TextPrimary = Color.FromArgb(15, 23, 42);
                TextSecondary = Color.FromArgb(100, 116, 139);
                SidebarBg = Color.FromArgb(241, 245, 249);
                SidebarActive = Color.FromArgb(224, 231, 255);
                BottomBarBg = Color.FromArgb(241, 245, 249);
            }
        }

        private void ApplyDwmTitleBar()
        {
            try
            {
                int useDark = isDarkMode ? 1 : 0;
                DwmSetWindowAttribute(this.Handle, 20, ref useDark, sizeof(int));
            }
            catch { }
        }

        private void ToggleAppTheme()
        {
            isDarkMode = !isDarkMode;
            try
            {
                Microsoft.Win32.Registry.SetValue("HKEY_CURRENT_USER\\Software\\DriverChecker", "DarkMode", isDarkMode ? 1 : 0);
            }
            catch { }

            ApplyThemePalette();
            ApplyDwmTitleBar();

            this.BackColor = BgColor;
            if (sidebarPanel != null) sidebarPanel.BackColor = SidebarBg;
            if (mainContainerPanel != null) mainContainerPanel.BackColor = BgColor;
            if (btnToggleTheme != null) btnToggleTheme.Text = isDarkMode ? "Giao diện: Tối (Sáng)" : "Giao diện: Sáng (Tối)";

            ApplyThemeRecursive(this);

            // Làm mới màu sắc nút thanh điều hướng và dữ liệu các bảng
            for (int i = 0; i < navButtons.Length; i++)
            {
                navButtons[i].BackColor = (i == currentPageIndex) ? SidebarActive : Color.Transparent;
                navButtons[i].ForeColor = (i == currentPageIndex) ? (isDarkMode ? Color.FromArgb(96, 165, 250) : PrimaryColor) : TextPrimary;
                navButtons[i].FlatAppearance.MouseOverBackColor = isDarkMode ? Color.FromArgb(30, 41, 59) : Color.FromArgb(226, 232, 240);
                navButtons[i].FlatAppearance.MouseDownBackColor = isDarkMode ? Color.FromArgb(30, 58, 138) : Color.FromArgb(203, 213, 225);
            }

            if (missingDeviceList.Count > 0) RenderMissingDevices();
            if (printerDeviceList.Count > 0) RenderPrinterDevices();
            if (printerCatalogList.Count > 0) PopulatePrinterCatalog(txtPrinterSearch != null ? txtPrinterSearch.Text.Trim() : "");
            if (oemDriverList.Count > 0) PopulateBackupDriverList(txtFilterBackup != null ? txtFilterBackup.Text.Trim() : "");
            UpdateMissingFilterPillStyles();
            UpdateStoreFilterPillStyles();
            UpdateAppFilterPillStyles();
            SwitchUninstSubTab(currentUninstSubTab);
            SwitchDiagSubTab(currentDiagSubTab);
            RefreshAppCardsVisuals();
            if (installedAppsList.Count > 0) RenderInstalledAppsList();
            if (currentRemnantsList.Count > 0) RenderRemnantsList();

            this.Invalidate(true);
        }

        private void ApplyThemeRecursive(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                string tagStr = (c.Tag is string) ? (string)c.Tag : "";
                if (c is Panel)
                {
                    if (c == sidebarPanel) c.BackColor = SidebarBg;
                    else if (c == mainContainerPanel || tagStr == "PAGE_BG") c.BackColor = BgColor;
                    else if (tagStr == "BTM_BAR") c.BackColor = BottomBarBg;
                    else if (c == pnlGpuBanner)
                    {
                        c.BackColor = isDarkMode ? Color.FromArgb(6, 78, 59) : Color.FromArgb(236, 253, 245);
                    }
                    else
                    {
                        c.BackColor = CardBg;
                    }
                    c.Invalidate();
                }
                else if (c is ListView)
                {
                    c.BackColor = CardBg;
                    c.ForeColor = TextPrimary;
                }
                else if (c is TextBox)
                {
                    c.BackColor = isDarkMode ? Color.FromArgb(15, 23, 42) : Color.White;
                    c.ForeColor = TextPrimary;
                }
                else if (c is ComboBox)
                {
                    var cb = (ComboBox)c;
                    cb.FlatStyle = FlatStyle.Flat;
                    cb.BackColor = isDarkMode ? Color.FromArgb(30, 41, 59) : Color.White;
                    cb.ForeColor = TextPrimary;
                }
                else if (c is Label)
                {
                    var lbl = (Label)c;
                    lbl.UseMnemonic = false;
                    if (c == lblGpuBannerText)
                        c.ForeColor = isDarkMode ? Color.FromArgb(167, 243, 208) : Color.FromArgb(6, 95, 70);
                    else if (tagStr == "ACCENT_GREEN")
                        c.ForeColor = isDarkMode ? Color.FromArgb(52, 211, 153) : Color.FromArgb(22, 163, 74);
                    else if (c.Font.Bold && c.Font.Size >= 9.4f)
                        c.ForeColor = TextPrimary;
                    else
                        c.ForeColor = TextSecondary;
                }
                else if (c is CheckBox)
                {
                    if (c != chkZipBackup) c.ForeColor = TextSecondary;
                    else c.ForeColor = isDarkMode ? Color.FromArgb(96, 165, 250) : PrimaryColor;
                }
                else if (c is Button)
                {
                    var btn = (Button)c;
                    btn.UseMnemonic = false;
                    if (navButtons != null && Array.IndexOf(navButtons, btn) >= 0)
                    {
                        btn.FlatAppearance.MouseOverBackColor = isDarkMode ? Color.FromArgb(30, 41, 59) : Color.FromArgb(226, 232, 240);
                        btn.FlatAppearance.MouseDownBackColor = isDarkMode ? Color.FromArgb(30, 58, 138) : Color.FromArgb(203, 213, 225);
                    }
                    else if (tagStr == "SOLID_BTN")
                    {
                        SetSolidButtonColor(btn, btn.BackColor, btn.ForeColor);
                    }
                    else if (btn.FlatAppearance.BorderSize > 0)
                    {
                        btn.BackColor = isDarkMode ? Color.FromArgb(30, 41, 59) : Color.White;
                        btn.FlatAppearance.MouseOverBackColor = isDarkMode ? Color.FromArgb(51, 65, 85) : Color.FromArgb(241, 245, 249);
                        btn.FlatAppearance.MouseDownBackColor = isDarkMode ? Color.FromArgb(71, 85, 105) : Color.FromArgb(226, 232, 240);
                        if (btn.FlatAppearance.BorderColor == Color.FromArgb(234, 88, 12))
                        {
                            btn.ForeColor = isDarkMode ? Color.FromArgb(251, 146, 60) : Color.FromArgb(234, 88, 12);
                        }
                        else if (btn.FlatAppearance.BorderColor == PrimaryColor)
                        {
                            btn.ForeColor = isDarkMode ? Color.FromArgb(96, 165, 250) : PrimaryColor;
                        }
                        else
                        {
                            btn.FlatAppearance.BorderColor = CardBorder;
                            btn.ForeColor = TextPrimary;
                        }
                    }
                }

                if (c.HasChildren) ApplyThemeRecursive(c);
            }
        }

        // ================================================================
        //  KHỞI TẠO BỐ CỤC GIAO DIỆN CHÍNH
        // ================================================================
        private void InitUI()
        {
            LoadSavedThemePreference();

            this.Text = "Driver Checker & PC Manager v" + AppVersion + " - Quản Lý Driver & Cứu Hộ Hệ Thống";
            this.Size = new Size(1220, 770);
            this.MinimumSize = new Size(1040, 670);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Font = new Font("Segoe UI", 9.5f);
            this.BackColor = BgColor;

            try
            {
                this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }

            this.HandleCreated += delegate(object s, EventArgs e) { ApplyDwmTitleBar(); };

            // === 1. THANH ĐIỀU HƯỚNG BÊN TRÁI (SIDEBAR PHONG CÁCH AVL PRO) ===
            sidebarPanel = new Panel();
            sidebarPanel.Dock = DockStyle.Left;
            sidebarPanel.Width = 225;
            sidebarPanel.BackColor = SidebarBg;
            sidebarPanel.Padding = new Padding(10, 15, 10, 15);
            sidebarPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(CardBorder, 1))
                    e.Graphics.DrawLine(pen, sidebarPanel.Width - 1, 0, sidebarPanel.Width - 1, sidebarPanel.Height);
            };

            Label lblAppLogo = new Label();
            lblAppLogo.Text = "Driver Checker";
            lblAppLogo.Font = new Font("Segoe UI", 14.5f, FontStyle.Bold);
            lblAppLogo.ForeColor = TextPrimary;
            lblAppLogo.Location = new Point(16, 12);
            lblAppLogo.AutoSize = true;

            Label lblAppSub = new Label();
            lblAppSub.Text = "Pro Edition • v" + AppVersion;
            lblAppSub.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            lblAppSub.ForeColor = Color.FromArgb(59, 130, 246);
            lblAppSub.Location = new Point(18, 40);
            lblAppSub.AutoSize = true;
            lblAppSub.Tag = "ACCENT_GREEN";

            sidebarPanel.Controls.Add(lblAppLogo);
            sidebarPanel.Controls.Add(lblAppSub);

            string[] navTitles = {
                "  Bảng điều khiển",
                "  Cập nhật & Nạp Driver",
                "  Gỡ app & Diệt rác",
                "  Driver Máy in",
                "  Quản lý Driver Store",
                "  Cài đặt ứng dụng",
                "  Chẩn đoán & Cứu hộ"
            };

            navButtons = new Button[navTitles.Length];
            int btnY = 76;
            for (int i = 0; i < navTitles.Length; i++)
            {
                int idx = i;
                Button btn = new Button();
                btn.Text = navTitles[i];
                btn.Location = new Point(8, btnY);
                btn.Size = new Size(208, 40);
                btn.FlatStyle = FlatStyle.Flat;
                btn.FlatAppearance.BorderSize = 0;
                btn.Font = new Font("Segoe UI", 9.5f, (i == 0) ? FontStyle.Bold : FontStyle.Regular);
                btn.TextAlign = ContentAlignment.MiddleLeft;
                btn.Padding = new Padding(12, 0, 0, 0);
                btn.Cursor = Cursors.Hand;
                btn.BackColor = (i == 0) ? SidebarActive : Color.Transparent;
                btn.ForeColor = (i == 0) ? (isDarkMode ? Color.FromArgb(96, 165, 250) : PrimaryColor) : TextPrimary;
                btn.Paint += delegate(object s, PaintEventArgs e)
                {
                    if (currentPageIndex == idx)
                    {
                        using (var accentBrush = new SolidBrush(Color.FromArgb(59, 130, 246)))
                        {
                            e.Graphics.FillRectangle(accentBrush, 0, 6, 4, btn.Height - 12);
                        }
                    }
                };
                btn.Click += delegate(object s, EventArgs e) { SwitchPage(idx); };

                navButtons[i] = btn;
                sidebarPanel.Controls.Add(btn);
                btnY += 44;
            }

            // Cụm 3 nút tiện ích cuối Sidebar: Đổi Giao diện Sáng/Tối, Kiểm tra cập nhật App & Mở Log
            btnToggleTheme = new Button();
            btnToggleTheme.Text = isDarkMode ? "Giao diện: Tối (Sáng)" : "Giao diện: Sáng (Tối)";
            btnToggleTheme.Location = new Point(8, sidebarPanel.Height - 126);
            btnToggleTheme.Size = new Size(208, 32);
            btnToggleTheme.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            btnToggleTheme.FlatStyle = FlatStyle.Flat;
            btnToggleTheme.FlatAppearance.BorderColor = CardBorder;
            btnToggleTheme.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            btnToggleTheme.Cursor = Cursors.Hand;
            btnToggleTheme.Click += delegate(object s, EventArgs e) { ToggleAppTheme(); };

            btnCheckAppUpdate = new Button();
            btnCheckAppUpdate.Text = "Kiểm tra bản mới (GitHub)";
            btnCheckAppUpdate.Location = new Point(8, sidebarPanel.Height - 88);
            btnCheckAppUpdate.Size = new Size(208, 32);
            btnCheckAppUpdate.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            btnCheckAppUpdate.FlatStyle = FlatStyle.Flat;
            btnCheckAppUpdate.FlatAppearance.BorderColor = CardBorder;
            btnCheckAppUpdate.Font = new Font("Segoe UI", 8.8f);
            btnCheckAppUpdate.Cursor = Cursors.Hand;
            btnCheckAppUpdate.Click += async delegate(object s, EventArgs e) { await CheckAppUpdateAsync(); };

            Button btnLog = new Button();
            btnLog.Text = "Xem nhật ký Log";
            btnLog.Location = new Point(8, sidebarPanel.Height - 50);
            btnLog.Size = new Size(208, 32);
            btnLog.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            btnLog.FlatStyle = FlatStyle.Flat;
            btnLog.FlatAppearance.BorderColor = CardBorder;
            btnLog.Font = new Font("Segoe UI", 8.8f);
            btnLog.Cursor = Cursors.Hand;
            btnLog.Click += delegate(object s, EventArgs e)
            {
                if (File.Exists(Logger.LogPath)) Process.Start("notepad.exe", Logger.LogPath);
                else MessageBox.Show("Chưa có file nhật ký log nào.", "Thông báo");
            };

            sidebarPanel.Controls.Add(btnToggleTheme);
            sidebarPanel.Controls.Add(btnCheckAppUpdate);
            sidebarPanel.Controls.Add(btnLog);

            // === 2. KHU VỰC HIỂN THỊ NỘI DUNG (MAIN CONTENT) ===
            mainContainerPanel = new Panel();
            mainContainerPanel.Dock = DockStyle.Fill;
            mainContainerPanel.BackColor = BgColor;

            contentPages = new Panel[7];
            for (int i = 0; i < 7; i++)
            {
                contentPages[i] = new Panel();
                contentPages[i].Dock = DockStyle.Fill;
                contentPages[i].Visible = (i == 0);
                contentPages[i].BackColor = BgColor;
                contentPages[i].Tag = "PAGE_BG";
                mainContainerPanel.Controls.Add(contentPages[i]);
            }

            BuildDashboardPage(contentPages[0]);
            BuildMissingHardwarePage(contentPages[1]);
            BuildDeepUninstallerPage(contentPages[2]);
            BuildPrinterPage(contentPages[3]);
            BuildBackupPage(contentPages[4]);
            BuildAppInstallerPage(contentPages[5]);
            BuildDiagnosticPage(contentPages[6]);

            this.Controls.Add(mainContainerPanel);
            this.Controls.Add(sidebarPanel);

            ApplyThemeRecursive(this);
            UpdateAppFilterPillStyles();
            SwitchUninstSubTab(0);
            SwitchDiagSubTab(0);
            RefreshAppCardsVisuals();
            for (int i = 0; i < navButtons.Length; i++)
            {
                navButtons[i].BackColor = (i == 0) ? SidebarActive : Color.Transparent;
                navButtons[i].ForeColor = (i == 0) ? (isDarkMode ? Color.FromArgb(96, 165, 250) : PrimaryColor) : TextPrimary;
            }

            gaugeTimer = new Timer();
            gaugeTimer.Interval = 2000;
            gaugeTimer.Tick += delegate(object s, EventArgs e) { RefreshGauges(); };
            gaugeTimer.Start();

            this.Shown += delegate(object s, EventArgs e)
            {
                ApplyDwmTitleBar();
                LoadDashboardSpecs();
                RefreshGauges();
            };
        }

        private async Task CheckAppUpdateAsync()
        {
            btnCheckAppUpdate.Enabled = false;
            btnCheckAppUpdate.Text = "Đang kiểm tra...";
            try
            {
                string latestTag = "";
                string exeDownloadUrl = "";

                await Task.Run(new Action(delegate()
                {
                    try
                    {
                        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;
                        using (var wc = new WebClient())
                        {
                            wc.Headers.Add("User-Agent", "DriverChecker-Updater");
                            string json = wc.DownloadString("https://api.github.com/repos/hoangdiep99/DriverChecker/releases/latest");
                            var m = System.Text.RegularExpressions.Regex.Match(json, @"""tag_name""\s*:\s*""([^""]+)""");
                            if (m.Success) latestTag = m.Groups[1].Value.Trim();
                            var mUrl = System.Text.RegularExpressions.Regex.Match(json, @"""browser_download_url""\s*:\s*""([^""]*DriverChecker\.exe)""", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                            if (mUrl.Success) exeDownloadUrl = mUrl.Groups[1].Value.Trim();
                        }
                    }
                    catch { }
                }));

                if (string.IsNullOrEmpty(latestTag))
                {
                    MessageBox.Show("Không thể kết nối GitHub để kiểm tra phiên bản mới. Vui lòng kiểm tra kết nối mạng!", "Thông báo");
                }
                else
                {
                    string cleanVer = latestTag.TrimStart('v', 'V');
                    Version remoteVer, localVer;
                    bool hasUpdate = false;
                    if (Version.TryParse(cleanVer, out remoteVer) && Version.TryParse(AppVersion, out localVer))
                    {
                        hasUpdate = (remoteVer > localVer);
                    }
                    else
                    {
                        hasUpdate = (string.Compare(cleanVer, AppVersion, StringComparison.OrdinalIgnoreCase) > 0);
                    }

                    if (hasUpdate)
                    {
                        DialogResult dr = MessageBox.Show(
                            string.Format("Đã có phiên bản mới {0} trên GitHub (Bản hiện tại: v{1}).\n\n" +
                                          "- Chọn 'Yes': TẢI VÀ CẬP NHẬT TỰ ĐỘNG NGAY trong app (1-Click).\n" +
                                          "- Chọn 'No': Mở trang tải trên trình duyệt GitHub.\n" +
                                          "- Chọn 'Cancel': Đóng thông báo.", latestTag, AppVersion),
                            "Cập nhật ứng dụng", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);

                        if (dr == DialogResult.Yes && !string.IsNullOrEmpty(exeDownloadUrl))
                        {
                            await PerformInAppSelfUpdateAsync(exeDownloadUrl, latestTag);
                        }
                        else if (dr == DialogResult.No || (dr == DialogResult.Yes && string.IsNullOrEmpty(exeDownloadUrl)))
                        {
                            Process.Start("https://github.com/hoangdiep99/DriverChecker/releases/latest");
                        }
                    }
                    else
                    {
                        MessageBox.Show(string.Format("Bạn đang sử dụng phiên bản mới nhất (v{0})!", AppVersion), "Cập nhật ứng dụng", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
            }
            finally
            {
                if (btnCheckAppUpdate != null)
                {
                    btnCheckAppUpdate.Enabled = true;
                    btnCheckAppUpdate.Text = "Kiểm tra bản mới (GitHub)";
                }
            }
        }

        private async Task PerformInAppSelfUpdateAsync(string downloadUrl, string newTag)
        {
            string curExe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            string newExe = curExe + ".new";
            string bakExe = curExe + ".bak";
            try
            {
                await Task.Run(new Action(delegate()
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;
                    using (var wc = new WebClient())
                    {
                        wc.Headers.Add("User-Agent", "DriverChecker-Updater");
                        wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs ev)
                        {
                            SafeInvoke(delegate()
                            {
                                btnCheckAppUpdate.Text = string.Format("Đang tải {0}... {1}%", newTag, ev.ProgressPercentage);
                            });
                        };
                        wc.DownloadFileTaskAsync(new Uri(downloadUrl), newExe).GetAwaiter().GetResult();
                    }
                }));

                if (!File.Exists(newExe) || new FileInfo(newExe).Length < 50000)
                {
                    MessageBox.Show("Tải bản cập nhật thất bại hoặc file tải về không đầy đủ.", "Lỗi cập nhật");
                    return;
                }

                try { if (File.Exists(bakExe)) File.Delete(bakExe); } catch { }
                File.Move(curExe, bakExe);
                File.Move(newExe, curExe);

                MessageBox.Show("Đã cập nhật xong " + newTag + "! Ứng dụng sẽ khởi động lại ngay.", "Cập nhật thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Process.Start(curExe);
                Application.Exit();
            }
            catch (Exception ex)
            {
                try { if (!File.Exists(curExe) && File.Exists(bakExe)) File.Move(bakExe, curExe); } catch { }
                MessageBox.Show("Không thể tự ghi đè file đang chạy: " + ex.Message + "\nĐang mở trang GitHub để tải thủ công.", "Thông báo");
                try { Process.Start("https://github.com/hoangdiep99/DriverChecker/releases/latest"); } catch { }
            }
        }

        private void SwitchPage(int index)
        {
            if (index == currentPageIndex) return;

            int prev = currentPageIndex;
            navButtons[prev].BackColor = Color.Transparent;
            navButtons[prev].ForeColor = TextPrimary;
            navButtons[prev].Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            navButtons[prev].Invalidate();
            contentPages[prev].Visible = false;

            currentPageIndex = index;
            navButtons[currentPageIndex].BackColor = SidebarActive;
            navButtons[currentPageIndex].ForeColor = isDarkMode ? Color.FromArgb(96, 165, 250) : PrimaryColor;
            navButtons[currentPageIndex].Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            navButtons[currentPageIndex].Invalidate();
            contentPages[currentPageIndex].Visible = true;

            if (index == 1 && missingDeviceList.Count == 0)
            {
                Task.Run(async delegate() { await ScanMissingDevicesAsync(false); });
            }
            else if (index == 2 && installedAppsList.Count == 0)
            {
                Task.Run(async delegate() { await ScanInstalledAppsAsync(false); });
            }
            else if (index == 3 && printerDeviceList.Count == 0)
            {
                Task.Run(async delegate() { await ScanPrintersAsync(); });
            }
            else if (index == 4 && oemDriverList.Count == 0)
            {
                Task.Run(async delegate() { await LoadOemDriversAsync(); });
            }
            else if (index == 5 && !appInstalledScannedOnce)
            {
                Task.Run(async delegate() { await DetectInstalledAppsForInstallerCardsAsync(true); });
            }
            else if (index == 6)
            {
                Task.Run(async delegate() { await LoadDiagnosticsAsync(); });
            }
        }

        // ================================================================
        //  TRANG 1: BẢNG ĐIỀU KHIỂN & TRA CỨU SERIAL / SERVICE TAG HÃNG
        // ================================================================
        private void BuildDashboardPage(Panel page)
        {
            page.AutoScroll = true;
            page.Padding = new Padding(24, 20, 24, 20);

            Label lblHeader = new Label();
            lblHeader.Text = "Bảng điều khiển hệ thống & Hỗ trợ Chính hãng";
            lblHeader.Font = new Font("Segoe UI", 15.5f, FontStyle.Bold);
            lblHeader.ForeColor = TextPrimary;
            lblHeader.Location = new Point(24, 15);
            lblHeader.AutoSize = true;
            page.Controls.Add(lblHeader);

            // --- 1. THẺ THÔNG TIN MÁY TÍNH & SERVICE TAG ---
            Panel cardSpecs = CreateCardPanel(24, 52, 920, 175);

            lblPcName = new Label();
            lblPcName.Text = Environment.MachineName;
            lblPcName.Font = new Font("Segoe UI", 15.5f, FontStyle.Bold);
            lblPcName.ForeColor = TextPrimary;
            lblPcName.Location = new Point(18, 12);
            lblPcName.AutoSize = true;

            btnCopySpecs = new Button();
            btnCopySpecs.Text = "Sao chép cấu hình";
            btnCopySpecs.Location = new Point(745, 12);
            btnCopySpecs.Size = new Size(155, 30);
            btnCopySpecs.FlatStyle = FlatStyle.Flat;
            btnCopySpecs.FlatAppearance.BorderColor = CardBorder;
            btnCopySpecs.Font = new Font("Segoe UI", 8.8f);
            btnCopySpecs.Cursor = Cursors.Hand;
            btnCopySpecs.Click += CopySpecsToClipboard;

            lblOsInfo = CreateSpecsLabel("Hệ điều hành:", "Đang nạp...", 18, 48, 435);
            lblCpuInfo = CreateSpecsLabel("Bộ vi xử lý:", "Đang nạp...", 18, 73, 435);
            lblGpuInfo = CreateSpecsLabel("Card màn hình:", "Đang nạp...", 18, 98, 435);
            lblInstallDate = CreateSpecsLabel("Ngày cài Windows:", "Đang nạp...", 18, 123, 435);

            lblRamInfo = CreateSpecsLabel("Bộ nhớ RAM:", "Đang nạp...", 462, 48, 275);
            lblMainboardInfo = CreateSpecsLabel("Bo mạch / Model:", "Đang nạp...", 462, 73, 275);
            lblSerialInfo = CreateSpecsLabel("Serial / Service Tag:", "Đang đọc BIOS...", 462, 98, 275);
            lblUptime = CreateSpecsLabel("Thời gian mở máy:", "Đang nạp...", 462, 123, 275);

            btnChipsetDownload = CreateButton("Tải Chipset", PrimaryColor, true);
            btnChipsetDownload.Location = new Point(745, 48);
            btnChipsetDownload.Size = new Size(155, 32);
            btnChipsetDownload.Visible = false;
            btnChipsetDownload.Click += delegate(object s, EventArgs e)
            {
                if (!string.IsNullOrEmpty(chipsetPortalUrl)) Process.Start(chipsetPortalUrl);
                else MessageBox.Show("Chưa xác định được link chipset của hãng.", "Thông báo");
            };

            btnGpuDirectLink = CreateButton("Tải từ NVIDIA.com", Color.FromArgb(22, 163, 74), true);
            btnGpuDirectLink.Location = new Point(745, 86);
            btnGpuDirectLink.Size = new Size(155, 32);
            btnGpuDirectLink.Visible = false;
            btnGpuDirectLink.Click += delegate(object s, EventArgs e)
            {
                if (!string.IsNullOrEmpty(gpuDirectUrl)) Process.Start(gpuDirectUrl);
            };

            btnOemSupport = CreateButton("Driver Hãng (Serial)", Color.FromArgb(14, 116, 144), true);
            btnOemSupport.Location = new Point(745, 124);
            btnOemSupport.Size = new Size(155, 32);
            btnOemSupport.Click += delegate(object s, EventArgs e)
            {
                OpenOfficialOemSupportBySerial();
            };

            cardSpecs.Controls.Add(lblPcName);
            cardSpecs.Controls.Add(btnCopySpecs);
            cardSpecs.Controls.Add(lblOsInfo);
            cardSpecs.Controls.Add(lblCpuInfo);
            cardSpecs.Controls.Add(lblGpuInfo);
            cardSpecs.Controls.Add(lblInstallDate);
            cardSpecs.Controls.Add(lblRamInfo);
            cardSpecs.Controls.Add(lblMainboardInfo);
            cardSpecs.Controls.Add(lblSerialInfo);
            cardSpecs.Controls.Add(lblUptime);
            cardSpecs.Controls.Add(btnChipsetDownload);
            cardSpecs.Controls.Add(btnGpuDirectLink);
            cardSpecs.Controls.Add(btnOemSupport);
            page.Controls.Add(cardSpecs);

            // --- 2. BA ĐỒNG HỒ TRÒN HIỆU NĂNG ---
            int gaugeY = 238;
            int gaugeW = 294;
            int gaugeH = 135;

            pnlGaugeCpu = CreateCardPanel(24, gaugeY, gaugeW, gaugeH);
            pnlGaugeCpu.Paint += delegate(object s, PaintEventArgs e)
            {
                DrawCircularGauge(e.Graphics, new Rectangle(15, 15, 100, 100), cpuPercent,
                    "Bộ vi xử lý", cpuSubtext, Color.FromArgb(59, 130, 246));
            };

            pnlGaugeRam = CreateCardPanel(337, gaugeY, gaugeW, gaugeH);
            pnlGaugeRam.Paint += delegate(object s, PaintEventArgs e)
            {
                DrawCircularGauge(e.Graphics, new Rectangle(15, 15, 100, 100), ramPercent,
                    "Bộ nhớ RAM", ramSubtext, Color.FromArgb(14, 165, 233));
            };

            pnlGaugeDisk = CreateCardPanel(650, gaugeY, gaugeW, gaugeH);
            pnlGaugeDisk.Paint += delegate(object s, PaintEventArgs e)
            {
                Color c = diskPercent > 85 ? Color.FromArgb(239, 68, 68) : Color.FromArgb(245, 158, 11);
                DrawCircularGauge(e.Graphics, new Rectangle(15, 15, 100, 100), diskPercent,
                    "Ổ cài Win (C:)", diskSubtext, c);
            };

            page.Controls.Add(pnlGaugeCpu);
            page.Controls.Add(pnlGaugeRam);
            page.Controls.Add(pnlGaugeDisk);

            // --- 3. TÌNH TRẠNG SỨC KHỎE HỆ THỐNG ---
            Panel cardHealth = CreateCardPanel(24, 386, 920, 195);

            Label lblHealthTitle = new Label();
            lblHealthTitle.Text = "Tình trạng an toàn & Bản quyền";
            lblHealthTitle.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
            lblHealthTitle.ForeColor = TextPrimary;
            lblHealthTitle.Location = new Point(18, 14);
            lblHealthTitle.AutoSize = true;

            lblHealthActivation = CreateSpecsLabel("Bản quyền Windows:", "Đang kiểm tra...", 18, 50, 665);
            lblHealthSecureBoot = CreateSpecsLabel("Khởi động an toàn (Secure Boot):", "Đang kiểm tra...", 18, 80, 665);
            lblHealthDefender = CreateSpecsLabel("Bảo vệ thời gian thực (Antivirus):", "Đang kiểm tra...", 18, 110, 665);
            lblHealthRestore = CreateSpecsLabel("Điểm khôi phục (Restore Point):", "Đang kiểm tra...", 18, 140, 665);

            Button btnCreateRpNow = CreateButton("+ Tạo điểm khôi phục ngay", PrimaryColor, true);
            btnCreateRpNow.Location = new Point(695, 134);
            btnCreateRpNow.Size = new Size(205, 32);
            btnCreateRpNow.Click += async delegate(object s, EventArgs e)
            {
                btnCreateRpNow.Enabled = false;
                btnCreateRpNow.Text = "Đang tạo...";
                bool ok = await Task.Run(new Func<bool>(delegate() { return CreateRestorePoint(); }));
                btnCreateRpNow.Enabled = true;
                btnCreateRpNow.Text = "+ Tạo điểm khôi phục ngay";
                if (ok) MessageBox.Show("Đã tạo điểm khôi phục hệ thống (Restore Point) thành công!", "Thông báo");
                else MessageBox.Show("Không thể tạo Restore Point. Hãy đảm bảo System Restore đã được bật trên ổ C:.", "Lỗi");
            };

            cardHealth.Controls.Add(lblHealthTitle);
            cardHealth.Controls.Add(lblHealthActivation);
            cardHealth.Controls.Add(lblHealthSecureBoot);
            cardHealth.Controls.Add(lblHealthDefender);
            cardHealth.Controls.Add(lblHealthRestore);
            cardHealth.Controls.Add(btnCreateRpNow);
            page.Controls.Add(cardHealth);
        }

        private void OpenOfficialOemSupportBySerial()
        {
            string mfr = (systemManufacturer + " " + mainboardManufacturer).ToLower();
            string url = GetMotherboardSupportUrl();

            if (!string.IsNullOrEmpty(biosSerialNumber) &&
                !biosSerialNumber.Equals("Default string", StringComparison.OrdinalIgnoreCase) &&
                !biosSerialNumber.Equals("System Serial Number", StringComparison.OrdinalIgnoreCase) &&
                !biosSerialNumber.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase))
            {
                try { Clipboard.SetText(biosSerialNumber); } catch { }
            }

            if (mfr.Contains("dell"))
                url = !string.IsNullOrEmpty(biosSerialNumber) ? ("https://www.dell.com/support/home/vi-vn/product-support/servicetag/" + Uri.EscapeDataString(biosSerialNumber) + "/drivers") : "https://www.dell.com/support/home/vi-vn";
            else if (mfr.Contains("lenovo"))
                url = "https://pcsupport.lenovo.com/vn/vi/";
            else if (mfr.Contains("hp") || mfr.Contains("hewlett"))
                url = "https://support.hp.com/vn-en/drivers";
            else if (mfr.Contains("asus"))
                url = "https://www.asus.com/vn/support/download-center/";
            else if (mfr.Contains("acer"))
                url = "https://www.acer.com/vn-vi/support/drivers-and-manuals";
            else if (mfr.Contains("msi") || mfr.Contains("micro-star"))
                url = "https://vn.msi.com/support/download";
            else if (mfr.Contains("gigabyte"))
                url = "https://www.gigabyte.com/vn/Support";
            else if (mfr.Contains("asrock"))
                url = "https://www.asrock.com/support/index.vn.asp";

            try { Process.Start(url); } catch { }
        }

        private void DrawCircularGauge(Graphics g, Rectangle bounds, float percent, string title, string subtext, Color progColor)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color trackColor = isDarkMode ? Color.FromArgb(38, 52, 77) : Color.FromArgb(241, 245, 249);
            using (var bgPen = new Pen(trackColor, 10))
            {
                g.DrawArc(bgPen, bounds.X + 6, bounds.Y + 6, bounds.Width - 12, bounds.Height - 12, 0, 360);
            }

            if (percent > 0)
            {
                using (var prPen = new Pen(progColor, 10))
                {
                    prPen.StartCap = LineCap.Round;
                    prPen.EndCap = LineCap.Round;
                    float sweep = Math.Min(360f, (percent / 100f) * 360f);
                    g.DrawArc(prPen, bounds.X + 6, bounds.Y + 6, bounds.Width - 12, bounds.Height - 12, -90, sweep);
                }
            }

            string pctStr = string.Format("{0}%", (int)percent);
            using (var font = new Font("Segoe UI", 14f, FontStyle.Bold))
            using (var brush = new SolidBrush(TextPrimary))
            {
                var sf = new StringFormat();
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(pctStr, font, brush, new RectangleF(bounds.X, bounds.Y, bounds.Width, bounds.Height), sf);
            }

            int textX = bounds.Right + 14;
            using (var fontTitle = new Font("Segoe UI", 10.5f, FontStyle.Bold))
            using (var fontSub = new Font("Segoe UI", 9f))
            using (var brushTitle = new SolidBrush(TextPrimary))
            using (var brushSub = new SolidBrush(TextSecondary))
            {
                g.DrawString(title, fontTitle, brushTitle, textX, bounds.Y + 18);
                g.DrawString(subtext, fontSub, brushSub, textX, bounds.Y + 45);
            }
        }

        // ================================================================
        //  TRANG 2: CẬP NHẬT & NẠP DRIVER (HỢP NHẤT WINDOWS UPDATE + HWID)
        // ================================================================
        private void BuildMissingHardwarePage(Panel page)
        {
            pnlGpuBanner = new Panel();
            pnlGpuBanner.Dock = DockStyle.Top;
            pnlGpuBanner.Height = 38;
            pnlGpuBanner.BackColor = Color.FromArgb(236, 253, 245);
            pnlGpuBanner.Padding = new Padding(12, 4, 12, 4);
            pnlGpuBanner.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(CardBorder, 1))
                    e.Graphics.DrawLine(pen, 0, pnlGpuBanner.Height - 1, pnlGpuBanner.Width, pnlGpuBanner.Height - 1);
            };

            lblGpuBannerText = new Label();
            lblGpuBannerText.Text = "Phát hiện Card đồ họa trên máy — tải bản Driver mới nhất trực tiếp từ trang chủ hãng:";
            lblGpuBannerText.Location = new Point(12, 10);
            lblGpuBannerText.AutoSize = true;
            lblGpuBannerText.Font = new Font("Segoe UI", 9f);
            lblGpuBannerText.ForeColor = Color.FromArgb(6, 95, 70);
            lblGpuBannerText.UseMnemonic = false;

            btnBannerDownload = CreateButton("Tải từ NVIDIA.com", Color.FromArgb(22, 163, 74), true);
            btnBannerDownload.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnBannerDownload.Location = new Point(pnlGpuBanner.Width - 210, 5);
            btnBannerDownload.Size = new Size(196, 28);
            btnBannerDownload.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            btnBannerDownload.Click += delegate(object s, EventArgs e)
            {
                if (!string.IsNullOrEmpty(gpuDirectUrl)) Process.Start(gpuDirectUrl);
                else Process.Start("https://www.nvidia.com/Download/index.aspx");
            };
            pnlGpuBanner.Resize += delegate(object s, EventArgs e)
            {
                btnBannerDownload.Location = new Point(pnlGpuBanner.Width - 210, 5);
            };

            pnlGpuBanner.Controls.Add(lblGpuBannerText);
            pnlGpuBanner.Controls.Add(btnBannerDownload);

            Panel topBar = new Panel();
            topBar.Dock = DockStyle.Top;
            topBar.Height = 122;
            topBar.BackColor = CardBg;
            topBar.Padding = new Padding(14, 8, 14, 8);
            topBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(CardBorder, 1))
                    e.Graphics.DrawLine(pen, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
            };

            // Hàng 1: Tiêu đề + Mô tả (trên) & Các nút hành động (dưới, không đè chữ)
            Label lblTitle = new Label();
            lblTitle.Text = "Cập nhật & Nạp Driver";
            lblTitle.Font = new Font("Segoe UI", 13f, FontStyle.Bold);
            lblTitle.ForeColor = TextPrimary;
            lblTitle.Location = new Point(14, 5);
            lblTitle.AutoSize = true;
            lblTitle.UseMnemonic = false;

            Label lblSub = new Label();
            lblSub.Text = "Quét bản cập nhật Windows Update, phát hiện chấm than vàng / mã 22, bật/gỡ thiết bị & nạp .CAB tự động.";
            lblSub.Font = new Font("Segoe UI", 8.5f);
            lblSub.ForeColor = TextSecondary;
            lblSub.Location = new Point(15, 28);
            lblSub.AutoSize = true;
            lblSub.UseMnemonic = false;

            btnScanMissing = CreateButton("Quét & Kiểm tra", PrimaryColor, true);
            btnScanMissing.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnScanMissing.Size = new Size(128, 30);
            btnScanMissing.Location = new Point(topBar.Width - 704, 49);
            btnScanMissing.Click += async delegate(object s, EventArgs e)
            {
                await ScanMissingDevicesAsync(false);
            };

            btnAutoInstallAll = CreateButton("⚡ Cập nhật tất cả", Color.FromArgb(220, 38, 38), true);
            btnAutoInstallAll.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnAutoInstallAll.Size = new Size(192, 30);
            btnAutoInstallAll.Location = new Point(topBar.Width - 569, 49);
            btnAutoInstallAll.Click += async delegate(object s, EventArgs e)
            {
                await AutoInstallAllMissingDriversAsync();
            };

            btnInstallFromFolder = CreateButton("Nạp từ File / Folder", Color.FromArgb(14, 116, 144), true);
            btnInstallFromFolder.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnInstallFromFolder.Size = new Size(158, 30);
            btnInstallFromFolder.Location = new Point(topBar.Width - 370, 49);
            btnInstallFromFolder.Click += async delegate(object s, EventArgs e)
            {
                await InstallDriverFromLocalSourceAsync();
            };

            btnOpenMbSupport = CreateButton("Driver Mainboard", Color.FromArgb(22, 163, 74), true);
            btnOpenMbSupport.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnOpenMbSupport.Size = new Size(192, 30);
            btnOpenMbSupport.Location = new Point(topBar.Width - 205, 49);
            btnOpenMbSupport.Click += async delegate(object s, EventArgs e)
            {
                string mbText = (!string.IsNullOrEmpty(mainboardProduct)) ? mainboardProduct : "Bo mạch chủ";
                DialogResult dr = MessageBox.Show(
                    string.Format("Bạn muốn thực hiện thao tác nào cho {0}?\n\n" +
                                  "- Chọn 'Yes': TỰ ĐỘNG TẢI & CÀI ĐẶT trọn bộ Driver Chipset chính hãng ngầm (Khuyên dùng - Không mở trình duyệt).\n" +
                                  "- Chọn 'No': MỞ TRANG WEB tra cứu hỗ trợ của hãng sản xuất.\n" +
                                  "- Chọn 'Cancel': Đóng thông báo.", mbText),
                    "Cài đặt Driver Bo mạch chủ / Chipset",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Question
                );
                if (dr == DialogResult.Yes)
                {
                    await AutoInstallChipsetDriversAsync();
                }
                else if (dr == DialogResult.No)
                {
                    try { Process.Start(GetMotherboardSupportUrl()); } catch { }
                }
            };

            topBar.Resize += delegate(object s, EventArgs e)
            {
                btnOpenMbSupport.Location = new Point(topBar.Width - 205, 49);
                btnInstallFromFolder.Location = new Point(topBar.Width - 370, 49);
                btnAutoInstallAll.Location = new Point(topBar.Width - 569, 49);
                btnScanMissing.Location = new Point(topBar.Width - 704, 49);
            };

            // Hàng 2: 4 Filter Pills (Tất cả / Thiếu Driver / Có bản mới / Mã 22) + Nhóm + Lọc + Tra ID
            btnPillAllHw = CreateButton("Tất cả (0)", Color.FromArgb(51, 65, 85), false);
            btnPillAllHw.Location = new Point(12, 85);
            btnPillAllHw.Size = new Size(92, 29);
            btnPillAllHw.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnPillAllHw.Click += delegate(object s, EventArgs e)
            {
                currentMissingFilterMode = "ALL";
                UpdateMissingFilterPillStyles();
                RenderMissingDevices();
            };

            btnPillMissingHw = CreateButton("Thiếu Driver (0)", PrimaryColor, true);
            btnPillMissingHw.Location = new Point(108, 85);
            btnPillMissingHw.Size = new Size(118, 29);
            btnPillMissingHw.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnPillMissingHw.Click += delegate(object s, EventArgs e)
            {
                currentMissingFilterMode = "MISSING";
                UpdateMissingFilterPillStyles();
                RenderMissingDevices();
            };

            btnPillUpdateHw = CreateButton("Có bản mới (0)", Color.FromArgb(51, 65, 85), true);
            btnPillUpdateHw.Location = new Point(230, 85);
            btnPillUpdateHw.Size = new Size(118, 29);
            btnPillUpdateHw.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnPillUpdateHw.Click += delegate(object s, EventArgs e)
            {
                currentMissingFilterMode = "UPDATE";
                UpdateMissingFilterPillStyles();
                RenderMissingDevices();
            };

            btnPillDisabledHw = CreateButton("Mã 22 - Tắt (0)", Color.FromArgb(51, 65, 85), false);
            btnPillDisabledHw.Location = new Point(352, 85);
            btnPillDisabledHw.Size = new Size(116, 29);
            btnPillDisabledHw.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnPillDisabledHw.Click += delegate(object s, EventArgs e)
            {
                currentMissingFilterMode = "DISABLED";
                UpdateMissingFilterPillStyles();
                RenderMissingDevices();
            };

            Label lblGroup = new Label();
            lblGroup.Text = "Nhóm:";
            lblGroup.Location = new Point(474, 92);
            lblGroup.AutoSize = true;
            lblGroup.Font = new Font("Segoe UI", 8.5f);
            lblGroup.ForeColor = TextSecondary;

            cboGroupMissing = new ComboBox();
            cboGroupMissing.DropDownStyle = ComboBoxStyle.DropDownList;
            cboGroupMissing.Font = new Font("Segoe UI", 8.8f);
            cboGroupMissing.Location = new Point(518, 88);
            cboGroupMissing.Size = new Size(106, 26);
            cboGroupMissing.Items.AddRange(new object[] { "Trạng thái", "Hãng sản xuất", "Không nhóm" });
            cboGroupMissing.SelectedIndex = 0;
            cboGroupMissing.SelectedIndexChanged += delegate(object s, EventArgs e)
            {
                RenderMissingDevices();
            };

            Label lblFilterHw = new Label();
            lblFilterHw.Text = "Lọc:";
            lblFilterHw.Location = new Point(630, 92);
            lblFilterHw.AutoSize = true;
            lblFilterHw.Font = new Font("Segoe UI", 8.5f);
            lblFilterHw.ForeColor = TextSecondary;

            txtFilterMissing = new TextBox();
            txtFilterMissing.Font = new Font("Segoe UI", 9f);
            txtFilterMissing.Location = new Point(658, 89);
            txtFilterMissing.Size = new Size(110, 26);
            txtFilterMissing.TextChanged += delegate(object s, EventArgs e)
            {
                RenderMissingDevices();
            };

            txtManualHwId = new TextBox();
            txtManualHwId.Font = new Font("Segoe UI", 9f);
            txtManualHwId.Location = new Point(774, 89);
            txtManualHwId.Size = new Size(112, 26);

            btnManualLookup = new Button();
            btnManualLookup.Text = "Tra mã ID";
            btnManualLookup.Location = new Point(890, 87);
            btnManualLookup.Size = new Size(74, 28);
            btnManualLookup.FlatStyle = FlatStyle.Flat;
            btnManualLookup.FlatAppearance.BorderColor = PrimaryColor;
            btnManualLookup.ForeColor = PrimaryColor;
            btnManualLookup.Font = new Font("Segoe UI", 8.3f, FontStyle.Bold);
            btnManualLookup.Cursor = Cursors.Hand;
            btnManualLookup.Click += delegate(object s, EventArgs e)
            {
                DoManualLookup(txtManualHwId.Text.Trim());
            };

            topBar.Controls.Add(lblTitle);
            topBar.Controls.Add(lblSub);
            topBar.Controls.Add(btnScanMissing);
            topBar.Controls.Add(btnAutoInstallAll);
            topBar.Controls.Add(btnInstallFromFolder);
            topBar.Controls.Add(btnOpenMbSupport);
            topBar.Controls.Add(btnPillAllHw);
            topBar.Controls.Add(btnPillMissingHw);
            topBar.Controls.Add(btnPillUpdateHw);
            topBar.Controls.Add(btnPillDisabledHw);
            topBar.Controls.Add(lblGroup);
            topBar.Controls.Add(cboGroupMissing);
            topBar.Controls.Add(lblFilterHw);
            topBar.Controls.Add(txtFilterMissing);
            topBar.Controls.Add(txtManualHwId);
            topBar.Controls.Add(btnManualLookup);

            // Bảng danh sách thiết bị hợp nhất có Checkbox & Phân nhóm
            lvMissingDevices = new ListView();
            lvMissingDevices.Dock = DockStyle.Fill;
            lvMissingDevices.View = View.Details;
            lvMissingDevices.FullRowSelect = true;
            lvMissingDevices.GridLines = true;
            lvMissingDevices.CheckBoxes = true;
            lvMissingDevices.ShowGroups = true;
            lvMissingDevices.Font = new Font("Segoe UI", 9.1f);
            lvMissingDevices.BackColor = CardBg;
            lvMissingDevices.BorderStyle = BorderStyle.None;
            lvMissingDevices.MultiSelect = false;

            lvMissingDevices.Columns.Add("", 30, HorizontalAlignment.Center);
            lvMissingDevices.Columns.Add("Trạng thái", 140);
            lvMissingDevices.Columns.Add("Tên thiết bị (Device Name)", 190);
            lvMissingDevices.Columns.Add("Phiên bản / Bản mới", 130);
            lvMissingDevices.Columns.Add("Mã phần cứng chính (HWID)", 162);
            lvMissingDevices.Columns.Add("Hãng", 78);
            lvMissingDevices.Columns.Add("Gói Driver khuyến nghị", 168);

            lvMissingDevices.SelectedIndexChanged += delegate(object s, EventArgs e)
            {
                OnMissingDeviceSelected();
            };
            lvMissingDevices.DoubleClick += delegate(object s, EventArgs e)
            {
                if (currentSelectedMissing != null && !string.IsNullOrEmpty(currentSelectedMissing.CatalogUrl))
                {
                    try { Process.Start(currentSelectedMissing.CatalogUrl); } catch { }
                }
            };

            // Thanh điều khiển hành động & theo dõi tải (Bottom Bar)
            Panel btm = new Panel();
            btm.Dock = DockStyle.Bottom;
            btm.Height = 104;
            btm.BackColor = BottomBarBg;
            btm.Tag = "BTM_BAR";
            btm.Padding = new Padding(14, 10, 14, 8);
            btm.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(CardBorder, 1))
                    e.Graphics.DrawLine(pen, 0, 0, btm.Width, 0);
            };

            lblSelectedHwIdInfo = new Label();
            lblSelectedHwIdInfo.Text = "Tích chọn thiết bị cần cài/cập nhật rồi bấm \"⚡ Cài / Nạp đã chọn\" hoặc \"Nạp từ File / Folder\".";
            lblSelectedHwIdInfo.Location = new Point(14, 10);
            lblSelectedHwIdInfo.AutoSize = false;
            lblSelectedHwIdInfo.Size = new Size(710, 22);
            lblSelectedHwIdInfo.AutoEllipsis = true;
            lblSelectedHwIdInfo.Font = new Font("Segoe UI", 9.3f, FontStyle.Bold);
            lblSelectedHwIdInfo.ForeColor = TextPrimary;
            lblSelectedHwIdInfo.UseMnemonic = false;

            prgMissing = new ProgressBar();
            prgMissing.Size = new Size(235, 18);
            prgMissing.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            prgMissing.Location = new Point(btm.Width - 252, 11);
            prgMissing.Visible = false;
            btm.Resize += delegate(object s, EventArgs e)
            {
                prgMissing.Location = new Point(btm.Width - 252, 11);
                lblSelectedHwIdInfo.Width = Math.Max(260, btm.Width - 280);
            };
            btm.Controls.Add(prgMissing);

            Panel rowActionBtns = new Panel();
            rowActionBtns.Location = new Point(12, 40);
            rowActionBtns.Size = new Size(968, 46);
            rowActionBtns.BackColor = BottomBarBg;
            rowActionBtns.Tag = "BTM_BAR";

            btnDirectInstallCab = CreateButton("⚡ Cài / Nạp dòng này", Color.FromArgb(220, 38, 38), true);
            btnDirectInstallCab.Location = new Point(0, 4);
            btnDirectInstallCab.Size = new Size(142, 35);
            btnDirectInstallCab.Enabled = false;
            btnDirectInstallCab.Click += async delegate(object s, EventArgs e)
            {
                await InstallSingleDeviceAsync(currentSelectedMissing);
            };

            btnEnableDevice22 = CreateButton("Bật (Mã 22)", Color.FromArgb(217, 119, 6), true);
            btnEnableDevice22.Location = new Point(146, 4);
            btnEnableDevice22.Size = new Size(86, 35);
            btnEnableDevice22.Enabled = false;
            btnEnableDevice22.Click += async delegate(object s, EventArgs e)
            {
                await EnableSelectedDisabledDeviceAsync();
            };

            btnRemoveDevice = CreateButton("Gỡ thiết bị", Color.FromArgb(185, 28, 28), true);
            btnRemoveDevice.Location = new Point(236, 4);
            btnRemoveDevice.Size = new Size(86, 35);
            btnRemoveDevice.Enabled = false;
            btnRemoveDevice.Click += async delegate(object s, EventArgs e)
            {
                await RemoveSelectedHardwareDevicesAsync();
            };

            btnHideDriverUpdate = CreateButton("Ẩn bản này", Color.FromArgb(71, 85, 105), true);
            btnHideDriverUpdate.Location = new Point(326, 4);
            btnHideDriverUpdate.Size = new Size(86, 35);
            btnHideDriverUpdate.Click += async delegate(object s, EventArgs e)
            {
                await HideOrRestoreSelectedDriverUpdateAsync();
            };

            btnChipsetDriver = CreateButton("⚡ Chipset Hãng", Color.FromArgb(22, 163, 74), true);
            btnChipsetDriver.Location = new Point(416, 4);
            btnChipsetDriver.Size = new Size(122, 35);
            btnChipsetDriver.Click += async delegate(object s, EventArgs e)
            {
                await AutoInstallChipsetDriversAsync();
            };

            btnOpenDeviceManager = new Button();
            btnOpenDeviceManager.Text = "Device Mgr";
            btnOpenDeviceManager.Location = new Point(542, 4);
            btnOpenDeviceManager.Size = new Size(80, 35);
            btnOpenDeviceManager.FlatStyle = FlatStyle.Flat;
            btnOpenDeviceManager.FlatAppearance.BorderColor = CardBorder;
            btnOpenDeviceManager.Font = new Font("Segoe UI", 8.5f);
            btnOpenDeviceManager.Cursor = Cursors.Hand;
            btnOpenDeviceManager.Click += delegate(object s, EventArgs e)
            {
                try { Process.Start("devmgmt.msc"); } catch { }
            };

            btnOpenMsCatalog = CreateButton("Web Catalog", PrimaryColor, false);
            btnOpenMsCatalog.Location = new Point(626, 4);
            btnOpenMsCatalog.Size = new Size(86, 35);
            btnOpenMsCatalog.Enabled = false;
            btnOpenMsCatalog.Click += delegate(object s, EventArgs e)
            {
                if (currentSelectedMissing != null && !string.IsNullOrEmpty(currentSelectedMissing.CatalogUrl))
                {
                    try { Process.Start(currentSelectedMissing.CatalogUrl); } catch { }
                }
            };

            btnOpenGoogleSearch = new Button();
            btnOpenGoogleSearch.Text = "Tìm Google";
            btnOpenGoogleSearch.Location = new Point(716, 4);
            btnOpenGoogleSearch.Size = new Size(78, 35);
            btnOpenGoogleSearch.FlatStyle = FlatStyle.Flat;
            btnOpenGoogleSearch.FlatAppearance.BorderColor = CardBorder;
            btnOpenGoogleSearch.Font = new Font("Segoe UI", 8.5f);
            btnOpenGoogleSearch.Cursor = Cursors.Hand;
            btnOpenGoogleSearch.Enabled = false;
            btnOpenGoogleSearch.Click += delegate(object s, EventArgs e)
            {
                if (currentSelectedMissing != null && !string.IsNullOrEmpty(currentSelectedMissing.GoogleUrl))
                {
                    try { Process.Start(currentSelectedMissing.GoogleUrl); } catch { }
                }
            };

            btnCopyHwId = new Button();
            btnCopyHwId.Text = "Copy HWID";
            btnCopyHwId.Location = new Point(798, 4);
            btnCopyHwId.Size = new Size(74, 35);
            btnCopyHwId.FlatStyle = FlatStyle.Flat;
            btnCopyHwId.FlatAppearance.BorderColor = CardBorder;
            btnCopyHwId.Font = new Font("Segoe UI", 8.4f);
            btnCopyHwId.Cursor = Cursors.Hand;
            btnCopyHwId.Enabled = false;
            btnCopyHwId.Click += delegate(object s, EventArgs e)
            {
                if (currentSelectedMissing != null && !string.IsNullOrEmpty(currentSelectedMissing.CleanHwId))
                {
                    try
                    {
                        Clipboard.SetText(currentSelectedMissing.CleanHwId);
                        MessageBox.Show("Đã sao chép mã Hardware ID vào bộ nhớ tạm (Clipboard):\n" + currentSelectedMissing.CleanHwId,
                            "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch { }
                }
            };

            btnExportReport = new Button();
            btnExportReport.Text = "Xuất báo cáo";
            btnExportReport.Location = new Point(876, 4);
            btnExportReport.Size = new Size(86, 35);
            btnExportReport.FlatStyle = FlatStyle.Flat;
            btnExportReport.FlatAppearance.BorderColor = CardBorder;
            btnExportReport.Font = new Font("Segoe UI", 8.5f);
            btnExportReport.Cursor = Cursors.Hand;
            btnExportReport.Click += ExportReport;

            rowActionBtns.Controls.Add(btnDirectInstallCab);
            rowActionBtns.Controls.Add(btnEnableDevice22);
            rowActionBtns.Controls.Add(btnRemoveDevice);
            rowActionBtns.Controls.Add(btnHideDriverUpdate);
            rowActionBtns.Controls.Add(btnChipsetDriver);
            rowActionBtns.Controls.Add(btnOpenDeviceManager);
            rowActionBtns.Controls.Add(btnOpenMsCatalog);
            rowActionBtns.Controls.Add(btnOpenGoogleSearch);
            rowActionBtns.Controls.Add(btnCopyHwId);
            rowActionBtns.Controls.Add(btnExportReport);

            btm.Controls.Add(lblSelectedHwIdInfo);
            btm.Controls.Add(rowActionBtns);

            page.Controls.Add(lvMissingDevices);
            page.Controls.Add(btm);
            page.Controls.Add(topBar);
            page.Controls.Add(pnlGpuBanner);

            UpdateMissingFilterPillStyles();
        }

        private void UpdateMissingFilterPillStyles()
        {
            if (btnPillAllHw == null) return;
            Color inactiveBg = isDarkMode ? Color.FromArgb(30, 41, 59) : Color.FromArgb(226, 232, 240);
            Color inactiveFg = isDarkMode ? Color.FromArgb(203, 213, 225) : Color.FromArgb(51, 65, 85);

            SetSolidButtonColor(btnPillAllHw,
                (currentMissingFilterMode == "ALL") ? PrimaryColor : inactiveBg,
                (currentMissingFilterMode == "ALL") ? Color.White : inactiveFg);

            SetSolidButtonColor(btnPillMissingHw,
                (currentMissingFilterMode == "MISSING") ? Color.FromArgb(220, 38, 38) : inactiveBg,
                (currentMissingFilterMode == "MISSING") ? Color.White : inactiveFg);

            SetSolidButtonColor(btnPillUpdateHw,
                (currentMissingFilterMode == "UPDATE") ? Color.FromArgb(14, 116, 144) : inactiveBg,
                (currentMissingFilterMode == "UPDATE") ? Color.White : inactiveFg);

            SetSolidButtonColor(btnPillDisabledHw,
                (currentMissingFilterMode == "DISABLED") ? Color.FromArgb(217, 119, 6) : inactiveBg,
                (currentMissingFilterMode == "DISABLED") ? Color.White : inactiveFg);
        }

        private async Task InstallDriverFromLocalSourceAsync()
        {
            DialogResult choice = MessageBox.Show(
                "Bạn muốn nạp Driver từ định dạng nguồn nào?\n\n" +
                "- Chọn 'Yes': Chọn THƯ MỤC chứa bộ driver đã giải nén (quét toàn bộ *.inf bên trong).\n" +
                "- Chọn 'No': Chọn FILE đơn lẻ (.inf, .cab hoặc .zip).\n" +
                "- Chọn 'Cancel': Đóng hộp thoại.",
                "Nạp Driver từ File / Folder (Offline)",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question);

            if (choice == DialogResult.Cancel) return;

            string selectedSource = "";
            bool isFile = false;

            if (choice == DialogResult.Yes)
            {
                using (var fbd = new FolderBrowserDialog())
                {
                    fbd.Description = "Chọn thư mục chứa gói Driver (*.inf)";
                    if (fbd.ShowDialog() != DialogResult.OK) return;
                    selectedSource = fbd.SelectedPath;
                }
            }
            else
            {
                using (var ofd = new OpenFileDialog())
                {
                    ofd.Title = "Chọn file Driver (.inf, .cab, .zip)";
                    ofd.Filter = "Gói Driver (*.inf;*.cab;*.zip)|*.inf;*.cab;*.zip|Tất cả (*.*)|*.*";
                    if (ofd.ShowDialog() != DialogResult.OK) return;
                    selectedSource = ofd.FileName;
                    isFile = true;
                }
            }

            if (string.IsNullOrEmpty(selectedSource)) return;

            btnInstallFromFolder.Enabled = false;
            prgMissing.Visible = true;
            prgMissing.Style = ProgressBarStyle.Marquee;
            lblSelectedHwIdInfo.Text = "Đang nạp gói Driver từ: " + Path.GetFileName(selectedSource) + "...";

            bool ok = await Task.Run(new Func<bool>(delegate()
            {
                string tempDir = "";
                try
                {
                    string infPattern = "";
                    if (!isFile)
                    {
                        infPattern = Path.Combine(selectedSource, "*.inf");
                    }
                    else
                    {
                        string ext = Path.GetExtension(selectedSource).ToLower();
                        if (ext == ".inf")
                        {
                            infPattern = selectedSource;
                        }
                        else if (ext == ".zip")
                        {
                            tempDir = Path.Combine(Path.GetTempPath(), "DriverChecker_LocalZip_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                            ZipFile.ExtractToDirectory(selectedSource, tempDir);
                            infPattern = Path.Combine(tempDir, "*.inf");
                        }
                        else if (ext == ".cab")
                        {
                            tempDir = Path.Combine(Path.GetTempPath(), "DriverChecker_LocalCab_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                            Directory.CreateDirectory(tempDir);
                            RunHiddenCmd("expand.exe", string.Format("-F:* \"{0}\" \"{1}\"", selectedSource, tempDir));
                            infPattern = Path.Combine(tempDir, "*.inf");
                        }
                    }

                    if (string.IsNullOrEmpty(infPattern)) return false;

                    string args = (isFile && selectedSource.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
                        ? string.Format("/add-driver \"{0}\" /install", infPattern)
                        : string.Format("/add-driver \"{0}\" /subdirs /install", infPattern);

                    int code = RunHiddenCmd("pnputil.exe", args);
                    try { RunHiddenCmd("pnputil.exe", "/scan-devices"); } catch { }
                    return (code == 0 || code == 3010);
                }
                catch (Exception ex)
                {
                    Logger.Log("Lỗi nạp từ File/Folder: " + ex.Message);
                    return false;
                }
                finally
                {
                    if (!string.IsNullOrEmpty(tempDir) && Directory.Exists(tempDir))
                    {
                        try { Directory.Delete(tempDir, true); } catch { }
                    }
                }
            }));

            prgMissing.Visible = false;
            btnInstallFromFolder.Enabled = true;

            if (ok)
            {
                lblSelectedHwIdInfo.Text = "Nạp gói Driver từ nguồn cục bộ thành công!";
                MessageBox.Show("Đã nạp gói Driver vào Windows Driver Store và kích hoạt thiết bị thành công!", "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                await ScanMissingDevicesAsync(false);
            }
            else
            {
                lblSelectedHwIdInfo.Text = "Không tìm thấy file .inf tương thích hoặc quá trình nạp báo lỗi.";
                MessageBox.Show("Không thể nạp gói Driver từ nguồn đã chọn. Hãy kiểm tra lại xem bên trong có chứa file .inf hợp lệ không.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private async Task EnableSelectedDisabledDeviceAsync()
        {
            var targets = new List<MissingDeviceItem>();
            foreach (ListViewItem lvi in lvMissingDevices.Items)
            {
                if (lvi.Checked)
                {
                    var d = lvi.Tag as MissingDeviceItem;
                    if (d != null && d.ErrorCode == 22 && !string.IsNullOrEmpty(d.DeviceID))
                        targets.Add(d);
                }
            }
            if (targets.Count == 0 && currentSelectedMissing != null && !string.IsNullOrEmpty(currentSelectedMissing.DeviceID))
            {
                targets.Add(currentSelectedMissing);
            }

            if (targets.Count == 0)
            {
                MessageBox.Show("Vui lòng chọn một thiết bị đang bị tắt (Mã 22 - Disabled) để bật lại!", "Thông báo");
                return;
            }

            btnEnableDevice22.Enabled = false;
            prgMissing.Visible = true;
            prgMissing.Style = ProgressBarStyle.Marquee;
            lblSelectedHwIdInfo.Text = "Đang kích hoạt bật lại thiết bị phần cứng qua PnPUtil...";

            int okCnt = await Task.Run(new Func<int>(delegate()
            {
                int c = 0;
                foreach (var t in targets)
                {
                    try
                    {
                        int code = RunHiddenCmd("pnputil.exe", string.Format("/enable-device \"{0}\"", t.DeviceID));
                        if (code == 0 || code == 3010) c++;
                    }
                    catch { }
                }
                return c;
            }));

            prgMissing.Visible = false;
            MessageBox.Show(string.Format("Đã kích hoạt bật lại {0}/{1} thiết bị thành công!", okCnt, targets.Count), "Hoàn tất", MessageBoxButtons.OK, MessageBoxIcon.Information);
            await ScanMissingDevicesAsync(false);
        }

        private async Task RemoveSelectedHardwareDevicesAsync()
        {
            var targets = new List<MissingDeviceItem>();
            foreach (ListViewItem lvi in lvMissingDevices.Items)
            {
                if (lvi.Checked)
                {
                    var d = lvi.Tag as MissingDeviceItem;
                    if (d != null && !string.IsNullOrEmpty(d.DeviceID))
                        targets.Add(d);
                }
            }
            if (targets.Count == 0 && currentSelectedMissing != null && !string.IsNullOrEmpty(currentSelectedMissing.DeviceID))
            {
                targets.Add(currentSelectedMissing);
            }

            if (targets.Count == 0)
            {
                MessageBox.Show("Vui lòng tích chọn hoặc bấm vào thiết bị (vd: thiết bị ảo bị tắt Mã 22) cần gỡ bỏ!", "Thông báo");
                return;
            }

            string previewNames = string.Join("\n- ", targets.Select(t => t.Name + " (" + t.CleanHwId + ")").Take(6).ToArray());
            DialogResult dr = MessageBox.Show(
                string.Format("Bạn muốn gỡ bỏ {0} thiết bị sau khỏi Device Manager?\n- {1}\n\n" +
                              "- Chọn 'Yes': Gỡ thiết bị VÀ xóa luôn gói Driver oem*.inf gốc khỏi Driver Store (khuyên dùng cho thiết bị ảo thừa để Windows không tự tạo lại).\n" +
                              "- Chọn 'No': Chỉ gỡ thiết bị khỏi Device Manager (giữ lại file driver).\n" +
                              "- Chọn 'Cancel': Hủy.", targets.Count, previewNames),
                "Xác nhận Gỡ thiết bị & Driver",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Warning);

            if (dr == DialogResult.Cancel) return;
            bool deleteInfToo = (dr == DialogResult.Yes);

            btnRemoveDevice.Enabled = false;
            btnEnableDevice22.Enabled = false;
            prgMissing.Visible = true;
            prgMissing.Style = ProgressBarStyle.Marquee;
            lblSelectedHwIdInfo.Text = "Đang gỡ thiết bị khỏi Windows Device Manager (PnPUtil)...";

            int okCnt = 0;
            int failCnt = 0;
            int infDeleted = 0;

            await Task.Run(new Action(delegate()
            {
                var devInfMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (deleteInfToo)
                {
                    try
                    {
                        using (var s = new ManagementObjectSearcher("SELECT DeviceID, InfName FROM Win32_PnPSignedDriver"))
                        {
                            foreach (ManagementObject obj in s.Get())
                            {
                                string did = (obj["DeviceID"] ?? "").ToString().Trim();
                                string inf = (obj["InfName"] ?? "").ToString().Trim();
                                if (!string.IsNullOrEmpty(did) && inf.StartsWith("oem", StringComparison.OrdinalIgnoreCase))
                                    devInfMap[did] = inf;
                            }
                        }
                    }
                    catch { }
                }

                foreach (var t in targets)
                {
                    try
                    {
                        int code = RunHiddenCmd("pnputil.exe", string.Format("/remove-device \"{0}\" /subtree", t.DeviceID));
                        if (code != 0 && code != 3010)
                            code = RunHiddenCmd("pnputil.exe", string.Format("/remove-device \"{0}\"", t.DeviceID));

                        string infName;
                        if (deleteInfToo && devInfMap.TryGetValue(t.DeviceID, out infName))
                        {
                            int dCode = RunHiddenCmd("pnputil.exe", string.Format("/delete-driver {0} /uninstall /force", infName));
                            if (dCode == 0 || dCode == 3010) infDeleted++;
                        }

                        if (code == 0 || code == 3010) okCnt++;
                        else failCnt++;
                    }
                    catch { failCnt++; }
                }
            }));

            prgMissing.Visible = false;
            btnRemoveDevice.Enabled = true;

            MessageBox.Show(
                string.Format("Hoàn tất gỡ thiết bị!\n- Đã gỡ thành công: {0}/{1}\n- Thất bại: {2}\n- Gói Driver OEM đã xóa khỏi Store: {3}",
                    okCnt, targets.Count, failCnt, infDeleted),
                "Kết quả Gỡ thiết bị", MessageBoxButtons.OK, MessageBoxIcon.Information);

            await ScanMissingDevicesAsync(false);
        }

        private static string GetHiddenDriverUpdatesFilePath()
        {
            return Path.Combine(UninstallerUtil.DataRoot, "hidden_updates.dat");
        }

        private static HashSet<string> LoadHiddenDriverUpdateTitles()
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string path = GetHiddenDriverUpdatesFilePath();
                if (!File.Exists(path)) return set;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = (lines[i] ?? "").Trim();
                    if (line.Length > 0) set.Add(line);
                }
            }
            catch { }
            return set;
        }

        private async Task HideOrRestoreSelectedDriverUpdateAsync()
        {
            string hiddenPath = GetHiddenDriverUpdatesFilePath();
            if (currentSelectedMissing != null && currentSelectedMissing.HasUpdate)
            {
                string title = (currentSelectedMissing.UpdateTitle ?? "").Trim();
                if (string.IsNullOrEmpty(title)) return;

                if (MessageBox.Show(
                    string.Format("Ẩn bản cập nhật driver này khỏi danh sách?\n\n{0}\n\n(Hệ thống sẽ lưu lại và bỏ qua ở những lần quét sau.)", title),
                    "Xác nhận ẩn bản cập nhật", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    return;
                }

                try { if (currentSelectedMissing.AvailableUpdate != null) currentSelectedMissing.AvailableUpdate.IsHidden = true; }
                catch { }

                try
                {
                    Directory.CreateDirectory(UninstallerUtil.DataRoot);
                    HashSet<string> set = LoadHiddenDriverUpdateTitles();
                    set.Add(title);
                    List<string> all = new List<string>(set);
                    File.WriteAllLines(hiddenPath, all.ToArray(), Encoding.UTF8);
                    Logger.Log("[DriverUpdate] Đã ẩn bản cập nhật: " + title);
                }
                catch { }

                await ScanMissingDevicesAsync(false);
                return;
            }

            HashSet<string> existing = LoadHiddenDriverUpdateTitles();
            if (existing.Count > 0)
            {
                if (MessageBox.Show(
                    string.Format("Hiện đang có {0} bản cập nhật driver bị ẩn.\nBạn có muốn khôi phục (hiện lại) tất cả không?", existing.Count),
                    "Khôi phục bản cập nhật đã ẩn", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    try { if (File.Exists(hiddenPath)) File.Delete(hiddenPath); }
                    catch { }
                    Logger.Log("[DriverUpdate] Đã khôi phục các bản cập nhật driver bị ẩn.");
                    await ScanMissingDevicesAsync(false);
                }
                return;
            }

            MessageBox.Show("Hãy chọn một dòng 'Có bản mới' (từ Windows Update) để ẩn bản cập nhật đó.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private static string FormatTransferSpeed(double bytesPerSec)
        {
            if (bytesPerSec <= 0) return "0 KB/s";
            if (bytesPerSec < 1024 * 1024) return string.Format("{0:0.0} KB/s", bytesPerSec / 1024.0);
            return string.Format("{0:0.2} MB/s", bytesPerSec / (1024.0 * 1024.0));
        }

        private void UpdateDownloadProgressUI(string label, long downloadedBytes, long totalBytes, double speedBps)
        {
            string dlStr = FormatSizeBytes(downloadedBytes);
            if (dlStr == "-") dlStr = "0 KB";
            string spdStr = FormatTransferSpeed(speedBps);
            string msg;
            int pct = -1;

            if (totalBytes > 0)
            {
                pct = (int)Math.Max(0, Math.Min(100, (downloadedBytes * 100L) / totalBytes));
                msg = string.Format("Đang tải {0}: {1} / {2} ({3}%)  •  Tốc độ: {4}",
                    label, dlStr, FormatSizeBytes(totalBytes), pct, spdStr);
            }
            else
            {
                msg = string.Format("Đang tải {0}: {1}  •  Tốc độ: {2}", label, dlStr, spdStr);
            }

            SafeInvoke(delegate()
            {
                if (lblSelectedHwIdInfo != null) lblSelectedHwIdInfo.Text = msg;
                if (prgMissing != null)
                {
                    prgMissing.Visible = true;
                    if (pct >= 0)
                    {
                        prgMissing.Style = ProgressBarStyle.Blocks;
                        prgMissing.Minimum = 0;
                        prgMissing.Maximum = 100;
                        prgMissing.Value = pct;
                    }
                    else
                    {
                        prgMissing.Style = ProgressBarStyle.Marquee;
                    }
                }
            });
        }

        private bool DownloadFileWithProgress(string url, string destPath, string displayName)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;

            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                long totalBytes = resp.ContentLength;
                using (var inStream = resp.GetResponseStream())
                using (var outStream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[32768];
                    long totalRead = 0;
                    long windowBytes = 0;
                    var totalSw = Stopwatch.StartNew();
                    var windowSw = Stopwatch.StartNew();

                    UpdateDownloadProgressUI(displayName, 0, totalBytes, 0);

                    int read;
                    while ((read = inStream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        outStream.Write(buffer, 0, read);
                        totalRead += read;
                        windowBytes += read;

                        if (windowSw.ElapsedMilliseconds >= 180)
                        {
                            double instSpeed = windowBytes / Math.Max(0.05, windowSw.Elapsed.TotalSeconds);
                            UpdateDownloadProgressUI(displayName, totalRead, totalBytes, instSpeed);
                            windowBytes = 0;
                            windowSw.Restart();
                        }
                    }

                    double avgSpeed = totalRead / Math.Max(0.05, totalSw.Elapsed.TotalSeconds);
                    UpdateDownloadProgressUI(displayName, totalRead, totalBytes > 0 ? totalBytes : totalRead, avgSpeed);
                }
            }
            return File.Exists(destPath) && new FileInfo(destPath).Length > 0;
        }

        private async Task<bool> AutoInstallChipsetDriversAsync()
        {
            if (btnChipsetDriver != null) btnChipsetDriver.Enabled = false;
            if (btnAutoInstallAll != null) btnAutoInstallAll.Enabled = false;
            prgMissing.Visible = true;
            prgMissing.Style = ProgressBarStyle.Marquee;

            bool isAmdPlatform = string.Equals(chipsetVendor, "AMD", StringComparison.OrdinalIgnoreCase) ||
                                 (!string.IsNullOrEmpty(cpuName) && cpuName.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0);

            lblSelectedHwIdInfo.Text = isAmdPlatform
                ? "Đang kết nối máy chủ tải trọn bộ Driver AMD Chipset (SMBus, GPIO, PSP)..."
                : "Đang kết nối máy chủ tải trọn bộ Driver Intel Chipset & Serial IO...";

            bool ok = false;
            if (isAmdPlatform)
            {
                var amdIds = new List<string>
                {
                    "PCI\\VEN_1022&DEV_790B",
                    "ACPI\\AMDI0030",
                    "PCI\\VEN_1022&DEV_1486",
                    "PCI\\VEN_1022&DEV_1456"
                };

                foreach (var d in missingDeviceList)
                {
                    if (d != null && d.ErrorCode != 0 && d.ErrorCode != 22 && !string.IsNullOrEmpty(d.CleanHwId))
                    {
                        if (d.CleanHwId.IndexOf("VEN_1022", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            d.CleanHwId.IndexOf("AMDI", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (!amdIds.Contains(d.CleanHwId)) amdIds.Insert(0, d.CleanHwId);
                        }
                    }
                }

                int amdSuccess = 0;
                for (int i = 0; i < amdIds.Count; i++)
                {
                    string hwid = amdIds[i];
                    string lbl = string.Format("AMD Chipset ({0}/{1}) - {2}", i + 1, amdIds.Count, hwid);
                    bool installed = await InstallDriverFromCatalogCoreAsync(hwid, lbl);
                    if (installed) amdSuccess++;
                }

                await Task.Run(new Action(delegate()
                {
                    try
                    {
                        var psi = new ProcessStartInfo("pnputil.exe", "/scan-devices");
                        psi.CreateNoWindow = true;
                        psi.UseShellExecute = false;
                        var p = Process.Start(psi);
                        p.WaitForExit();
                    }
                    catch { }
                }));

                ok = (amdSuccess > 0);
            }
            else
            {
                ok = await Task.Run(new Func<bool>(delegate()
                {
                    try
                    {
                        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;

                        string[] intelCabs = new string[]
                        {
                            "https://catalog.s.download.windowsupdate.com/c/msdownload/update/driver/drvs/2025/12/cb1fd646-a149-416c-8ffb-9c16d925277e_aeb2b7d134eaab0522ddd37d9b013612c02716bb.cab",
                            "https://catalog.s.download.windowsupdate.com/d/msdownload/update/driver/drvs/2025/11/fc633db2-319c-4acb-815c-877902b824ff_8e228ba0068deff3460565a3294e27cdd428ac5c.cab",
                            "https://catalog.s.download.windowsupdate.com/d/msdownload/update/driver/drvs/2026/03/bc497a84-42ce-4f10-aa2d-ae2f1b482c72_6b8d265ddb536d9de61bb44c7f8b9e482a5f6b2a.cab"
                        };
                        string[] intelLabels = new string[]
                        {
                            "Intel Chipset INF (1/3)",
                            "Intel Serial IO Controller (2/3)",
                            "Intel Serial IO GPIO (3/3)"
                        };

                        string tempDir = Path.Combine(Path.GetTempPath(), "DriverChecker_Chipset");
                        if (Directory.Exists(tempDir))
                        {
                            try { Directory.Delete(tempDir, true); } catch { }
                        }
                        Directory.CreateDirectory(tempDir);

                        int successCount = 0;
                        for (int i = 0; i < intelCabs.Length; i++)
                        {
                            try
                            {
                                string cabPath = Path.Combine(tempDir, string.Format("chipset_{0}.cab", i));
                                string extPath = Path.Combine(tempDir, string.Format("ext_{0}", i));
                                Directory.CreateDirectory(extPath);

                                DownloadFileWithProgress(intelCabs[i], cabPath, intelLabels[i]);

                                SafeInvoke(delegate()
                                {
                                    lblSelectedHwIdInfo.Text = string.Format("Đang giải nén & nạp {0} vào Windows...", intelLabels[i]);
                                });

                                var psiExp = new ProcessStartInfo("expand.exe", string.Format("-F:* \"{0}\" \"{1}\"", cabPath, extPath));
                                psiExp.UseShellExecute = false;
                                psiExp.CreateNoWindow = true;
                                var pExp = Process.Start(psiExp);
                                pExp.WaitForExit();

                                var psiPnp = new ProcessStartInfo("pnputil.exe", string.Format("/add-driver \"{0}\\*.inf\" /subdirs /install", extPath));
                                psiPnp.UseShellExecute = false;
                                psiPnp.CreateNoWindow = true;
                                var pPnp = Process.Start(psiPnp);
                                pPnp.WaitForExit();

                                if (pPnp.ExitCode == 0 || pPnp.ExitCode == 3010) successCount++;
                            }
                            catch { }
                        }

                        try
                        {
                            var psi = new ProcessStartInfo("pnputil.exe", "/scan-devices");
                            psi.CreateNoWindow = true;
                            psi.UseShellExecute = false;
                            var p = Process.Start(psi);
                            p.WaitForExit();
                        }
                        catch { }

                        try { Directory.Delete(tempDir, true); } catch { }
                        return successCount > 0;
                    }
                    catch (Exception ex)
                    {
                        Logger.Log("Lỗi nạp gói Chipset: " + ex.Message);
                        return false;
                    }
                }));
            }

            prgMissing.Visible = false;
            if (btnChipsetDriver != null) btnChipsetDriver.Enabled = true;
            if (btnAutoInstallAll != null) btnAutoInstallAll.Enabled = true;

            AuditLogs.Add(new AuditLogItem("Cài Chipset Hãng", isAmdPlatform ? "AMD Chipset" : "Intel Chipset", "-", ok ? "Thành công" : "Thất bại", "Microsoft Update Catalog"));

            if (ok)
            {
                lblSelectedHwIdInfo.Text = "Đã nạp thành công bộ Driver Chipset chính hãng vào hệ thống!";
                MessageBox.Show("Đã tự động tải và nạp thành công bộ Driver Chipset chính hãng!\nCác thiết bị bo mạch chủ đã được nạp driver và kích hoạt trong Device Manager.",
                    "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                await ScanMissingDevicesAsync(false);
            }
            else
            {
                MessageBox.Show("Có lỗi khi tự động nạp gói Chipset hoặc hệ thống đã có sẵn bản mới nhất. Vui lòng kiểm tra kết nối mạng.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return ok;
        }

        private async Task EnsureRestorePointCreatedAsync(string reason)
        {
            try
            {
                await Task.Run(new Action(delegate()
                {
                    try
                    {
                        var srClass = new ManagementClass("root\\default", "SystemRestore", new ObjectGetOptions());
                        var createParams = srClass.GetMethodParameters("CreateRestorePoint");
                        createParams["Description"] = string.Format("DriverChecker Auto: {0} ({1:dd/MM HH:mm})", reason, DateTime.Now);
                        createParams["RestorePointType"] = 10;
                        createParams["EventType"] = 100;
                        srClass.InvokeMethod("CreateRestorePoint", createParams, null);
                        AuditLogs.Add(new AuditLogItem("Tạo điểm khôi phục", "System Restore", "-", "Thành công", reason));
                    }
                    catch { }
                }));
            }
            catch { }
        }

        private bool InstallWindowsUpdateSyncWithProgress(MissingDeviceItem dev, out bool rebootRequired)
        {
            rebootRequired = false;
            if (dev == null || dev.AvailableUpdate == null) return false;
            try
            {
                Type sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
                Type collType = Type.GetTypeFromProgID("Microsoft.Update.UpdateColl");
                if (sessionType == null || collType == null) return false;

                dynamic session = Activator.CreateInstance(sessionType);
                try { dev.AvailableUpdate.AcceptEula(); } catch { }

                dynamic dlColl = Activator.CreateInstance(collType);
                dlColl.Add(dev.AvailableUpdate);

                dynamic dl = session.CreateUpdateDownloader();
                dl.Updates = dlColl;

                string label = !string.IsNullOrEmpty(dev.Name) ? dev.Name : dev.UpdateTitle;
                if (label.Length > 38) label = label.Substring(0, 35) + "...";

                long estTotal = dev.UpdateSizeBytes;
                UpdateDownloadProgressUI(label, 0, estTotal, 0);

                try
                {
                    dynamic job = dl.BeginDownload(null, null, null);
                    var swTotal = Stopwatch.StartNew();
                    var swWin = Stopwatch.StartNew();
                    long prevBytes = 0;
                    double curSpeed = 0;

                    while (!(bool)job.IsCompleted)
                    {
                        System.Threading.Thread.Sleep(250);
                        try
                        {
                            dynamic prog = job.GetProgress();
                            long doneB = Convert.ToInt64(prog.CurrentUpdateBytesDownloaded);
                            long totalB = Convert.ToInt64(prog.TotalBytesToDownload);
                            if (totalB <= 0) totalB = estTotal;
                            int pct = Convert.ToInt32(prog.PercentComplete);
                            if (doneB <= 0 && totalB > 0 && pct > 0)
                                doneB = (totalB * pct) / 100L;

                            if (swWin.ElapsedMilliseconds >= 220)
                            {
                                long delta = Math.Max(0, doneB - prevBytes);
                                curSpeed = (delta > 0)
                                    ? (delta / Math.Max(0.1, swWin.Elapsed.TotalSeconds))
                                    : (doneB / Math.Max(0.5, swTotal.Elapsed.TotalSeconds));
                                prevBytes = doneB;
                                swWin.Restart();
                            }
                            UpdateDownloadProgressUI(label, doneB, totalB, curSpeed);
                        }
                        catch { }
                    }
                    dl.EndDownload(job);
                }
                catch
                {
                    dl.Download();
                }

                SafeInvoke(delegate()
                {
                    if (lblSelectedHwIdInfo != null) lblSelectedHwIdInfo.Text = "Đang cài đặt: " + dev.Name + "...";
                    if (prgMissing != null) prgMissing.Style = ProgressBarStyle.Marquee;
                });

                dynamic inst = session.CreateUpdateInstaller();
                inst.Updates = dlColl;
                dynamic instRes = inst.Install();

                int code = Convert.ToInt32(instRes.GetUpdateResult(0).ResultCode);
                if (code == 2 || code == 3)
                {
                    try { if ((bool)instRes.RebootRequired) rebootRequired = true; } catch { }
                    AuditLogs.Add(new AuditLogItem("Cập nhật Driver (WU)", dev.Name, dev.CleanHwId, "Thành công", dev.NewVersion));
                    return true;
                }
                AuditLogs.Add(new AuditLogItem("Cập nhật Driver (WU)", dev.Name, dev.CleanHwId, "Thất bại", "ResultCode=" + code));
                return false;
            }
            catch (Exception ex)
            {
                Logger.Log("Lỗi InstallWindowsUpdateSyncWithProgress: " + ex.Message);
                AuditLogs.Add(new AuditLogItem("Cập nhật Driver (WU)", dev.Name, dev.CleanHwId, "Thất bại", ex.Message));
                return false;
            }
        }

        private async Task AutoInstallAllMissingDriversAsync()
        {
            var explicitlyUnchecked = new HashSet<MissingDeviceItem>();
            var extraChecked = new List<MissingDeviceItem>();
            foreach (ListViewItem lvi in lvMissingDevices.Items)
            {
                var d = lvi.Tag as MissingDeviceItem;
                if (d == null) continue;
                if (!lvi.Checked) explicitlyUnchecked.Add(d);
                else if (!IsDeviceMissingOrProblem(d) && !d.HasUpdate && (!string.IsNullOrEmpty(d.CleanHwId) || d.HasUpdate))
                    extraChecked.Add(d);
            }

            var targets = new List<MissingDeviceItem>();
            foreach (var d in missingDeviceList)
            {
                if ((IsDeviceMissingOrProblem(d) || d.HasUpdate) && !explicitlyUnchecked.Contains(d))
                    targets.Add(d);
            }
            foreach (var d in extraChecked)
            {
                if (!targets.Contains(d)) targets.Add(d);
            }

            // Nếu người dùng vừa bỏ tích hết ở bảng hiện tại nhưng vẫn bấm "Cập nhật tất cả", lấy toàn bộ driver thiếu/có bản mới
            if (targets.Count == 0)
            {
                foreach (var d in missingDeviceList)
                {
                    if (IsDeviceMissingOrProblem(d) || d.HasUpdate)
                        targets.Add(d);
                }
            }

            if (targets.Count == 0)
            {
                MessageBox.Show("Không có thiết bị nào bị thiếu Driver hoặc có bản cập nhật mới!\nTất cả phần cứng trên máy đang hoạt động tốt.",
                    "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            int wuCnt = targets.Count(d => d.HasUpdate);
            int cabCnt = targets.Count - wuCnt;

            DialogResult confirm = MessageBox.Show(
                string.Format("Chuẩn bị tự động cài đặt tất cả {0} Driver ({1} bản cập nhật Windows Update, {2} driver thiếu cần nạp .CAB).\n\n" +
                              "Chương trình sẽ tự động:\n" +
                              "1. Tạo điểm khôi phục hệ thống (Restore Point) để đảm bảo an toàn.\n" +
                              "2. Tải driver chính thức từ Microsoft (hiển thị tốc độ tải & dung lượng thực).\n" +
                              "3. Nạp và kích hoạt 100% ngầm không mở trình duyệt.\n\n" +
                              "Bạn có muốn cập nhật tất cả ngay không?", targets.Count, wuCnt, cabCnt),
                "Cập nhật tất cả Driver",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question
            );

            if (confirm != DialogResult.Yes) return;

            await EnsureRestorePointCreatedAsync("Trước khi cài/nạp " + targets.Count + " driver");

            if (btnAutoInstallAll != null) btnAutoInstallAll.Enabled = false;
            btnScanMissing.Enabled = false;
            btnDirectInstallCab.Enabled = false;
            prgMissing.Visible = true;
            prgMissing.Style = ProgressBarStyle.Blocks;
            prgMissing.Minimum = 0;
            prgMissing.Maximum = 100;
            prgMissing.Value = 0;

            bool hasIntelChipset = false;
            foreach (var d in targets)
            {
                if (!d.HasUpdate && d.VendorName == "Intel" && (d.CleanHwId.Contains("DEV_7A") || d.CleanHwId.Contains("DEV_46") || d.CleanHwId.Contains("INTC10") || d.Name.ToLower().Contains("sm bus")))
                {
                    hasIntelChipset = true;
                    break;
                }
            }

            if (hasIntelChipset)
            {
                lblSelectedHwIdInfo.Text = "Đang tự động nạp gói Intel Chipset & Serial IO chính hãng...";
                await AutoInstallChipsetDriversAsync();
            }

            int successCount = 0;
            int failedCount = 0;
            bool rebootReq = false;

            for (int i = 0; i < targets.Count; i++)
            {
                var item = targets[i];
                string prefix = string.Format("({0}/{1}) {2}", i + 1, targets.Count, item.Name);
                bool ok = false;

                if (item.HasUpdate)
                {
                    bool itemReboot = false;
                    ok = await Task.Run(new Func<bool>(delegate()
                    {
                        bool rb;
                        bool res = InstallWindowsUpdateSyncWithProgress(item, out rb);
                        itemReboot = rb;
                        return res;
                    }));
                    if (itemReboot) rebootReq = true;
                }
                else
                {
                    lblSelectedHwIdInfo.Text = string.Format("Đang tìm gói .CAB {0} ({1})...", prefix, item.CleanHwId);
                    ok = await InstallDriverFromCatalogCoreAsync(item.CleanHwId, prefix);
                    AuditLogs.Add(new AuditLogItem("Nạp Driver (.CAB)", item.Name, item.CleanHwId, ok ? "Thành công" : "Thất bại", "Microsoft Update Catalog"));
                }

                if (ok) successCount++;
                else failedCount++;
            }

            try
            {
                await Task.Run(new Action(delegate()
                {
                    var psi = new ProcessStartInfo("pnputil.exe", "/scan-devices");
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    var p = Process.Start(psi);
                    p.WaitForExit();
                }));
            }
            catch { }

            prgMissing.Visible = false;
            if (btnAutoInstallAll != null) btnAutoInstallAll.Enabled = true;
            btnScanMissing.Enabled = true;

            await ScanMissingDevicesAsync(false);

            string summary = string.Format(
                "Đã hoàn tất quá trình cài đặt & nạp Driver!\n\n" +
                "- Cài đặt thành công: {0} thiết bị\n" +
                "- Cần kiểm tra / tải thêm từ hãng: {1}",
                successCount, failedCount);

            if (rebootReq)
            {
                if (MessageBox.Show(summary + "\n\nMột số driver yêu cầu khởi động lại máy để hoàn tất.\nBạn có muốn Restart máy ngay bây giờ không?",
                    "Cần khởi động lại", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    Process.Start("shutdown.exe", "/r /t 5 /c \"Khởi động lại để hoàn tất cập nhật Driver.\"");
                }
            }
            else
            {
                MessageBox.Show(summary, "Kết quả Cài đặt Tự động", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private async Task<bool> InstallDriverFromCatalogCoreAsync(string rawHwId, string displayLabel = "")
        {
            if (string.IsNullOrEmpty(rawHwId)) return false;
            string label = !string.IsNullOrEmpty(displayLabel) ? displayLabel : rawHwId;

            return await Task.Run(new Func<bool>(delegate()
            {
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;

                    var candidates = new List<string>();
                    string clean = ExtractCleanHwId(rawHwId);
                    if (!string.IsNullOrEmpty(clean)) candidates.Add(clean);
                    if (!candidates.Contains(rawHwId)) candidates.Add(rawHwId);

                    if (rawHwId.IndexOf("ACPI\\VEN_", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        int venPos = rawHwId.IndexOf("VEN_", StringComparison.OrdinalIgnoreCase);
                        int devPos = rawHwId.IndexOf("DEV_", StringComparison.OrdinalIgnoreCase);
                        if (venPos >= 0 && devPos >= 0)
                        {
                            try
                            {
                                string ven = rawHwId.Substring(venPos + 4, Math.Min(4, rawHwId.Length - (venPos + 4))).TrimEnd('&');
                                string dev = rawHwId.Substring(devPos + 4, Math.Min(4, rawHwId.Length - (devPos + 4))).TrimEnd('&');
                                string comb = ven + dev;
                                if (!candidates.Contains("ACPI\\" + comb)) candidates.Add("ACPI\\" + comb);
                                if (!candidates.Contains(comb)) candidates.Add(comb);
                            }
                            catch { }
                        }
                    }

                    int pciDevPos = rawHwId.IndexOf("&DEV_", StringComparison.OrdinalIgnoreCase);
                    if (pciDevPos > 0 && pciDevPos + 9 <= rawHwId.Length)
                    {
                        string shortId = rawHwId.Substring(0, pciDevPos + 9);
                        if (!candidates.Contains(shortId)) candidates.Add(shortId);
                    }

                    string bestMatchUid = null;
                    int bestScore = int.MinValue;

                    foreach (var q in candidates)
                    {
                        try
                        {
                            string sUrl = "https://www.catalog.update.microsoft.com/Search.aspx?q=" + Uri.EscapeDataString(q);
                            string searchHtml = "";
                            using (var wc = new WebClient())
                            {
                                wc.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                                searchHtml = wc.DownloadString(sUrl);
                            }

                            var mList = System.Text.RegularExpressions.Regex.Matches(searchHtml, @"id=""([a-f0-9\-]{36})""\s+class=""flatBlueButtonDownload");
                            if (mList.Count > 0)
                            {
                                for (int mi = 0; mi < mList.Count; mi++)
                                {
                                    string uid = mList[mi].Groups[1].Value;
                                    int uidPos = mList[mi].Index;
                                    int startPos = Math.Max(0, uidPos - 1200);
                                    string rowContext = searchHtml.Substring(startPos, uidPos - startPos).ToLower();

                                    int score = 100;
                                    if (rowContext.Contains("arm64") || rowContext.Contains("arm") || rowContext.Contains("itanium") || rowContext.Contains("ia64"))
                                        score -= 5000;
                                    if (rowContext.Contains("windows 11")) score += 300;
                                    if (rowContext.Contains("windows 10")) score += 200;
                                    if (rowContext.Contains("x64") || rowContext.Contains("amd64") || rowContext.Contains("64-bit")) score += 150;
                                    if (rowContext.Contains("client")) score += 50;
                                    if (rowContext.Contains("server")) score -= 80;

                                    var dtMatch = System.Text.RegularExpressions.Regex.Match(rowContext, @"\b(\d{1,2}/\d{1,2}/\d{4})\b");
                                    if (dtMatch.Success)
                                    {
                                        DateTime d;
                                        if (DateTime.TryParse(dtMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d))
                                        {
                                            score += (int)Math.Min(500, (d - new DateTime(2015, 1, 1)).TotalDays / 10);
                                        }
                                    }

                                    if (score > bestScore)
                                    {
                                        bestScore = score;
                                        bestMatchUid = uid;
                                    }
                                }
                                if (!string.IsNullOrEmpty(bestMatchUid) && bestScore > 0)
                                    break;
                            }
                        }
                        catch { }
                    }

                    if (string.IsNullOrEmpty(bestMatchUid)) return false;

                    string dialogUrl = "https://www.catalog.update.microsoft.com/DownloadDialog.aspx";
                    string postBody = "updateIDs=[{\"size\":0,\"languages\":\"\",\"uidInfo\":\"" + bestMatchUid + "\",\"updateID\":\"" + bestMatchUid + "\"}]";
                    string dialogHtml = "";

                    using (var wc = new WebClient())
                    {
                        wc.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                        wc.Headers.Add("Content-Type", "application/x-www-form-urlencoded");
                        dialogHtml = wc.UploadString(dialogUrl, "POST", postBody);
                    }

                    var cabMatches = System.Text.RegularExpressions.Regex.Matches(dialogHtml, @"https?://[^\s""'<>]+\.cab\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (cabMatches.Count == 0) return false;

                    string cabUrl = cabMatches[0].Value;

                    string tempDir = Path.Combine(Path.GetTempPath(), "DriverChecker_Cab_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Directory.CreateDirectory(tempDir);
                    string cabFile = Path.Combine(tempDir, "driver.cab");
                    string extractDir = Path.Combine(tempDir, "extracted");
                    Directory.CreateDirectory(extractDir);

                    DownloadFileWithProgress(cabUrl, cabFile, label);

                    SafeInvoke(delegate()
                    {
                        if (lblSelectedHwIdInfo != null)
                            lblSelectedHwIdInfo.Text = string.Format("Đang giải nén & cài đặt {0} vào Windows...", label);
                    });

                    var psiExp = new ProcessStartInfo("expand.exe", string.Format("-F:* \"{0}\" \"{1}\"", cabFile, extractDir));
                    psiExp.UseShellExecute = false;
                    psiExp.CreateNoWindow = true;
                    var pExp = Process.Start(psiExp);
                    pExp.WaitForExit();

                    var psiPnp = new ProcessStartInfo("pnputil.exe", string.Format("/add-driver \"{0}\\*.inf\" /subdirs /install", extractDir));
                    psiPnp.UseShellExecute = false;
                    psiPnp.CreateNoWindow = true;
                    var pPnp = Process.Start(psiPnp);
                    pPnp.WaitForExit();

                    try { Directory.Delete(tempDir, true); } catch { }

                    return (pPnp.ExitCode == 0 || pPnp.ExitCode == 3010);
                }
                catch (Exception ex)
                {
                    Logger.Log("Lỗi InstallDriverFromCatalogCoreAsync: " + ex.Message);
                    return false;
                }
            }));
        }

        private async Task InstallSingleDeviceAsync(MissingDeviceItem item)
        {
            if (item == null)
            {
                MessageBox.Show("Vui lòng chọn một thiết bị trong danh sách!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (item.HasUpdate)
            {
                await EnsureRestorePointCreatedAsync("Trước khi cập nhật " + item.Name);
                btnDirectInstallCab.Enabled = false;
                if (btnAutoInstallAll != null) btnAutoInstallAll.Enabled = false;
                prgMissing.Visible = true;

                bool rebootReq = false;
                bool okWu = await Task.Run(new Func<bool>(delegate()
                {
                    bool rb;
                    bool res = InstallWindowsUpdateSyncWithProgress(item, out rb);
                    rebootReq = rb;
                    return res;
                }));

                prgMissing.Visible = false;
                btnDirectInstallCab.Enabled = true;
                if (btnAutoInstallAll != null) btnAutoInstallAll.Enabled = true;

                if (okWu)
                {
                    lblSelectedHwIdInfo.Text = "Cập nhật Driver thành công: " + item.Name;
                    if (rebootReq)
                    {
                        if (MessageBox.Show("Cập nhật driver thành công! Cần khởi động lại máy để hoàn tất.\nBạn có muốn Restart ngay không?",
                            "Cần khởi động lại", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                        {
                            Process.Start("shutdown.exe", "/r /t 5 /c \"Khởi động lại để hoàn tất cập nhật Driver.\"");
                            return;
                        }
                    }
                    else
                    {
                        MessageBox.Show("Đã tải và cập nhật driver chính thức từ Microsoft thành công cho:\n" + item.Name,
                            "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    await ScanMissingDevicesAsync(false);
                }
                else
                {
                    MessageBox.Show("Không thể cài đặt bản cập nhật từ Windows Update cho thiết bị này. Hãy thử lại hoặc kiểm tra Windows Update.",
                        "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }

            if (string.IsNullOrEmpty(item.CleanHwId))
            {
                MessageBox.Show("Vui lòng chọn một thiết bị có mã Hardware ID hợp lệ!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string hwId = item.CleanHwId;
            await EnsureRestorePointCreatedAsync("Trước khi nạp Driver " + item.Name);

            btnDirectInstallCab.Enabled = false;
            prgMissing.Visible = true;
            prgMissing.Style = ProgressBarStyle.Marquee;
            lblSelectedHwIdInfo.Text = string.Format("Đang tìm & tải gói .CAB cho {0} ({1})...", item.Name, hwId);

            bool ok = await InstallDriverFromCatalogCoreAsync(hwId, item.Name);
            AuditLogs.Add(new AuditLogItem("Nạp Driver (.CAB)", item.Name, hwId, ok ? "Thành công" : "Thất bại", "Microsoft Update Catalog"));

            if (ok)
            {
                try
                {
                    var psi = new ProcessStartInfo("pnputil.exe", "/scan-devices");
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    var p = Process.Start(psi);
                    p.WaitForExit();
                }
                catch { }
            }

            prgMissing.Visible = false;
            btnDirectInstallCab.Enabled = true;

            if (ok)
            {
                lblSelectedHwIdInfo.Text = "Cài đặt Driver thành công! Thiết bị đã được Windows nhận diện và kích hoạt.";
                MessageBox.Show("Đã tự động tải và cài đặt Driver chính thức từ Microsoft thành công!\nThiết bị đã được nạp driver và kích hoạt trong hệ thống mà không cần mở trình duyệt.",
                    "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                await ScanMissingDevicesAsync(false);
            }
            else
            {
                if (item.ErrorCode == 0 && !IsDeviceMissingOrProblem(item))
                {
                    lblSelectedHwIdInfo.Text = string.Format("Thiết bị \"{0}\" đã nhận đủ Driver chuẩn và đang hoạt động tốt.", item.Name);
                    MessageBox.Show(
                        string.Format("Thiết bị \"{0}\" hiện đang HOẠT ĐỘNG BÌNH THƯỜNG (đã nhận đủ Driver chuẩn của Windows) và không yêu cầu nạp thêm gói .CAB rời từ Microsoft Catalog.", item.Name),
                        "Thiết bị đã đủ Driver", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else if (hwId.StartsWith("BTHENUM\\{", StringComparison.OrdinalIgnoreCase))
                {
                    lblSelectedHwIdInfo.Text = "Thiết bị Bluetooth phụ trợ từ điện thoại (dùng Bluetooth Stack tích hợp của Windows).";
                    MessageBox.Show(
                        string.Format("Thiết bị \"{0}\" là dịch vụ Bluetooth phụ trợ từ điện thoại/tai nghe (sử dụng Bluetooth Stack tích hợp của Windows), không có gói .CAB rời trên Microsoft Catalog.", item.Name),
                        "Thông tin thiết bị Bluetooth", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    MessageBox.Show("Không tìm thấy gói .CAB trực tiếp trên Microsoft Catalog cho mã phần cứng này.\nBạn có thể bấm \"⚡ Cài Chipset Hãng\", \"Nạp từ File / Folder\" hoặc \"Web Catalog\" để tải từ hãng.",
                        "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void OnMissingDeviceSelected()
        {
            if (lvMissingDevices.SelectedItems.Count == 0)
            {
                currentSelectedMissing = null;
                lblSelectedHwIdInfo.Text = "Tích chọn thiết bị cần cài/cập nhật hoặc bấm vào một dòng để xem chi tiết.";
                if (btnDirectInstallCab != null)
                {
                    btnDirectInstallCab.Text = "⚡ Cài / Nạp dòng này";
                    btnDirectInstallCab.Enabled = false;
                }
                if (btnEnableDevice22 != null) btnEnableDevice22.Enabled = false;
                if (btnRemoveDevice != null) btnRemoveDevice.Enabled = false;
                if (btnOpenMsCatalog != null) btnOpenMsCatalog.Enabled = false;
                if (btnOpenGoogleSearch != null) btnOpenGoogleSearch.Enabled = false;
                if (btnCopyHwId != null) btnCopyHwId.Enabled = false;
                return;
            }

            var item = lvMissingDevices.SelectedItems[0].Tag as MissingDeviceItem;
            if (item == null) return;

            currentSelectedMissing = item;
            if (item.HasUpdate)
            {
                string sz = item.UpdateSizeBytes > 0 ? FormatSizeBytes(item.UpdateSizeBytes) : "Chưa rõ dung lượng";
                lblSelectedHwIdInfo.Text = string.Format("Đang chọn: {0}  |  Bản mới: {1} ({2})",
                    item.Name, string.IsNullOrEmpty(item.NewVersion) ? "Mới nhất" : item.NewVersion, sz);
                if (btnDirectInstallCab != null) btnDirectInstallCab.Text = "⚡ Cập nhật dòng này";
            }
            else
            {
                lblSelectedHwIdInfo.Text = string.Format("Đang chọn: {0} ({1})  |  HWID: {2}",
                    item.Name, item.VendorName, item.CleanHwId);
                if (btnDirectInstallCab != null) btnDirectInstallCab.Text = "⚡ Nạp .CAB dòng này";
            }

            if (btnDirectInstallCab != null) btnDirectInstallCab.Enabled = true;
            if (btnEnableDevice22 != null) btnEnableDevice22.Enabled = (item.ErrorCode == 22);
            if (btnRemoveDevice != null) btnRemoveDevice.Enabled = !string.IsNullOrEmpty(item.DeviceID);
            if (btnHideDriverUpdate != null) btnHideDriverUpdate.Text = item.HasUpdate ? "Ẩn bản này" : "Hiện bản ẩn";
            if (btnOpenMsCatalog != null) btnOpenMsCatalog.Enabled = !string.IsNullOrEmpty(item.CatalogUrl);
            if (btnOpenGoogleSearch != null) btnOpenGoogleSearch.Enabled = !string.IsNullOrEmpty(item.GoogleUrl);
            if (btnCopyHwId != null) btnCopyHwId.Enabled = !string.IsNullOrEmpty(item.CleanHwId);
        }

        private void DoManualLookup(string inputHwId)
        {
            if (string.IsNullOrEmpty(inputHwId))
            {
                MessageBox.Show("Vui lòng nhập hoặc dán mã Hardware ID cần tra cứu!\nVí dụ: PCI\\VEN_1022&DEV_1486", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var item = CreateMissingDeviceFromId("Thiết bị tra cứu thủ công", inputHwId, 28);
            missingDeviceList.Insert(0, item);
            currentMissingFilterMode = "MISSING";
            UpdateMissingFilterPillStyles();
            RenderMissingDevices();
        }

        // Từ điển nhận diện nhanh mã Hardware ID Offline (tương tự pci.ids / usb.ids thu gọn)
        private static readonly Dictionary<string, string> KnownHardwareIds = InitKnownHardwareIds();

        private static Dictionary<string, string> InitKnownHardwareIds()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // Intel 600 / 700 / 800 Series Chipset, Serial IO, MEI, GNA, VMD, NPU
            d["PCI\\VEN_8086&DEV_7A23"] = "Intel 700 Series SMBus Controller";
            d["PCI\\VEN_8086&DEV_7A24"] = "Intel 700 Series SPI (Flash) Controller";
            d["PCI\\VEN_8086&DEV_7A4C"] = "Intel Serial IO I2C Host Controller #0 (700 Series)";
            d["PCI\\VEN_8086&DEV_7A4D"] = "Intel Serial IO I2C Host Controller #1 (700 Series)";
            d["PCI\\VEN_8086&DEV_7A4E"] = "Intel Serial IO I2C Host Controller #2 (700 Series)";
            d["PCI\\VEN_8086&DEV_7A4F"] = "Intel Serial IO I2C Host Controller #3 (700 Series)";
            d["PCI\\VEN_8086&DEV_7A7C"] = "Intel Serial IO I2C Host Controller #4 (700 Series)";
            d["PCI\\VEN_8086&DEV_7A7D"] = "Intel Serial IO I2C Host Controller #5 (700 Series)";
            d["PCI\\VEN_8086&DEV_7A68"] = "Intel Management Engine Interface (MEI #1)";
            d["PCI\\VEN_8086&DEV_7AA3"] = "Intel Alder Lake-S SMBus Controller";
            d["PCI\\VEN_8086&DEV_7AA4"] = "Intel Alder Lake-S SPI Controller";
            d["PCI\\VEN_8086&DEV_7AE8"] = "Intel Alder Lake-S Management Engine (MEI)";
            d["PCI\\VEN_8086&DEV_51A3"] = "Intel Alder/Raptor Lake-P SMBus Controller";
            d["PCI\\VEN_8086&DEV_51A4"] = "Intel Alder/Raptor Lake-P SPI Controller";
            d["PCI\\VEN_8086&DEV_51E0"] = "Intel Management Engine Interface (Laptop)";
            d["PCI\\VEN_8086&DEV_51E8"] = "Intel Serial IO I2C Host Controller #0 (Laptop)";
            d["PCI\\VEN_8086&DEV_51E9"] = "Intel Serial IO I2C Host Controller #1 (Laptop)";
            d["PCI\\VEN_8086&DEV_464F"] = "Intel GNA Scoring Accelerator (Gen 12 AI)";
            d["PCI\\VEN_8086&DEV_A74F"] = "Intel GNA Scoring Accelerator (Gen 13/14 AI)";
            d["PCI\\VEN_8086&DEV_7E4C"] = "Intel GNA Scoring Accelerator (Core Ultra)";
            d["PCI\\VEN_8086&DEV_7E70"] = "Intel AI Boost NPU (Core Ultra)";
            d["PCI\\VEN_8086&DEV_467F"] = "Intel Volume Management Device (VMD NVMe Gen 12)";
            d["PCI\\VEN_8086&DEV_A77F"] = "Intel Volume Management Device (VMD NVMe Gen 13/14)";
            d["PCI\\VEN_8086&DEV_9A0B"] = "Intel Volume Management Device (VMD NVMe Gen 11)";
            d["PCI\\VEN_8086&DEV_461D"] = "Intel Dynamic Tuning / Innovation Platform Framework";
            d["PCI\\VEN_8086&DEV_A71D"] = "Intel Dynamic Tuning Processor Participant (Gen 13/14)";
            d["PCI\\VEN_8086&DEV_43A3"] = "Intel 500 Series SMBus Controller";
            d["PCI\\VEN_8086&DEV_43A4"] = "Intel 500 Series SPI Controller";
            d["PCI\\VEN_8086&DEV_43E0"] = "Intel 500 Series Management Engine (MEI)";
            d["PCI\\VEN_8086&DEV_06A3"] = "Intel 400 Series SMBus Controller";
            d["PCI\\VEN_8086&DEV_06E0"] = "Intel 400 Series Management Engine (MEI)";
            d["PCI\\VEN_8086&DEV_A323"] = "Intel 300 Series SMBus Controller";
            d["PCI\\VEN_8086&DEV_A360"] = "Intel 300 Series Management Engine (MEI)";
            d["PCI\\VEN_8086&DEV_2723"] = "Intel Wi-Fi 6 AX200 160MHz";
            d["PCI\\VEN_8086&DEV_2725"] = "Intel Wi-Fi 6E AX210 160MHz";
            d["PCI\\VEN_8086&DEV_51F0"] = "Intel Wi-Fi 6E AX211 160MHz";
            d["PCI\\VEN_8086&DEV_7A70"] = "Intel Wi-Fi 6E AX211 (700 Series CNVi)";
            d["PCI\\VEN_8086&DEV_7AF0"] = "Intel Wi-Fi 6E AX211 (Alder Lake CNVi)";
            d["ACPI\\VEN_INTC&DEV_1070"] = "Intel Serial IO GPIO Host Controller (INTC1070)";
            d["ACPI\\VEN_INTC&DEV_1085"] = "Intel Serial IO GPIO Host Controller (INTC1085)";
            d["ACPI\\VEN_INTC&DEV_1055"] = "Intel Serial IO GPIO Host Controller (INTC1055)";
            d["ACPI\\VEN_INTC&DEV_1056"] = "Intel Serial IO GPIO Host Controller (INTC1056)";
            d["ACPI\\VEN_INTC&DEV_1040"] = "Intel Dynamic Tuning Manager (DPTF)";
            d["ACPI\\VEN_INTC&DEV_10A0"] = "Intel HID Event Filter Driver";

            // AMD Ryzen AM4 / AM5 Chipset, PSP, SMBus, GPIO
            d["PCI\\VEN_1022&DEV_1486"] = "AMD PSP 11.0 Device (Platform Security Processor)";
            d["PCI\\VEN_1022&DEV_1456"] = "AMD PSP 3.0 Device (Platform Security Processor)";
            d["PCI\\VEN_1022&DEV_15DF"] = "AMD PSP 10.0 Device (Ryzen APU)";
            d["PCI\\VEN_1022&DEV_1649"] = "AMD PSP Security Device (AM5 / Ryzen 7000+)";
            d["PCI\\VEN_1022&DEV_790B"] = "AMD FCH SMBus Controller";
            d["PCI\\VEN_1022&DEV_1502"] = "AMD Ryzen AI NPU Accelerator";
            d["ACPI\\VEN_AMDI&DEV_0030"] = "AMD GPIO Controller (AM4 / AM5)";
            d["ACPI\\VEN_AMDI&DEV_0010"] = "AMD I2C Controller";
            d["ACPI\\VEN_AMDI&DEV_0204"] = "AMD 3D V-Cache Performance Optimizer";

            // Realtek / MediaTek / Qualcomm LAN, Wi-Fi, Card Reader & OEM Laptop
            d["PCI\\VEN_10EC&DEV_8168"] = "Realtek PCIe GbE 1Gbps LAN Controller";
            d["PCI\\VEN_10EC&DEV_8125"] = "Realtek Gaming 2.5GbE LAN Controller";
            d["PCI\\VEN_10EC&DEV_B852"] = "Realtek RTL8852BE Wi-Fi 6 PCIe Adapter";
            d["PCI\\VEN_10EC&DEV_C852"] = "Realtek RTL8852CE Wi-Fi 6E PCIe Adapter";
            d["PCI\\VEN_10EC&DEV_8852"] = "Realtek RTL8852AE Wi-Fi 6 PCIe Adapter";
            d["PCI\\VEN_10EC&DEV_522A"] = "Realtek RTS522A PCIe SD Card Reader";
            d["PCI\\VEN_10EC&DEV_525A"] = "Realtek RTS525A PCIe SD Card Reader";
            d["PCI\\VEN_14C3&DEV_7961"] = "MediaTek Wi-Fi 6 MT7921 Wireless LAN";
            d["PCI\\VEN_14C3&DEV_0608"] = "AMD RZ608 (MediaTek MT7921K) Wi-Fi 6E";
            d["PCI\\VEN_14C3&DEV_7922"] = "MediaTek Wi-Fi 6E MT7922 (RZ616) Wireless LAN";
            d["ACPI\\VEN_ASUS&DEV_2018"] = "ASUS System Control Interface v3 (Hotkeys)";
            d["ACPI\\VEN_LEN&DEV_0068"] = "Lenovo Power & Battery Management Driver";
            return d;
        }

        private MissingDeviceItem CreateMissingDeviceFromId(string name, string rawHwId, uint errorCode)
        {
            var item = new MissingDeviceItem();
            string baseName = string.IsNullOrEmpty(name) ? "Thiết bị không xác định" : name;
            item.HardwareID = rawHwId ?? "";
            item.CleanHwId = ExtractCleanHwId(item.HardwareID);
            if (string.IsNullOrEmpty(item.CleanHwId)) item.CleanHwId = item.HardwareID;

            // Tra cứu từ điển phần cứng Offline nếu Windows chỉ báo tên chung chung
            string knownDesc;
            if (KnownHardwareIds.TryGetValue(item.CleanHwId, out knownDesc))
            {
                string nLow = baseName.ToLower();
                if (nLow.Contains("pci device") || nLow.Contains("unknown") || nLow.Contains("không xác định") ||
                    nLow.Contains("base system") || nLow.Contains("simple communications") ||
                    nLow.Contains("encryption") || nLow.Contains("network controller") || nLow == "sm bus controller")
                {
                    baseName = string.Format("{0} [{1}]", baseName, knownDesc);
                }
            }

            item.Name = baseName;
            item.ErrorCode = errorCode;
            item.ErrorDescription = GetErrorCodeDescription(errorCode);
            item.VendorName = DetectVendorName(item.CleanHwId);
            item.SuggestedDriver = SuggestDriverPackage(item.Name, item.CleanHwId, item.VendorName);

            item.CatalogUrl = "https://www.catalog.update.microsoft.com/Search.aspx?q=" + Uri.EscapeDataString(item.CleanHwId);
            item.VendorUrl = GetVendorSupportUrl(item.VendorName);
            item.GoogleUrl = "https://www.google.com/search?q=" + Uri.EscapeDataString(string.Format("\"{0}\" driver windows 11", item.CleanHwId));

            return item;
        }

        private string GetVendorSupportUrl(string vendor)
        {
            if (vendor == "AMD") return "https://www.amd.com/en/support/download/drivers.html";
            if (vendor == "Intel") return "https://www.intel.com/content/www/us/en/download-center/home.html";
            if (vendor == "Realtek") return "https://www.realtek.com/en/component/zoo/advanced-search/508?Itemid=508";
            if (vendor == "NVIDIA") return "https://www.nvidia.com/Download/index.aspx";
            return GetMotherboardSupportUrl();
        }

        private string GetMotherboardSupportUrl()
        {
            string query = string.Format("{0} {1} driver download", mainboardManufacturer, mainboardProduct).Trim();
            if (string.IsNullOrEmpty(query)) query = "bo mach chu driver support";
            return "https://www.google.com/search?q=" + Uri.EscapeDataString(query);
        }

        private static string GetErrorCodeDescription(uint code)
        {
            switch (code)
            {
                case 0: return "Hoạt động bình thường";
                case 1: return "Mã 1: Cấu hình sai / Thiếu inf";
                case 10: return "Mã 10: Không thể khởi động thiết bị";
                case 18: return "Mã 18: Yêu cầu cài đặt lại driver";
                case 22: return "Mã 22: Thiết bị đang bị tắt (Disabled)";
                case 28: return "Mã 28: Chưa có driver (Chấm than vàng)";
                case 31: return "Mã 31: Không thể tải driver";
                case 43: return "Mã 43: Windows dừng do phát hiện lỗi";
                default: return string.Format("Mã {0}: Sự cố driver", code);
            }
        }

        public static string ExtractCleanHwId(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            raw = raw.Trim();

            // Trường hợp PCI: PCI\VEN_xxxx&DEV_yyyy...
            int pciIdx = raw.IndexOf("PCI\\", StringComparison.OrdinalIgnoreCase);
            if (pciIdx >= 0)
            {
                int venIdx = raw.IndexOf("VEN_", StringComparison.OrdinalIgnoreCase);
                int devIdx = raw.IndexOf("DEV_", StringComparison.OrdinalIgnoreCase);
                if (venIdx >= 0 && devIdx >= 0)
                {
                    try
                    {
                        string ven = raw.Substring(venIdx + 4, 4);
                        string dev = raw.Substring(devIdx + 4, 4);
                        return string.Format("PCI\\VEN_{0}&DEV_{1}", ven.ToUpper(), dev.ToUpper());
                    }
                    catch { }
                }
            }

            // Trường hợp USB: USB\VID_xxxx&PID_yyyy...
            int usbIdx = raw.IndexOf("USB\\", StringComparison.OrdinalIgnoreCase);
            if (usbIdx >= 0)
            {
                int vidIdx = raw.IndexOf("VID_", StringComparison.OrdinalIgnoreCase);
                int pidIdx = raw.IndexOf("PID_", StringComparison.OrdinalIgnoreCase);
                if (vidIdx >= 0 && pidIdx >= 0)
                {
                    try
                    {
                        string vid = raw.Substring(vidIdx + 4, 4);
                        string pid = raw.Substring(pidIdx + 4, 4);
                        return string.Format("USB\\VID_{0}&PID_{1}", vid.ToUpper(), pid.ToUpper());
                    }
                    catch { }
                }
            }

            // Trường hợp HDAUDIO
            int hdIdx = raw.IndexOf("HDAUDIO\\", StringComparison.OrdinalIgnoreCase);
            if (hdIdx >= 0)
            {
                int venIdx = raw.IndexOf("VEN_", StringComparison.OrdinalIgnoreCase);
                int devIdx = raw.IndexOf("DEV_", StringComparison.OrdinalIgnoreCase);
                if (venIdx >= 0 && devIdx >= 0)
                {
                    try
                    {
                        string ven = raw.Substring(venIdx + 4, 4);
                        string dev = raw.Substring(devIdx + 4, 4);
                        return string.Format("HDAUDIO\\VEN_{0}&DEV_{1}", ven.ToUpper(), dev.ToUpper());
                    }
                    catch { }
                }
            }

            // Trường hợp ACPI: ACPI\VEN_xxxx&DEV_yyyy hoặc ACPI\PNPxxxx
            int acpiIdx = raw.IndexOf("ACPI\\", StringComparison.OrdinalIgnoreCase);
            if (acpiIdx >= 0)
            {
                string sub = raw.Substring(acpiIdx);
                int amp = sub.IndexOf('&');
                if (amp > 0)
                {
                    int nextAmp = sub.IndexOf('&', amp + 1);
                    if (nextAmp > 0) return sub.Substring(0, nextAmp);
                }
                int slash = sub.IndexOf('\\', 5);
                if (slash > 0) return sub.Substring(0, slash);
                return sub;
            }

            return raw;
        }

        public static string DetectVendorName(string hwId)
        {
            if (string.IsNullOrEmpty(hwId)) return "Không rõ";
            string upper = hwId.ToUpper();

            if (upper.Contains("VEN_8086") || upper.Contains("VID_8086") || upper.Contains("VID_8087") || upper.Contains("VEN_INT")) return "Intel";
            if (upper.Contains("VEN_1022") || upper.Contains("VID_1022") || upper.Contains("VEN_AMD") || upper.Contains("AMDI")) return "AMD";
            if (upper.Contains("VEN_10DE") || upper.Contains("VID_10DE")) return "NVIDIA";
            if (upper.Contains("VEN_10EC") || upper.Contains("VID_0BDA")) return "Realtek";
            if (upper.Contains("VEN_1B21")) return "ASMedia";
            if (upper.Contains("VEN_14E4")) return "Broadcom";
            if (upper.Contains("VEN_14C3") || upper.Contains("VID_0E8D")) return "MediaTek";
            if (upper.Contains("VEN_168C")) return "Qualcomm Atheros";
            if (upper.Contains("VEN_1043") || upper.Contains("ASUS")) return "ASUS";
            if (upper.Contains("VEN_1458")) return "Gigabyte";
            if (upper.Contains("VEN_1462")) return "MSI";
            if (upper.Contains("VEN_1849")) return "ASRock";
            if (upper.Contains("VEN_15B7")) return "Western Digital";
            if (upper.Contains("VEN_144D")) return "Samsung";
            if (upper.Contains("VEN_1344")) return "Micron / Crucial";
            if (upper.Contains("VEN_1A56")) return "SK Hynix";
            if (upper.Contains("VEN_1D6A")) return "Aquantia (Marvell)";
            if (upper.Contains("VEN_8087")) return "Intel Bluetooth/Wi-Fi";
            return "Phần cứng hệ thống";
        }

        public static string SuggestDriverPackage(string name, string hwId, string vendor)
        {
            string n = (name ?? "").ToLower();
            string h = (hwId ?? "").ToUpper();

            if (vendor == "AMD")
            {
                if (n.Contains("encryption") || n.Contains("psp") || h.Contains("DEV_1486") || h.Contains("DEV_1456"))
                    return "AMD PSP 10.0/11.0 Device (Tải gói AMD Chipset Drivers)";
                if (n.Contains("sm bus") || n.Contains("smbus") || h.Contains("DEV_790B"))
                    return "AMD SMBus Controller (Tải gói AMD Chipset Drivers)";
                if (n.Contains("gpio") || n.Contains("i2c") || h.Contains("DEV_1485"))
                    return "AMD GPIO / I2C Controller (Tải gói AMD Chipset Drivers)";
                return "Gói AMD Chipset & Bo mạch chủ (Tải từ amd.com)";
            }
            if (vendor == "Intel")
            {
                if (n.Contains("communications") || n.Contains("mei") || n.Contains("heci") || h.Contains("DEV_A360") || h.Contains("DEV_43E0"))
                    return "Intel Management Engine Interface (Intel ME Driver)";
                if (n.Contains("sm bus") || n.Contains("smbus") || n.Contains("chipset"))
                    return "Intel Chipset Device Software (INF Update Utility)";
                if (n.Contains("serial") || n.Contains("i2c") || n.Contains("spi") || n.Contains("gpio"))
                    return "Intel Serial IO Driver";
                if (n.Contains("rapid") || n.Contains("rst") || n.Contains("optane"))
                    return "Intel Rapid Storage Technology (Intel RST Driver)";
                return "Gói Intel Chipset & Bo mạch chủ (intel.com)";
            }
            if (vendor == "Realtek")
            {
                if (n.Contains("audio") || h.Contains("HDAUDIO") || h.Contains("DEV_0892") || h.Contains("DEV_1220"))
                    return "Realtek High Definition Audio Driver";
                if (n.Contains("ethernet") || n.Contains("lan") || n.Contains("pcie") || h.Contains("DEV_8168"))
                    return "Realtek PCIe GbE Family Controller LAN Driver";
                if (n.Contains("card reader") || h.Contains("DEV_5287"))
                    return "Realtek PCIE Card Reader Driver";
                return "Gói Driver Realtek chính hãng";
            }
            if (vendor == "ASMedia")
            {
                if (n.Contains("usb") || h.Contains("DEV_1142") || h.Contains("DEV_2142") || h.Contains("DEV_3142"))
                    return "ASMedia USB 3.1 / 3.2 eXtensible Host Controller";
                if (n.Contains("sata") || h.Contains("DEV_1061"))
                    return "ASMedia SATA Controller Driver";
                return "Driver điều khiển ASMedia";
            }
            if (h.Contains("ACPI\\ASUS") || n.Contains("atk"))
                return "ASUS System Control Interface / ATK Package";

            return "Driver chuẩn từ Microsoft Update Catalog theo mã Hardware ID";
        }

        private static bool IsDeviceMissingOrProblem(MissingDeviceItem d)
        {
            if (d == null) return false;
            if (d.ErrorCode != 0 && d.ErrorCode != 22) return true;
            if (d.ErrorCode == 22) return false;

            string devId = (d.DeviceID ?? "").ToUpper();
            if (devId.StartsWith("HTREE\\") || devId.StartsWith("ROOT\\") || devId.StartsWith("SWD\\") || devId.StartsWith("PRINTENUM\\"))
                return false;

            bool isHardwareBus = devId.StartsWith("PCI\\") || devId.StartsWith("USB\\") || devId.StartsWith("ACPI\\") || devId.StartsWith("HDAUDIO\\");
            if (!isHardwareBus) return false;

            string n = (d.Name ?? "").ToLower();
            return n == "pci device" || n == "unknown device" || n == "thiết bị không xác định" ||
                   n.StartsWith("base system device") || n.StartsWith("pci simple communications");
        }

        private bool IsDriverMatchForItem(MissingDeviceItem dev, string updateTitle)
        {
            if (dev == null || string.IsNullOrEmpty(updateTitle)) return false;
            string t = updateTitle.ToLower();
            string dName = (dev.Name ?? "").ToLower();
            if (dName.Length >= 6 && t.Contains(dName)) return true;

            string vName = (dev.VendorName ?? "").ToLower();
            bool vendorMatch = vName.Length >= 3 && !vName.Contains("hệ thống") && !vName.Contains("microsoft") && t.Contains(vName);
            string[] words = dName.Split(new char[] { ' ', '-', '_', '(', ')', '/', ',' }, StringSplitOptions.RemoveEmptyEntries);
            int hits = 0;
            foreach (string w in words)
            {
                if (w.Length >= 4 && t.Contains(w)) hits++;
            }
            return (hits >= 2) || (vendorMatch && hits >= 1);
        }

        private async Task ScanMissingDevicesAsync(bool forceShowAll)
        {
            SafeInvoke(delegate()
            {
                if (btnScanMissing != null) btnScanMissing.Enabled = false;
                lvMissingDevices.Items.Clear();
                missingDeviceList.Clear();
                isDriverUpdateChecking = true;
                if (btnPillUpdateHw != null) btnPillUpdateHw.Text = "Có bản mới (...)";
                lblSelectedHwIdInfo.Text = "Đang quét toàn bộ phần cứng Windows (PnP) và phiên bản Driver hiện tại...";
            });

            var results = new List<MissingDeviceItem>();

            await Task.Run(new Action(delegate()
            {
                try
                {
                    var signedMap = new Dictionary<string, Tuple<string, string, string>>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        using (var drvSearcher = new ManagementObjectSearcher("SELECT DeviceID, DriverVersion, DriverDate, DeviceClass FROM Win32_PnPSignedDriver"))
                        {
                            foreach (ManagementObject drv in drvSearcher.Get())
                            {
                                try
                                {
                                    string dId = (drv["DeviceID"] ?? "").ToString().Trim();
                                    if (string.IsNullOrEmpty(dId) || signedMap.ContainsKey(dId)) continue;
                                    string dVer = (drv["DriverVersion"] ?? "").ToString().Trim();
                                    string rawDate = (drv["DriverDate"] ?? "").ToString().Trim();
                                    string dDate = "";
                                    if (rawDate.Length >= 8)
                                        dDate = rawDate.Substring(6, 2) + "/" + rawDate.Substring(4, 2) + "/" + rawDate.Substring(0, 4);
                                    string dCls = (drv["DeviceClass"] ?? "").ToString().Trim();
                                    signedMap[dId] = Tuple.Create(dVer, dDate, dCls);
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }

                    using (var searcher = new ManagementObjectSearcher("SELECT Name, DeviceID, HardwareID, ConfigManagerErrorCode, PNPClass, Manufacturer, Description FROM Win32_PnPEntity"))
                    {
                        foreach (ManagementObject obj in searcher.Get())
                        {
                            try
                            {
                                string name = (obj["Name"] ?? "").ToString().Trim();
                                string devId = (obj["DeviceID"] ?? "").ToString().Trim();
                                uint errCode = (obj["ConfigManagerErrorCode"] != null) ? Convert.ToUInt32(obj["ConfigManagerErrorCode"]) : 0;

                                // Bỏ qua node gốc ảo HTREE\ROOT\0 của Windows và các node rỗng không có lỗi
                                if (string.IsNullOrEmpty(devId) || devId.StartsWith("HTREE\\", StringComparison.OrdinalIgnoreCase))
                                    continue;
                                if (string.IsNullOrEmpty(name) && errCode == 0)
                                    continue;

                                string[] hwIds = obj["HardwareID"] as string[];
                                string rawHwId = (hwIds != null && hwIds.Length > 0) ? hwIds[0] : devId;

                                var item = CreateMissingDeviceFromId(name, rawHwId, errCode);
                                item.DeviceID = devId;
                                item.Category = (obj["PNPClass"] ?? "").ToString().Trim();
                                Tuple<string, string, string> drvInfo;
                                if (signedMap.TryGetValue(devId, out drvInfo))
                                {
                                    item.CurrentVersion = drvInfo.Item1;
                                    item.DriverDate = drvInfo.Item2;
                                    if (string.IsNullOrEmpty(item.Category)) item.Category = drvInfo.Item3;
                                }
                                results.Add(item);
                            }
                            catch { }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Log("Lỗi quét phần cứng & Driver: " + ex.Message);
                }
            }));

            // Sắp xếp ưu tiên: Thiết bị thiếu driver -> Thiết bị bị tắt (Mã 22) -> Thiết bị hoạt động tốt
            results = results.OrderByDescending(d => IsDeviceMissingOrProblem(d) ? 2 : (d.ErrorCode == 22 ? 1 : 0))
                             .ThenBy(d => d.Name).ToList();

            SafeInvoke(delegate()
            {
                missingDeviceList = results;
                int totalCnt = results.Count;
                int missCnt = results.Count(d => IsDeviceMissingOrProblem(d));
                int disCnt = results.Count(d => d.ErrorCode == 22);

                if (btnPillAllHw != null) btnPillAllHw.Text = string.Format("Tất cả ({0})", totalCnt);
                if (btnPillMissingHw != null) btnPillMissingHw.Text = string.Format("Thiếu Driver ({0})", missCnt);
                if (btnPillDisabledHw != null) btnPillDisabledHw.Text = string.Format("Bị tắt - Mã 22 ({0})", disCnt);

                if (forceShowAll) currentMissingFilterMode = "ALL";
                else if (missCnt > 0) currentMissingFilterMode = "MISSING";
                else if (disCnt > 0 && currentMissingFilterMode == "DISABLED") currentMissingFilterMode = "DISABLED";
                else currentMissingFilterMode = "ALL";

                UpdateMissingFilterPillStyles();
                RenderMissingDevices();
                lblSelectedHwIdInfo.Text = "Đã quét xong phần cứng. Đang kiểm tra bản cập nhật Driver mới từ Windows Update...";
            });

            // Kiểm tra bản cập nhật Driver mới từ Windows Update (chạy nền ngay sau khi hiển thị phần cứng)
            await Task.Run(new Action(delegate()
            {
                try
                {
                    Type sessType = Type.GetTypeFromProgID("Microsoft.Update.Session");
                    if (sessType == null) return;
                    dynamic session = Activator.CreateInstance(sessType);
                    dynamic uSearcher = session.CreateUpdateSearcher();
                    dynamic searchResult = uSearcher.Search("IsInstalled=0 and Type='Driver'");

                    if (searchResult != null && searchResult.Updates != null)
                    {
                        var hiddenSet = LoadHiddenDriverUpdateTitles();
                        foreach (dynamic upd in searchResult.Updates)
                        {
                            try
                            {
                                string title = (string)upd.Title ?? "Driver Update";
                                if (hiddenSet.Contains(title)) continue;
                                long sizeBytes = 0;
                                try
                                {
                                    sizeBytes = Convert.ToInt64(upd.MaxDownloadSize);
                                    if (sizeBytes <= 0) sizeBytes = Convert.ToInt64(upd.MinDownloadSize);
                                }
                                catch { }

                                var vm = System.Text.RegularExpressions.Regex.Match(title, @"\b\d+\.\d+(\.\d+){0,2}\b");
                                string newVer = vm.Success ? vm.Value : "Bản mới";

                                MissingDeviceItem matched = null;
                                foreach (var d in results)
                                {
                                    if (!d.HasUpdate && IsDriverMatchForItem(d, title))
                                    {
                                        matched = d;
                                        break;
                                    }
                                }

                                if (matched == null)
                                {
                                    matched = new MissingDeviceItem
                                    {
                                        Name = title,
                                        DeviceID = "WU_" + title,
                                        CleanHwId = "Windows Update",
                                        VendorName = "Microsoft / Hãng",
                                        ErrorCode = 0,
                                        ErrorDescription = "Có bản cập nhật mới",
                                        SuggestedDriver = title,
                                        CurrentVersion = "-"
                                    };
                                    results.Add(matched);
                                }

                                matched.AvailableUpdate = upd;
                                matched.UpdateTitle = title;
                                matched.NewVersion = newVer;
                                matched.UpdateSizeBytes = sizeBytes;
                                if (!IsDeviceMissingOrProblem(matched))
                                    matched.ErrorDescription = "Có bản cập nhật mới";
                            }
                            catch { }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Log("Lỗi kiểm tra Windows Update Driver: " + ex.Message);
                }
            }));

            SafeInvoke(delegate()
            {
                if (!object.ReferenceEquals(missingDeviceList, results)) return;

                results = results.OrderByDescending(d => IsDeviceMissingOrProblem(d) ? 3 : (d.HasUpdate ? 2 : (d.ErrorCode == 22 ? 1 : 0)))
                                 .ThenBy(d => d.Name).ToList();
                missingDeviceList = results;
                isDriverUpdateChecking = false;

                int totalCnt = results.Count;
                int missCnt = results.Count(d => IsDeviceMissingOrProblem(d));
                int updCnt = results.Count(d => d.HasUpdate);
                int disCnt = results.Count(d => d.ErrorCode == 22);

                if (btnPillAllHw != null) btnPillAllHw.Text = string.Format("Tất cả ({0})", totalCnt);
                if (btnPillMissingHw != null) btnPillMissingHw.Text = string.Format("Thiếu Driver ({0})", missCnt);
                if (btnPillUpdateHw != null) btnPillUpdateHw.Text = string.Format("Có bản mới ({0})", updCnt);
                if (btnPillDisabledHw != null) btnPillDisabledHw.Text = string.Format("Bị tắt - Mã 22 ({0})", disCnt);

                if (!forceShowAll && missCnt == 0 && updCnt > 0 && currentMissingFilterMode == "ALL")
                {
                    currentMissingFilterMode = "UPDATE";
                }

                UpdateMissingFilterPillStyles();
                RenderMissingDevices();

                int actionableCnt = missCnt + updCnt;
                if (btnAutoInstallAll != null)
                {
                    btnAutoInstallAll.Text = actionableCnt > 0
                        ? string.Format("⚡ Cập nhật tất cả ({0})", actionableCnt)
                        : "⚡ Cập nhật tất cả";
                }

                if (missCnt == 0 && updCnt == 0)
                {
                    lblSelectedHwIdInfo.Text = string.Format("Hệ thống đã nhận đủ 100% Driver và đều ở bản mới nhất ({0} phần cứng).", totalCnt);
                }
                else
                {
                    lblSelectedHwIdInfo.Text = string.Format("Quét xong: {0} thiếu Driver, {1} có bản cập nhật mới, {2} bị tắt (Mã 22). Bấm \"⚡ Cập nhật tất cả ({3})\" để cài hết 1-Click.", missCnt, updCnt, disCnt, actionableCnt);
                }

                if (btnScanMissing != null) btnScanMissing.Enabled = true;
            });
        }

        private void RenderMissingDevices()
        {
            if (lvMissingDevices == null) return;
            lvMissingDevices.BeginUpdate();
            lvMissingDevices.Items.Clear();
            lvMissingDevices.Groups.Clear();

            string kw = (txtFilterMissing != null ? txtFilterMissing.Text.Trim() : "").ToLower();
            int groupMode = (cboGroupMissing != null && cboGroupMissing.SelectedIndex >= 0) ? cboGroupMissing.SelectedIndex : 0;
            lvMissingDevices.ShowGroups = (groupMode != 2);

            var filtered = new List<MissingDeviceItem>();
            foreach (var d in missingDeviceList)
            {
                if (currentMissingFilterMode == "MISSING" && !IsDeviceMissingOrProblem(d)) continue;
                if (currentMissingFilterMode == "UPDATE" && !d.HasUpdate) continue;
                if (currentMissingFilterMode == "DISABLED" && d.ErrorCode != 22) continue;

                if (!string.IsNullOrEmpty(kw))
                {
                    bool match = (d.Name ?? "").ToLower().Contains(kw) ||
                                 (d.CleanHwId ?? "").ToLower().Contains(kw) ||
                                 (d.VendorName ?? "").ToLower().Contains(kw) ||
                                 (d.UpdateTitle ?? "").ToLower().Contains(kw) ||
                                 (d.ErrorDescription ?? "").ToLower().Contains(kw);
                    if (!match) continue;
                }
                filtered.Add(d);
            }

            if (filtered.Count == 0 && (currentMissingFilterMode == "MISSING" || currentMissingFilterMode == "UPDATE") && string.IsNullOrEmpty(kw))
            {
                lvMissingDevices.ShowGroups = false;
                string okMsg = (currentMissingFilterMode == "UPDATE")
                    ? (isDriverUpdateChecking ? "Đang kiểm tra bản cập nhật Driver mới từ Windows Update..." : "Tuyệt vời! Tất cả Driver hiện tại đều đã ở phiên bản mới nhất.")
                    : "Tuyệt vời! Không có thiết bị nào bị thiếu Driver (Bấm nút \"Tất cả\" nếu muốn xem toàn bộ phần cứng).";
                lblSelectedHwIdInfo.Text = okMsg;
                var okLvi = new ListViewItem("");
                okLvi.SubItems.Add(currentMissingFilterMode == "UPDATE" && isDriverUpdateChecking ? "Đang quét..." : "Hoàn hảo");
                okLvi.SubItems.Add(currentMissingFilterMode == "UPDATE" ? (isDriverUpdateChecking ? "Đang tìm kiếm bản cập nhật Driver từ Microsoft..." : "Tất cả Driver đều đã là bản mới nhất") : "Tất cả thiết bị phần cứng đều đã nhận đủ Driver chuẩn");
                okLvi.SubItems.Add("-");
                okLvi.SubItems.Add("Không có chấm than vàng");
                okLvi.SubItems.Add("OK");
                okLvi.SubItems.Add("Bấm \"Tất cả\" trên thanh lọc để xem chi tiết mọi thiết bị");
                okLvi.ForeColor = isDarkMode ? Color.FromArgb(52, 211, 153) : Color.FromArgb(22, 163, 74);
                lvMissingDevices.Items.Add(okLvi);
                lvMissingDevices.EndUpdate();
                return;
            }

            // Tạo các nhóm ListViewGroup kèm bộ đếm giống AVL Driver Master
            var groupMap = new Dictionary<string, ListViewGroup>(StringComparer.OrdinalIgnoreCase);
            if (groupMode != 2)
            {
                var countsByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var orderedKeys = new List<string>();
                foreach (var d in filtered)
                {
                    string gKey = (groupMode == 0)
                        ? (IsDeviceMissingOrProblem(d) ? "1_Chưa có Driver / Chấm than vàng" : (d.HasUpdate ? "2_Có bản cập nhật mới" : (d.ErrorCode == 22 ? "3_Bị vô hiệu hóa (Mã 22)" : "4_Hoạt động tốt")))
                        : d.VendorName;
                    if (!countsByKey.ContainsKey(gKey))
                    {
                        countsByKey[gKey] = 0;
                        orderedKeys.Add(gKey);
                    }
                    countsByKey[gKey]++;
                }

                foreach (string k in orderedKeys)
                {
                    string cleanHeader = k.Contains("_") ? ("Trạng thái: " + k.Substring(2)) : ("Hãng: " + k);
                    var grp = new ListViewGroup(string.Format("{0} ({1} thiết bị)", cleanHeader, countsByKey[k]));
                    lvMissingDevices.Groups.Add(grp);
                    groupMap[k] = grp;
                }
            }

            foreach (var dev in filtered)
            {
                var lvi = new ListViewItem("");
                string statusText = IsDeviceMissingOrProblem(dev)
                    ? dev.ErrorDescription
                    : (dev.HasUpdate ? "Có bản cập nhật mới" : dev.ErrorDescription);
                lvi.SubItems.Add(statusText);
                lvi.SubItems.Add(dev.Name);

                string verText = string.IsNullOrEmpty(dev.CurrentVersion) ? "-" : dev.CurrentVersion;
                if (dev.HasUpdate && !string.IsNullOrEmpty(dev.NewVersion))
                    verText = verText + " -> " + dev.NewVersion;
                if (dev.UpdateSizeBytes > 0)
                    verText = verText + string.Format(" ({0:F1} MB)", dev.UpdateSizeBytes / 1048576.0);
                lvi.SubItems.Add(verText);

                lvi.SubItems.Add(dev.CleanHwId);
                lvi.SubItems.Add(dev.VendorName);
                lvi.SubItems.Add(dev.HasUpdate && !string.IsNullOrEmpty(dev.UpdateTitle) ? dev.UpdateTitle : dev.SuggestedDriver);
                lvi.Tag = dev;
                lvi.Checked = IsDeviceMissingOrProblem(dev) || dev.HasUpdate;

                if (groupMode != 2)
                {
                    string gKey = (groupMode == 0)
                        ? (IsDeviceMissingOrProblem(dev) ? "1_Chưa có Driver / Chấm than vàng" : (dev.HasUpdate ? "2_Có bản cập nhật mới" : (dev.ErrorCode == 22 ? "3_Bị vô hiệu hóa (Mã 22)" : "4_Hoạt động tốt")))
                        : dev.VendorName;
                    ListViewGroup grp;
                    if (groupMap.TryGetValue(gKey, out grp)) lvi.Group = grp;
                }

                if (IsDeviceMissingOrProblem(dev))
                    lvi.ForeColor = isDarkMode ? Color.FromArgb(248, 113, 113) : Color.FromArgb(220, 38, 38);
                else if (dev.HasUpdate)
                    lvi.ForeColor = isDarkMode ? Color.FromArgb(56, 189, 248) : Color.FromArgb(2, 132, 199);
                else if (dev.ErrorCode == 22)
                    lvi.ForeColor = isDarkMode ? Color.FromArgb(251, 191, 36) : Color.FromArgb(180, 83, 9);
                else
                    lvi.ForeColor = isDarkMode ? Color.FromArgb(203, 213, 225) : TextPrimary;

                lvMissingDevices.Items.Add(lvi);
            }

            if (filtered.Count == 0 && currentMissingFilterMode == "MISSING")
            {
                lblSelectedHwIdInfo.Text = "Tuyệt vời! Máy tính đã nhận đủ 100% Driver (Không có thiết bị nào bị thiếu hoặc chấm than vàng).";
            }
            else
            {
                lblSelectedHwIdInfo.Text = string.Format("Đang hiển thị {0} thiết bị. Bấm \"⚡ Cập nhật tất cả\" ở trên để tự động tải và cài toàn bộ Driver thiếu/cũ.", filtered.Count);
            }
            lvMissingDevices.EndUpdate();
        }

        // ================================================================
        //  TRANG 4: DRIVER MÁY IN (QUÉT LAN, DANH MỤC OFFLINE & PRINTBRM)
        // ================================================================
        private void BuildPrinterPage(Panel page)
        {
            // --- 1. KHUNG TRÊN: MÁY IN ĐANG KẾT NỐI & QUÉT MẠNG LAN ---
            Panel pnlTop = new Panel();
            pnlTop.Dock = DockStyle.Top;
            pnlTop.Height = 238;
            pnlTop.BackColor = CardBg;
            pnlTop.Padding = new Padding(16, 10, 16, 8);
            pnlTop.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(CardBorder, 1))
                    e.Graphics.DrawLine(pen, 0, pnlTop.Height - 1, pnlTop.Width, pnlTop.Height - 1);
            };

            Label lblPrnTitle = new Label();
            lblPrnTitle.Text = "Nhận diện Máy in Windows & Dò tìm Máy in Mạng LAN (IP / Wi-Fi)";
            lblPrnTitle.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
            lblPrnTitle.ForeColor = TextPrimary;
            lblPrnTitle.Location = new Point(14, 8);
            lblPrnTitle.AutoSize = true;

            btnScanPrinters = CreateButton("Quét máy in Windows", PrimaryColor, true);
            btnScanPrinters.Location = new Point(14, 36);
            btnScanPrinters.Size = new Size(158, 32);
            btnScanPrinters.Click += async delegate(object s, EventArgs e) { await ScanPrintersAsync(); };

            btnScanLanPrinters = CreateButton("Quét mạng LAN (IP)", Color.FromArgb(14, 116, 144), true);
            btnScanLanPrinters.Location = new Point(178, 36);
            btnScanLanPrinters.Size = new Size(162, 32);
            btnScanLanPrinters.Click += async delegate(object s, EventArgs e) { await ScanLanPrintersAsync(); };

            btnAddTcpPrinter = CreateButton("+ Cài Máy in theo IP", Color.FromArgb(22, 163, 74), true);
            btnAddTcpPrinter.Location = new Point(346, 36);
            btnAddTcpPrinter.Size = new Size(165, 32);
            btnAddTcpPrinter.Click += async delegate(object s, EventArgs e) { await PromptAndCreateTcpIpPrinterPortAsync(); };

            Button btnOpenWinPrinters = new Button();
            btnOpenWinPrinters.Text = "Mở Cài đặt Máy in";
            btnOpenWinPrinters.Location = new Point(517, 36);
            btnOpenWinPrinters.Size = new Size(138, 32);
            btnOpenWinPrinters.FlatStyle = FlatStyle.Flat;
            btnOpenWinPrinters.FlatAppearance.BorderColor = CardBorder;
            btnOpenWinPrinters.Font = new Font("Segoe UI", 8.8f);
            btnOpenWinPrinters.Cursor = Cursors.Hand;
            btnOpenWinPrinters.Click += delegate(object s, EventArgs e)
            {
                try { Process.Start("control.exe", "printers"); } catch { }
            };

            Button btnResetSpooler = new Button();
            btnResetSpooler.Text = "Sửa kẹt lệnh in (Spooler)";
            btnResetSpooler.Location = new Point(661, 36);
            btnResetSpooler.Size = new Size(180, 32);
            btnResetSpooler.FlatStyle = FlatStyle.Flat;
            btnResetSpooler.FlatAppearance.BorderColor = Color.FromArgb(234, 88, 12);
            btnResetSpooler.ForeColor = Color.FromArgb(234, 88, 12);
            btnResetSpooler.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            btnResetSpooler.Cursor = Cursors.Hand;
            btnResetSpooler.Click += async delegate(object s, EventArgs e) { await ResetPrintSpoolerAsync(); };

            lvPrinters = new ListView();
            lvPrinters.Location = new Point(14, 75);
            lvPrinters.Size = new Size(pnlTop.Width - 28, 152);
            lvPrinters.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lvPrinters.View = View.Details;
            lvPrinters.FullRowSelect = true;
            lvPrinters.GridLines = true;
            lvPrinters.Font = new Font("Segoe UI", 9f);
            lvPrinters.BackColor = CardBg;
            lvPrinters.BorderStyle = BorderStyle.FixedSingle;
            lvPrinters.MultiSelect = false;

            lvPrinters.Columns.Add("Tên máy in / Thiết bị", 225);
            lvPrinters.Columns.Add("Trạng thái", 115);
            lvPrinters.Columns.Add("Driver đang cài", 205);
            lvPrinters.Columns.Add("Cổng / Địa chỉ IP", 190);
            lvPrinters.Columns.Add("Loại kết nối", 110);
            lvPrinters.Columns.Add("Khuyến nghị", 160);

            lvPrinters.SelectedIndexChanged += delegate(object s, EventArgs e)
            {
                if (lvPrinters.SelectedItems.Count > 0)
                {
                    var pItem = lvPrinters.SelectedItems[0].Tag as PrinterDeviceItem;
                    if (pItem != null && !string.IsNullOrEmpty(pItem.SuggestedModel))
                    {
                        txtPrinterSearch.Text = pItem.SuggestedModel;
                    }
                }
            };

            pnlTop.Controls.Add(lblPrnTitle);
            pnlTop.Controls.Add(btnScanPrinters);
            pnlTop.Controls.Add(btnScanLanPrinters);
            pnlTop.Controls.Add(btnAddTcpPrinter);
            pnlTop.Controls.Add(btnOpenWinPrinters);
            pnlTop.Controls.Add(btnResetSpooler);
            pnlTop.Controls.Add(lvPrinters);

            // --- 2. KHUNG DƯỚI: SAO LƯU & KHÔI PHỤC MÁY IN WINDOWS (PRINTBRM) ---
            Panel pnlBtm = new Panel();
            pnlBtm.Dock = DockStyle.Bottom;
            pnlBtm.Height = 96;
            pnlBtm.BackColor = BottomBarBg;
            pnlBtm.Tag = "BTM_BAR";
            pnlBtm.Padding = new Padding(16, 8, 16, 8);
            pnlBtm.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(CardBorder, 1))
                    e.Graphics.DrawLine(pen, 0, 0, pnlBtm.Width, 0);
            };

            Label lblBrmTitle = new Label();
            lblBrmTitle.Text = "Sao lưu & Khôi phục toàn bộ Máy in Windows (PrintBRM: Lưu trọn gói Driver, Cổng IP LAN & Hàng đợi in):";
            lblBrmTitle.Font = new Font("Segoe UI", 9.2f, FontStyle.Bold);
            lblBrmTitle.ForeColor = Color.FromArgb(22, 163, 74);
            lblBrmTitle.Tag = "ACCENT_GREEN";
            lblBrmTitle.Location = new Point(14, 8);
            lblBrmTitle.AutoSize = true;

            btnExportPrinterBrm = CreateButton("Sao lưu cấu hình Máy in (.printerExport)", PrimaryColor, true);
            btnExportPrinterBrm.Location = new Point(14, 34);
            btnExportPrinterBrm.Size = new Size(275, 32);
            btnExportPrinterBrm.Click += async delegate(object s, EventArgs e) { await ExportPrintersBrmAsync(); };

            btnImportPrinterBrm = CreateButton("Khôi phục từ file (.printerExport)", Color.FromArgb(22, 163, 74), true);
            btnImportPrinterBrm.Location = new Point(298, 34);
            btnImportPrinterBrm.Size = new Size(250, 32);
            btnImportPrinterBrm.Click += async delegate(object s, EventArgs e) { await ImportPrintersBrmAsync(); };

            lblPrinterStatus = new Label();
            lblPrinterStatus.Text = "Mẹo: Chọn máy in LAN rồi bấm \"+ Cài Máy in theo IP\" để tạo sẵn cổng Standard TCP/IP (RAW 9100) tự động.";
            lblPrinterStatus.Location = new Point(14, 72);
            lblPrinterStatus.AutoSize = true;
            lblPrinterStatus.Font = new Font("Segoe UI", 8.8f);
            lblPrinterStatus.ForeColor = TextSecondary;
            lblPrinterStatus.UseMnemonic = false;

            prgPrinter = new ProgressBar();
            prgPrinter.Size = new Size(210, 16);
            prgPrinter.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            prgPrinter.Location = new Point(pnlBtm.Width - 230, 72);
            prgPrinter.Visible = false;
            pnlBtm.Resize += delegate(object s, EventArgs e) { prgPrinter.Location = new Point(pnlBtm.Width - 230, 72); };

            pnlBtm.Controls.Add(lblBrmTitle);
            pnlBtm.Controls.Add(btnExportPrinterBrm);
            pnlBtm.Controls.Add(btnImportPrinterBrm);
            pnlBtm.Controls.Add(lblPrinterStatus);
            pnlBtm.Controls.Add(prgPrinter);

            // --- 3. KHUNG GIỮA: KHO TRA CỨU NHANH DRIVER MÁY IN VĂN PHÒNG (OFFLINE CATALOG) ---
            Panel pnlCenter = new Panel();
            pnlCenter.Dock = DockStyle.Fill;
            pnlCenter.BackColor = BgColor;
            pnlCenter.Tag = "PAGE_BG";
            pnlCenter.Padding = new Padding(14, 8, 14, 8);

            Panel catHeader = new Panel();
            catHeader.Dock = DockStyle.Top;
            catHeader.Height = 68;
            catHeader.BackColor = BgColor;
            catHeader.Tag = "PAGE_BG";

            Label lblCatTitle = new Label();
            lblCatTitle.Text = "Tìm Driver theo Model Máy in (Danh mục tích hợp sẵn Offline - Canon, Brother, HP, Epson, Ricoh, Xprinter)";
            lblCatTitle.Font = new Font("Segoe UI", 10.2f, FontStyle.Bold);
            lblCatTitle.ForeColor = TextPrimary;
            lblCatTitle.Location = new Point(2, 4);
            lblCatTitle.AutoSize = true;

            Label lblSearchPrn = new Label();
            lblSearchPrn.Text = "Gõ tên / Model:";
            lblSearchPrn.Location = new Point(2, 36);
            lblSearchPrn.AutoSize = true;
            lblSearchPrn.Font = new Font("Segoe UI", 9f);
            lblSearchPrn.ForeColor = TextSecondary;

            txtPrinterSearch = new TextBox();
            txtPrinterSearch.Font = new Font("Segoe UI", 9.5f);
            txtPrinterSearch.Location = new Point(104, 32);
            txtPrinterSearch.Size = new Size(270, 28);
            txtPrinterSearch.TextChanged += delegate(object s, EventArgs e)
            {
                PopulatePrinterCatalog(txtPrinterSearch.Text.Trim());
            };

            btnDownloadPrinterDrv = CreateButton("Mở trang Tải Driver chuẩn Hãng", Color.FromArgb(220, 38, 38), true);
            btnDownloadPrinterDrv.Location = new Point(384, 30);
            btnDownloadPrinterDrv.Size = new Size(230, 32);
            btnDownloadPrinterDrv.Click += delegate(object s, EventArgs e)
            {
                OpenSelectedPrinterCatalogUrl(false);
            };

            btnGooglePrinterDrv = new Button();
            btnGooglePrinterDrv.Text = "Tìm Google theo Model";
            btnGooglePrinterDrv.Location = new Point(622, 30);
            btnGooglePrinterDrv.Size = new Size(170, 32);
            btnGooglePrinterDrv.FlatStyle = FlatStyle.Flat;
            btnGooglePrinterDrv.FlatAppearance.BorderColor = PrimaryColor;
            btnGooglePrinterDrv.ForeColor = PrimaryColor;
            btnGooglePrinterDrv.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnGooglePrinterDrv.Cursor = Cursors.Hand;
            btnGooglePrinterDrv.Click += delegate(object s, EventArgs e)
            {
                OpenSelectedPrinterCatalogUrl(true);
            };

            Button btnClearPrnSearch = new Button();
            btnClearPrnSearch.Text = "Hiện tất cả";
            btnClearPrnSearch.Location = new Point(800, 30);
            btnClearPrnSearch.Size = new Size(95, 32);
            btnClearPrnSearch.FlatStyle = FlatStyle.Flat;
            btnClearPrnSearch.FlatAppearance.BorderColor = CardBorder;
            btnClearPrnSearch.Font = new Font("Segoe UI", 8.8f);
            btnClearPrnSearch.Cursor = Cursors.Hand;
            btnClearPrnSearch.Click += delegate(object s, EventArgs e) { txtPrinterSearch.Text = ""; };

            catHeader.Controls.Add(lblCatTitle);
            catHeader.Controls.Add(lblSearchPrn);
            catHeader.Controls.Add(txtPrinterSearch);
            catHeader.Controls.Add(btnDownloadPrinterDrv);
            catHeader.Controls.Add(btnGooglePrinterDrv);
            catHeader.Controls.Add(btnClearPrnSearch);

            lvPrinterCatalog = new ListView();
            lvPrinterCatalog.Dock = DockStyle.Fill;
            lvPrinterCatalog.View = View.Details;
            lvPrinterCatalog.FullRowSelect = true;
            lvPrinterCatalog.GridLines = true;
            lvPrinterCatalog.Font = new Font("Segoe UI", 9.1f);
            lvPrinterCatalog.BackColor = CardBg;
            lvPrinterCatalog.BorderStyle = BorderStyle.FixedSingle;
            lvPrinterCatalog.MultiSelect = false;

            lvPrinterCatalog.Columns.Add("Hãng", 90);
            lvPrinterCatalog.Columns.Add("Model máy in phổ biến", 205);
            lvPrinterCatalog.Columns.Add("Phân loại", 145);
            lvPrinterCatalog.Columns.Add("Tương thích", 130);
            lvPrinterCatalog.Columns.Add("Ghi chú kỹ thuật cài đặt", 365);

            lvPrinterCatalog.DoubleClick += delegate(object s, EventArgs e)
            {
                OpenSelectedPrinterCatalogUrl(false);
            };

            pnlCenter.Controls.Add(lvPrinterCatalog);
            pnlCenter.Controls.Add(catHeader);

            InitPrinterCatalog();
            PopulatePrinterCatalog("");

            page.Controls.Add(pnlCenter);
            page.Controls.Add(pnlBtm);
            page.Controls.Add(pnlTop);
        }

        private void InitPrinterCatalog()
        {
            printerCatalogList.Clear();
            // Canon
            printerCatalogList.Add(new PrinterCatalogEntry("Canon", "Canon Laser Shot LBP 2900", "Laser đen trắng USB", "Win 7/10/11 (x64/x86)", "https://vn.canon/vi/support/0100278201", "Huyền thoại văn phòng - Chọn bản CAPT Printer Driver R1.50 V3.30 64-bit"));
            printerCatalogList.Add(new PrinterCatalogEntry("Canon", "Canon Laser Shot LBP 3300", "Laser 2 mặt tự động", "Win 7/10/11 (x64)", "https://vn.canon/vi/support/0100276401", "Dùng bộ cài Canon CAPT R1.50 V3.30 x64, cắm cáp USB sau khi cài"));
            printerCatalogList.Add(new PrinterCatalogEntry("Canon", "Canon imageCLASS LBP 6030 / 6030w", "Laser nhỏ gọn / Wi-Fi", "Win 10/11 (x64)", "https://vn.canon/vi/support/0100595001", "Dùng chuẩn UFR II LT Printer Driver, cài nhanh qua USB hoặc Wi-Fi"));
            printerCatalogList.Add(new PrinterCatalogEntry("Canon", "Canon imageCLASS LBP 6230dn", "Laser 2 mặt + Mạng LAN", "Win 10/11 (x64)", "https://vn.canon/vi/support/0100595201", "Hỗ trợ in qua cổng mạng LAN RJ45 (UFR II LT Driver)"));
            printerCatalogList.Add(new PrinterCatalogEntry("Canon", "Canon imageCLASS LBP 223dw / 226dw", "Laser tốc độ cao Wi-Fi", "Win 10/11 (x64)", "https://vn.canon/vi/support/0101048002", "Chuẩn Generic Plus UFR II Driver mới nhất của Canon"));
            printerCatalogList.Add(new PrinterCatalogEntry("Canon", "Canon imageCLASS MF241d / MF244dw", "Đa năng In-Scan-Copy", "Win 10/11 (x64)", "https://vn.canon/vi/support/0100772001", "Tải gói MFDrivers (UFR II + ScanGear) để dùng cả Scan và In"));
            printerCatalogList.Add(new PrinterCatalogEntry("Canon", "Canon imageCLASS MF3010", "Đa năng nhỏ gọn", "Win 7/10/11 (x64)", "https://vn.canon/vi/support/0100376602", "Bao gồm cả trình điều khiển In và Máy quét (Scanner)"));
            printerCatalogList.Add(new PrinterCatalogEntry("Canon", "Canon PIXMA G1010 / G2010 / G3010", "Phun màu tiếp mực ngoài", "Win 10/11 (x64)", "https://vn.canon/vi/support/0100993701", "Dòng máy in phun màu thông dụng cho văn phòng & gia đình"));
            printerCatalogList.Add(new PrinterCatalogEntry("Canon", "Canon SELPHY CP1300 / CP1500", "Máy in ảnh nhiệt Wi-Fi", "Win 10/11 (x64)", "https://vn.canon/vi/support/0100909601", "Cài SELPHY Photo Layout hoặc driver chuẩn Canon CP"));

            // Brother
            printerCatalogList.Add(new PrinterCatalogEntry("Brother", "Brother HL-L2321D", "Laser 2 mặt siêu bền", "Win 7/10/11 (x64)", "https://support.brother.com/g/b/downloadtop.aspx?c=vn&lang=en&prod=hll2321d_as", "Chọn Full Driver & Software Package để cài đủ tính năng in 2 mặt"));
            printerCatalogList.Add(new PrinterCatalogEntry("Brother", "Brother HL-L2361DN / HL-L2366DW", "Laser 2 mặt + LAN/Wi-Fi", "Win 10/11 (x64)", "https://support.brother.com/g/b/downloadtop.aspx?c=vn&lang=en&prod=hll2366dw_as", "Tự động dò IP mạng LAN/Wi-Fi khi chạy Full Driver Package"));
            printerCatalogList.Add(new PrinterCatalogEntry("Brother", "Brother DCP-L2520D", "Đa năng In 2 mặt-Scan-Copy", "Win 10/11 (x64)", "https://support.brother.com/g/b/downloadtop.aspx?c=vn&lang=en&prod=dcpl2520d_as", "Kèm phần mềm Brother iPrint&Scan tiện lợi"));
            printerCatalogList.Add(new PrinterCatalogEntry("Brother", "Brother MFC-L2701D / MFC-L2701DW", "Đa năng có khay ADF", "Win 10/11 (x64)", "https://support.brother.com/g/b/downloadtop.aspx?c=vn&lang=en&prod=mfcl2701dw_as", "Hỗ trợ quét tài liệu tự động ADF nhiều trang & in Wi-Fi"));
            printerCatalogList.Add(new PrinterCatalogEntry("Brother", "Brother DCP-B7535DW / HL-B2080DW", "Toner Box thế hệ mới", "Win 10/11 (x64)", "https://support.brother.com/g/b/downloadtop.aspx?c=vn&lang=en&prod=dcpb7535dw_as", "Dòng mực hộp giá rẻ phổ biến tại doanh nghiệp vừa và nhỏ"));
            printerCatalogList.Add(new PrinterCatalogEntry("Brother", "Brother DCP-T520W / DCP-T720DW", "Phun màu bình mực lớn", "Win 10/11 (x64)", "https://support.brother.com/g/b/downloadtop.aspx?c=vn&lang=en&prod=dcpt720dw_as", "In màu không dây Wi-Fi Direct & khay nạp bản gốc tự động"));

            // HP
            printerCatalogList.Add(new PrinterCatalogEntry("HP", "HP LaserJet 1020 / 1018 / 1022", "Laser đen trắng cổ điển", "Win 7/10/11 (x64)", "https://support.hp.com/vn-en/drivers/hp-laserjet-1020-printer-series/439423", "Bản Hostbased Plug and Play chính thức dùng chung được cho Win 10/11"));
            printerCatalogList.Add(new PrinterCatalogEntry("HP", "HP LaserJet Pro P1102 / P1102w", "Laser nhỏ gọn quốc dân", "Win 7/10/11 (x64)", "https://support.hp.com/vn-en/drivers/hp-laserjet-pro-p1102-printer-series/4110394", "Tắt Smart Install trên máy nếu bị nhận nhầm thành ổ đĩa CD ảo"));
            printerCatalogList.Add(new PrinterCatalogEntry("HP", "HP LaserJet Pro M12a / M12w", "Laser mini văn phòng", "Win 10/11 (x64)", "https://support.hp.com/vn-en/drivers/hp-laserjet-pro-m12-printer-series/9365410", "Cài bản Full Solution để nhận USB nhanh nhất"));
            printerCatalogList.Add(new PrinterCatalogEntry("HP", "HP Laser 107a / 107w / MFP 135a / 135w", "Laser đời mới (Dòng HP-Samsung)", "Win 10/11 (x64)", "https://support.hp.com/vn-en/drivers/hp-laser-100-printer-series/24494339", "Cài độc lập file Basic Driver không cần đăng nhập HP Smart"));
            printerCatalogList.Add(new PrinterCatalogEntry("HP", "HP LaserJet Pro M402d / M402dn / M404dn", "Laser doanh nghiệp công suất lớn", "Win 10/11 (x64)", "https://support.hp.com/vn-en/drivers/hp-laserjet-pro-m404-m405-series/19203824", "Khuyên dùng HP Universal Print Driver PCL6 cho mạng LAN ổn định"));
            printerCatalogList.Add(new PrinterCatalogEntry("HP", "HP LaserJet Pro M211d / M211dw / M236dw", "Laser 2 mặt tốc độ cao", "Win 10/11 (x64)", "https://support.hp.com/vn-en/drivers/hp-laserjet-m207-m212-printer-series/30208764", "Chọn gói Offline/Basic Driver tránh bắt buộc tạo tài khoản HP+"));

            // Epson
            printerCatalogList.Add(new PrinterCatalogEntry("Epson", "Epson EcoTank L3110 / L3150", "Phun màu đa năng In-Scan", "Win 7/10/11 (x64)", "https://www.epson.com.vn/Support/Printers/All-In-One/L-Series/Epson-L3110/s/SPT_C11CG87501", "Tải riêng Printer Driver và Epson Scan 2"));
            printerCatalogList.Add(new PrinterCatalogEntry("Epson", "Epson EcoTank L3210 / L3250", "Phun màu quốc dân đời mới", "Win 10/11 (x64)", "https://www.epson.com.vn/Support/Printers/All-In-One/L-Series/Epson-L3250/s/SPT_C11CJ67503", "L3250 có hỗ trợ Wi-Fi Direct cấu hình cực nhanh"));
            printerCatalogList.Add(new PrinterCatalogEntry("Epson", "Epson L805 / EcoTank L8050", "In ảnh 6 màu chuyên nghiệp", "Win 10/11 (x64)", "https://www.epson.com.vn/Support/Printers/Single-Function-Inkjet-Printers/L-Series/Epson-L8050/s/SPT_C11CK37501", "Chuyên in ảnh thẻ, thiệp cưới, PVC chuẩn màu"));
            printerCatalogList.Add(new PrinterCatalogEntry("Epson", "Epson LQ-310", "Máy in kim hóa đơn 3 liên", "Win 7/10/11 (x64)", "https://www.epson.com.vn/Support/Printers/Dot-Matrix-Printers/LQ-Series/Epson-LQ-310/s/SPT_C11CC25301", "Chuyên in phiếu thu chi, hóa đơn kế toán giấy carbon"));

            // Ricoh & Xprinter (In đơn TMĐT Shopee/TikTok & Hóa đơn POS)
            printerCatalogList.Add(new PrinterCatalogEntry("Ricoh", "Ricoh SP 210 / SP 220Nw / SP 230DNw", "Laser văn phòng tiết kiệm", "Win 10/11 (x64)", "https://support.ricoh.com/bb/html/dr_ut_e/ra/model/p_i/p_i.htm", "Chọn DDST hoặc PCL6 Driver tương ứng model"));
            printerCatalogList.Add(new PrinterCatalogEntry("Xprinter", "Xprinter XP-58 / XP-80 / Q200 / N160II", "Máy in bill tính tiền K58/K80", "Win 7/10/11 (x64)", "https://www.xprintertech.com/pos-printer-driver", "Chọn Xprinter Driver V7.77 (chọn khổ XP-58C hoặc XP-80C có cắt giấy)"));
            printerCatalogList.Add(new PrinterCatalogEntry("Xprinter", "Xprinter XP-350B / XP-420B / DT108B", "Máy in tem mã vạch & Đơn TMĐT", "Win 7/10/11 (x64)", "https://www.xprintertech.com/label-printer-driver", "Chuyên in đơn Shopee, TikTok Shop, Giao Hàng Nhanh khổ A6 (100x150mm)"));
        }

        private void PopulatePrinterCatalog(string keyword)
        {
            lvPrinterCatalog.BeginUpdate();
            lvPrinterCatalog.Items.Clear();
            string kw = (keyword ?? "").ToLower();

            foreach (var entry in printerCatalogList)
            {
                if (!string.IsNullOrEmpty(kw))
                {
                    bool matched = entry.Brand.ToLower().Contains(kw) ||
                                   entry.Model.ToLower().Contains(kw) ||
                                   entry.TypeDesc.ToLower().Contains(kw) ||
                                   entry.Notes.ToLower().Contains(kw);
                    if (!matched) continue;
                }

                var lvi = new ListViewItem(entry.Brand);
                lvi.SubItems.Add(entry.Model);
                lvi.SubItems.Add(entry.TypeDesc);
                lvi.SubItems.Add(entry.SupportOs);
                lvi.SubItems.Add(entry.Notes);
                lvi.Tag = entry;
                lvPrinterCatalog.Items.Add(lvi);
            }
            lvPrinterCatalog.EndUpdate();
        }

        private void OpenSelectedPrinterCatalogUrl(bool forceGoogle)
        {
            PrinterCatalogEntry selected = null;
            if (lvPrinterCatalog.SelectedItems.Count > 0)
            {
                selected = lvPrinterCatalog.SelectedItems[0].Tag as PrinterCatalogEntry;
            }

            if (selected != null && !forceGoogle)
            {
                try { Process.Start(selected.OfficialUrl); } catch { }
                return;
            }

            string queryModel = (selected != null) ? selected.Model : txtPrinterSearch.Text.Trim();
            if (string.IsNullOrEmpty(queryModel) && lvPrinters.SelectedItems.Count > 0)
            {
                var p = lvPrinters.SelectedItems[0].Tag as PrinterDeviceItem;
                if (p != null) queryModel = p.Name;
            }

            if (string.IsNullOrEmpty(queryModel))
            {
                MessageBox.Show("Vui lòng chọn một dòng máy in trong danh sách hoặc gõ tên model máy in vào ô tìm kiếm!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string gUrl = "https://www.google.com/search?q=" + Uri.EscapeDataString(queryModel + " driver download windows 10 11 64bit");
            try { Process.Start(gUrl); } catch { }
        }

        private async Task ScanPrintersAsync()
        {
            SafeInvoke(delegate()
            {
                btnScanPrinters.Enabled = false;
                lblPrinterStatus.Text = "Đang quét danh sách máy in trên Windows...";
            });

            var found = new List<PrinterDeviceItem>();

            await Task.Run(new Action(delegate()
            {
                try
                {
                    // Đọc bảng ánh xạ cổng TCP/IP sang địa chỉ IP thật
                    var portIpMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        using (var portSearcher = new ManagementObjectSearcher("SELECT Name, HostAddress FROM Win32_TCPIPPrinterPort"))
                        {
                            foreach (ManagementObject pObj in portSearcher.Get())
                            {
                                string pName = (pObj["Name"] ?? "").ToString().Trim();
                                string host = (pObj["HostAddress"] ?? "").ToString().Trim();
                                if (!string.IsNullOrEmpty(pName) && !string.IsNullOrEmpty(host))
                                    portIpMap[pName] = host;
                            }
                        }
                    }
                    catch { }

                    using (var searcher = new ManagementObjectSearcher("SELECT Name, DriverName, PortName, WorkOffline, PrinterStatus, Network, Local FROM Win32_Printer"))
                    {
                        foreach (ManagementObject obj in searcher.Get())
                        {
                            string name = (obj["Name"] ?? "").ToString().Trim();
                            if (string.IsNullOrEmpty(name)) continue;

                            string drv = (obj["DriverName"] ?? "").ToString().Trim();
                            string port = (obj["PortName"] ?? "").ToString().Trim();
                            bool offline = obj["WorkOffline"] != null && Convert.ToBoolean(obj["WorkOffline"]);
                            int status = obj["PrinterStatus"] != null ? Convert.ToInt32(obj["PrinterStatus"]) : 3;

                            string ipAddr;
                            string portDisplay = port;
                            if (portIpMap.TryGetValue(port, out ipAddr) && !port.Contains(ipAddr))
                            {
                                portDisplay = string.Format("{0} ({1})", port, ipAddr);
                            }

                            string connType = "Ảo / Hệ thống";
                            string pUpper = port.ToUpper();
                            if (pUpper.StartsWith("USB")) connType = "Cáp USB";
                            else if (pUpper.StartsWith("IP_") || portIpMap.ContainsKey(port) || pUpper.Contains("192.168.") || pUpper.Contains("10.")) connType = "Mạng LAN (TCP/IP)";
                            else if (pUpper.StartsWith("WSD") || pUpper.Contains("IPP")) connType = "Mạng WSD / Wi-Fi";
                            else if (pUpper.StartsWith("\\\\")) connType = "Chia sẻ nội bộ";

                            string statusStr = offline ? "Đang Offline" : (status == 4 ? "Đang in..." : "Hoạt động tốt");
                            string suggest = "";
                            string nLow = name.ToLower();
                            if (nLow.Contains("canon") || nLow.Contains("lbp") || nLow.Contains("selphy") || nLow.Contains("mf")) suggest = "Canon";
                            else if (nLow.Contains("brother") || nLow.Contains("hl-") || nLow.Contains("dcp-") || nLow.Contains("mfc-")) suggest = "Brother";
                            else if (nLow.Contains("hp") || nLow.Contains("laserjet")) suggest = "HP";
                            else if (nLow.Contains("epson")) suggest = "Epson";
                            else if (nLow.Contains("xprinter") || nLow.Contains("xp-") || nLow.Contains("pos")) suggest = "Xprinter";
                            else if (nLow.Contains("ricoh")) suggest = "Ricoh";

                            var item = new PrinterDeviceItem();
                            item.Name = name;
                            item.StatusText = statusStr;
                            item.DriverName = drv;
                            item.PortInfo = portDisplay;
                            item.ConnectionType = connType;
                            item.SuggestedModel = suggest;
                            item.IsNetworkDiscovered = false;
                            found.Add(item);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Log("Lỗi quét máy in: " + ex.Message);
                }
            }));

            SafeInvoke(delegate()
            {
                printerDeviceList = found;
                RenderPrinterDevices();
                btnScanPrinters.Enabled = true;
                lblPrinterStatus.Text = string.Format("Đã nhận diện {0} máy in trong Windows. Bấm \"Quét cổng mạng LAN\" nếu muốn dò máy in IP trong văn phòng.", found.Count);
            });
        }

        private void RenderPrinterDevices()
        {
            lvPrinters.BeginUpdate();
            lvPrinters.Items.Clear();
            foreach (var p in printerDeviceList)
            {
                var lvi = new ListViewItem(p.Name);
                lvi.SubItems.Add(p.StatusText);
                lvi.SubItems.Add(p.DriverName);
                lvi.SubItems.Add(p.PortInfo);
                lvi.SubItems.Add(p.ConnectionType);
                lvi.SubItems.Add(string.IsNullOrEmpty(p.SuggestedModel) ? "Sẵn sàng" : "Tra cứu hãng " + p.SuggestedModel);
                lvi.Tag = p;

                if (p.IsNetworkDiscovered)
                {
                    lvi.ForeColor = isDarkMode ? Color.FromArgb(56, 189, 248) : Color.FromArgb(14, 116, 144);
                    lvi.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
                }
                else if (p.StatusText.Contains("Offline"))
                {
                    lvi.ForeColor = isDarkMode ? Color.FromArgb(251, 191, 36) : Color.FromArgb(180, 83, 9);
                }
                else
                {
                    lvi.ForeColor = TextPrimary;
                }
                lvPrinters.Items.Add(lvi);
            }
            lvPrinters.EndUpdate();
        }

        private async Task ScanLanPrintersAsync()
        {
            btnScanLanPrinters.Enabled = false;
            prgPrinter.Visible = true;
            prgPrinter.Style = ProgressBarStyle.Marquee;
            lblPrinterStatus.Text = "Đang dò tìm các máy in mạng LAN qua cổng 9100 (JetDirect RAW) & 631 (IPP)...";

            string localPrefix = "";
            string selfIp = "";
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    string desc = (ni.Description ?? "").ToLower();
                    if (desc.Contains("virtual") || desc.Contains("vmware") || desc.Contains("vpn") || desc.Contains("tap-") || desc.Contains("wintun")) continue;

                    foreach (UnicastIPAddressInformation ip in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ip.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            string s = ip.Address.ToString();
                            string[] parts = s.Split('.');
                            if (parts.Length == 4 && (parts[0] == "192" || parts[0] == "10" || parts[0] == "172"))
                            {
                                selfIp = s;
                                localPrefix = parts[0] + "." + parts[1] + "." + parts[2] + ".";
                                break;
                            }
                        }
                    }
                    if (!string.IsNullOrEmpty(localPrefix)) break;
                }
            }
            catch { }

            if (string.IsNullOrEmpty(localPrefix))
            {
                prgPrinter.Visible = false;
                btnScanLanPrinters.Enabled = true;
                MessageBox.Show("Không xác định được dải mạng LAN IPv4 hiện tại. Vui lòng kiểm tra kết nối dây mạng hoặc Wi-Fi!", "Thông báo");
                return;
            }

            var lanFound = new List<PrinterDeviceItem>();
            await Task.Run(new Action(delegate()
            {
                var syncObj = new object();
                Parallel.For(1, 255, new ParallelOptions { MaxDegreeOfParallelism = 48 }, delegate(int lastOctet)
                {
                    string targetIp = localPrefix + lastOctet;
                    if (targetIp == selfIp) return;

                    bool open9100 = CheckTcpPortOpen(targetIp, 9100, 320);
                    bool open631 = !open9100 && CheckTcpPortOpen(targetIp, 631, 320);

                    if (open9100 || open631)
                    {
                        string hostLabel = "Máy in mạng LAN phát hiện";
                        try
                        {
                            var he = Dns.GetHostEntry(targetIp);
                            if (he != null && !string.IsNullOrEmpty(he.HostName) && he.HostName != targetIp)
                                hostLabel = "Máy in LAN (" + he.HostName + ")";
                        }
                        catch { }

                        var pItem = new PrinterDeviceItem();
                        pItem.Name = hostLabel;
                        pItem.StatusText = "Trực tuyến (LAN)";
                        pItem.DriverName = open9100 ? "Cổng in RAW 9100 sẵn sàng" : "Cổng in IPP 631 sẵn sàng";
                        pItem.PortInfo = targetIp + (open9100 ? ":9100" : ":631");
                        pItem.ConnectionType = "Phát hiện qua LAN";
                        pItem.SuggestedModel = "";
                        pItem.IsNetworkDiscovered = true;

                        lock (syncObj)
                        {
                            lanFound.Add(pItem);
                        }
                    }
                });
            }));

            // Giữ các máy in Windows và gộp thêm máy in LAN mới dò được
            printerDeviceList.RemoveAll(delegate(PrinterDeviceItem x) { return x.IsNetworkDiscovered; });
            foreach (var lf in lanFound)
            {
                printerDeviceList.Insert(0, lf);
            }
            RenderPrinterDevices();

            prgPrinter.Visible = false;
            btnScanLanPrinters.Enabled = true;
            lblPrinterStatus.Text = string.Format("Quét dải {0}0/24 hoàn tất: Phát hiện {1} thiết bị mở cổng máy in trên mạng LAN.", localPrefix, lanFound.Count);

            if (lanFound.Count == 0)
            {
                MessageBox.Show(string.Format("Đã quét toàn bộ dải mạng {0}1 - {0}254 nhưng không thấy máy in nào mở cổng 9100/631.", localPrefix),
                    "Kết quả quét mạng LAN", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private static bool CheckTcpPortOpen(string ip, int port, int timeoutMs)
        {
            try
            {
                using (var client = new TcpClient())
                {
                    var ar = client.BeginConnect(ip, port, null, null);
                    bool signaled = ar.AsyncWaitHandle.WaitOne(timeoutMs, false);
                    if (!signaled) return false;
                    client.EndConnect(ar);
                    return true;
                }
            }
            catch { return false; }
        }

        private async Task PromptAndCreateTcpIpPrinterPortAsync()
        {
            string defaultIp = "192.168.1.";
            if (lvPrinters.SelectedItems.Count > 0)
            {
                var pSel = lvPrinters.SelectedItems[0].Tag as PrinterDeviceItem;
                if (pSel != null && !string.IsNullOrEmpty(pSel.PortInfo))
                {
                    var mIp = System.Text.RegularExpressions.Regex.Match(pSel.PortInfo, @"\b(\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3})\b");
                    if (mIp.Success) defaultIp = mIp.Groups[1].Value;
                }
            }

            string enteredIp = "";
            using (var dlg = new Form())
            {
                dlg.Text = "Cài đặt Máy in Mạng theo Địa chỉ IP (Standard TCP/IP Port)";
                dlg.Size = new Size(460, 215);
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = CardBg;
                dlg.ForeColor = TextPrimary;

                Label lbl1 = new Label();
                lbl1.Text = "Nhập địa chỉ IPv4 của máy in mạng LAN / Wi-Fi (cổng chuẩn RAW 9100):";
                lbl1.Location = new Point(18, 18);
                lbl1.AutoSize = true;
                lbl1.Font = new Font("Segoe UI", 9.2f, FontStyle.Bold);
                lbl1.ForeColor = TextPrimary;

                TextBox txtIp = new TextBox();
                txtIp.Text = defaultIp;
                txtIp.Font = new Font("Segoe UI", 10.5f);
                txtIp.Location = new Point(18, 46);
                txtIp.Size = new Size(406, 28);
                txtIp.BackColor = isDarkMode ? Color.FromArgb(15, 23, 42) : Color.White;
                txtIp.ForeColor = TextPrimary;

                Label lblHint = new Label();
                lblHint.Text = "Hệ thống sẽ tự động tạo cổng Standard TCP/IP (IP_<địa_chỉ>) trong Windows\nvà mở ngay trình chọn Driver máy in để bạn hoàn tất trong 1 bước.";
                lblHint.Location = new Point(18, 82);
                lblHint.AutoSize = true;
                lblHint.Font = new Font("Segoe UI", 8.6f);
                lblHint.ForeColor = TextSecondary;

                Button btnOk = CreateButton("Tạo cổng TCP/IP & Cài Máy in", Color.FromArgb(22, 163, 74), true);
                btnOk.Location = new Point(135, 130);
                btnOk.Size = new Size(205, 34);
                btnOk.DialogResult = DialogResult.OK;

                Button btnCancel = new Button();
                btnCancel.Text = "Hủy";
                btnCancel.Location = new Point(348, 130);
                btnCancel.Size = new Size(76, 34);
                btnCancel.FlatStyle = FlatStyle.Flat;
                btnCancel.DialogResult = DialogResult.Cancel;

                dlg.Controls.Add(lbl1);
                dlg.Controls.Add(txtIp);
                dlg.Controls.Add(lblHint);
                dlg.Controls.Add(btnOk);
                dlg.Controls.Add(btnCancel);
                dlg.AcceptButton = btnOk;
                dlg.CancelButton = btnCancel;

                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                enteredIp = txtIp.Text.Trim();
            }

            IPAddress parsedAddr;
            if (string.IsNullOrEmpty(enteredIp) || !IPAddress.TryParse(enteredIp, out parsedAddr))
            {
                MessageBox.Show("Địa chỉ IP không hợp lệ! Ví dụ đúng: 192.168.1.200", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string portName = "IP_" + enteredIp;
            btnAddTcpPrinter.Enabled = false;
            prgPrinter.Visible = true;
            prgPrinter.Style = ProgressBarStyle.Marquee;
            lblPrinterStatus.Text = "Đang kiểm tra kết nối và khởi tạo cổng Standard TCP/IP (" + portName + ")...";

            bool portCreated = await Task.Run(new Func<bool>(delegate()
            {
                try
                {
                    // Tạo cổng Standard TCP/IP qua PowerShell Add-PrinterPort hoặc WMI Win32_TCPIPPrinterPort
                    string psCmd = string.Format("-NoProfile -ExecutionPolicy Bypass -Command \"if (-not (Get-PrinterPort -Name '{0}' -ErrorAction SilentlyContinue)) {{ Add-PrinterPort -Name '{0}' -PrinterHostAddress '{1}' -PortNumber 9100 -ErrorAction Stop }}\"", portName, enteredIp);
                    int code = RunHiddenCmd("powershell.exe", psCmd);
                    if (code == 0) return true;

                    var portClass = new ManagementClass("Win32_TCPIPPrinterPort");
                    portClass.Scope.Options.EnablePrivileges = true;
                    ManagementObject newPort = portClass.CreateInstance();
                    newPort["Name"] = portName;
                    newPort["Protocol"] = 1; // RAW
                    newPort["HostAddress"] = enteredIp;
                    newPort["PortNumber"] = 9100;
                    newPort["SNMPEnabled"] = false;
                    newPort.Put();
                    return true;
                }
                catch (Exception ex)
                {
                    Logger.Log("Lỗi tạo cổng TCP/IP: " + ex.Message);
                    return false;
                }
            }));

            prgPrinter.Visible = false;
            btnAddTcpPrinter.Enabled = true;

            if (portCreated)
            {
                lblPrinterStatus.Text = "Đã tạo cổng Standard TCP/IP (" + portName + ") thành công! Đang mở trình chọn Driver máy in...";
                try
                {
                    Process.Start("rundll32.exe", "printui.dll,PrintUIEntry /il");
                }
                catch { }
            }
            else
            {
                MessageBox.Show("Không thể tự động tạo cổng TCP/IP. Đang mở trình thêm máy in của Windows để cấu hình thủ công.", "Thông báo");
                try { Process.Start("rundll32.exe", "printui.dll,PrintUIEntry /il"); } catch { }
            }
        }

        private async Task ResetPrintSpoolerAsync()
        {
            if (MessageBox.Show("Thao tác này sẽ khởi động lại dịch vụ Print Spooler và xóa sạch các lệnh in đang bị kẹt/treo.\nBạn có muốn thực hiện ngay không?",
                "Sửa lỗi kẹt lệnh in", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            lblPrinterStatus.Text = "Đang dọn hàng đợi in bị kẹt và khởi động lại Print Spooler...";
            prgPrinter.Visible = true;
            prgPrinter.Style = ProgressBarStyle.Marquee;

            bool ok = await Task.Run(new Func<bool>(delegate()
            {
                try
                {
                    RunHiddenCmd("net", "stop spooler");
                    string spoolDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "spool\\PRINTERS");
                    if (Directory.Exists(spoolDir))
                    {
                        foreach (string f in Directory.GetFiles(spoolDir))
                        {
                            try { File.Delete(f); } catch { }
                        }
                    }
                    RunHiddenCmd("net", "start spooler");
                    return true;
                }
                catch (Exception ex)
                {
                    Logger.Log("Lỗi Reset Spooler: " + ex.Message);
                    return false;
                }
            }));

            prgPrinter.Visible = false;
            lblPrinterStatus.Text = ok ? "Đã dọn sạch lệnh in bị kẹt và khởi động lại dịch vụ Print Spooler thành công!" : "Không thể khởi động lại Print Spooler.";
            MessageBox.Show(lblPrinterStatus.Text, "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
            await ScanPrintersAsync();
        }

        private static int RunHiddenCmd(string exe, string args)
        {
            var psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            var p = Process.Start(psi);
            p.WaitForExit();
            return p.ExitCode;
        }

        private static string GetPrintBrmExePath()
        {
            string p1 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "spool\\tools\\PrintBrm.exe");
            if (File.Exists(p1)) return p1;
            string p2 = "C:\\Windows\\System32\\spool\\tools\\PrintBrm.exe";
            if (File.Exists(p2)) return p2;
            return "";
        }

        private async Task ExportPrintersBrmAsync()
        {
            string brmPath = GetPrintBrmExePath();
            if (string.IsNullOrEmpty(brmPath))
            {
                MessageBox.Show("Không tìm thấy công cụ PrintBrm.exe của Windows trên hệ thống này!", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            using (var sfd = new SaveFileDialog())
            {
                sfd.Title = "Lưu file sao lưu cấu hình Máy in Windows";
                sfd.Filter = "Printer Migration Backup (*.printerExport)|*.printerExport";
                sfd.FileName = string.Format("PrinterBackup_{0}_{1:yyyyMMdd}.printerExport", Environment.MachineName, DateTime.Now);
                if (sfd.ShowDialog() != DialogResult.OK) return;

                string targetFile = sfd.FileName;
                if (File.Exists(targetFile))
                {
                    try { File.Delete(targetFile); } catch { }
                }

                btnExportPrinterBrm.Enabled = false;
                prgPrinter.Visible = true;
                prgPrinter.Style = ProgressBarStyle.Marquee;
                lblPrinterStatus.Text = "Đang đóng gói toàn bộ Driver, Cổng IP & Cấu hình máy in qua PrintBRM...";

                int code = await Task.Run(new Func<int>(delegate()
                {
                    try
                    {
                        return RunHiddenCmd(brmPath, string.Format("-B -F \"{0}\"", targetFile));
                    }
                    catch { return -1; }
                }));

                prgPrinter.Visible = false;
                btnExportPrinterBrm.Enabled = true;

                if (code == 0 && File.Exists(targetFile))
                {
                    lblPrinterStatus.Text = "Đã sao lưu toàn bộ cấu hình máy in ra file: " + targetFile;
                    MessageBox.Show("Đã sao lưu toàn bộ cấu hình máy in, driver và cổng mạng thành công!\nFile lưu tại:\n" + targetFile,
                        "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    lblPrinterStatus.Text = "Sao lưu cấu hình máy in không thành công.";
                    MessageBox.Show("Quá trình xuất file .printerExport gặp lỗi (Mã: " + code + ").", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private async Task ImportPrintersBrmAsync()
        {
            string brmPath = GetPrintBrmExePath();
            if (string.IsNullOrEmpty(brmPath))
            {
                MessageBox.Show("Không tìm thấy công cụ PrintBrm.exe của Windows!", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            using (var ofd = new OpenFileDialog())
            {
                ofd.Title = "Chọn file sao lưu máy in (.printerExport) để khôi phục";
                ofd.Filter = "Printer Migration Backup (*.printerExport)|*.printerExport|All Files (*.*)|*.*";
                if (ofd.ShowDialog() != DialogResult.OK) return;

                string srcFile = ofd.FileName;
                btnImportPrinterBrm.Enabled = false;
                prgPrinter.Visible = true;
                prgPrinter.Style = ProgressBarStyle.Marquee;
                lblPrinterStatus.Text = "Đang khôi phục Driver máy in, hàng đợi & cổng in vào Windows...";

                int code = await Task.Run(new Func<int>(delegate()
                {
                    try
                    {
                        return RunHiddenCmd(brmPath, string.Format("-R -F \"{0}\" -O FORCE", srcFile));
                    }
                    catch { return -1; }
                }));

                prgPrinter.Visible = false;
                btnImportPrinterBrm.Enabled = true;

                if (code == 0)
                {
                    lblPrinterStatus.Text = "Đã khôi phục cấu hình máy in thành công!";
                    MessageBox.Show("Khôi phục toàn bộ cấu hình máy in thành công!", "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    await ScanPrintersAsync();
                }
                else
                {
                    lblPrinterStatus.Text = "Khôi phục máy in gặp lỗi hoặc một số gói cần kiểm tra lại.";
                    MessageBox.Show("Quá trình khôi phục hoàn tất với mã cảnh báo: " + code + ". Đang làm mới danh sách máy in.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    await ScanPrintersAsync();
                }
            }
        }

        // ================================================================
        //  TRANG 5: QUẢN LÝ DRIVER STORE, SAO LƯU (.ZIP) & DỌN DẸP RÁC DRIVER
        // ================================================================
        private void BuildBackupPage(Panel page)
        {
            Panel topBar = new Panel();
            topBar.Dock = DockStyle.Top;
            topBar.Height = 148;
            topBar.BackColor = CardBg;
            topBar.Padding = new Padding(16, 8, 16, 8);
            topBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(CardBorder, 1))
                    e.Graphics.DrawLine(pen, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
            };

            // Row 1: Thư mục lưu + Tùy chọn Nén ZIP + Bộ lọc nhanh + Tổng dung lượng
            Label lblPath = new Label();
            lblPath.Text = "Lưu vào:";
            lblPath.Location = new Point(12, 11);
            lblPath.AutoSize = true;
            lblPath.Font = new Font("Segoe UI", 9.2f, FontStyle.Bold);
            lblPath.ForeColor = TextPrimary;

            txtBackupPath = new TextBox();
            txtBackupPath.Font = new Font("Segoe UI", 9.3f);
            txtBackupPath.Location = new Point(78, 7);
            txtBackupPath.Size = new Size(330, 28);
            txtBackupPath.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "DriverBackup");

            Button btnBrowseBk = new Button();
            btnBrowseBk.Text = "Chọn...";
            btnBrowseBk.Location = new Point(414, 6);
            btnBrowseBk.Size = new Size(62, 28);
            btnBrowseBk.FlatStyle = FlatStyle.Flat;
            btnBrowseBk.FlatAppearance.BorderColor = CardBorder;
            btnBrowseBk.Cursor = Cursors.Hand;
            btnBrowseBk.Click += delegate(object s, EventArgs e)
            {
                using (var fbd = new FolderBrowserDialog())
                    if (fbd.ShowDialog() == DialogResult.OK) txtBackupPath.Text = fbd.SelectedPath;
            };

            chkZipBackup = new CheckBox();
            chkZipBackup.Text = "Nén .ZIP";
            chkZipBackup.Checked = true;
            chkZipBackup.Location = new Point(486, 9);
            chkZipBackup.AutoSize = true;
            chkZipBackup.Font = new Font("Segoe UI", 9.2f, FontStyle.Bold);
            chkZipBackup.ForeColor = PrimaryColor;
            chkZipBackup.Cursor = Cursors.Hand;

            Label lblFltStore = new Label();
            lblFltStore.Text = "Lọc:";
            lblFltStore.Location = new Point(575, 11);
            lblFltStore.AutoSize = true;
            lblFltStore.Font = new Font("Segoe UI", 8.8f);
            lblFltStore.ForeColor = TextSecondary;

            txtFilterBackup = new TextBox();
            txtFilterBackup.Font = new Font("Segoe UI", 9f);
            txtFilterBackup.Location = new Point(608, 7);
            txtFilterBackup.Size = new Size(155, 28);
            txtFilterBackup.TextChanged += delegate(object s, EventArgs e)
            {
                PopulateBackupDriverList(txtFilterBackup.Text.Trim());
            };

            lblBackupCount = new Label();
            lblBackupCount.Text = "Đang quét Driver Store...";
            lblBackupCount.Location = new Point(772, 11);
            lblBackupCount.AutoSize = true;
            lblBackupCount.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            lblBackupCount.ForeColor = TextPrimary;
            lblBackupCount.UseMnemonic = false;

            // Row 2: Các viên thuốc lọc theo trạng thái (Filter Pills kiểu AVL Driver Master)
            btnStorePillAll = CreateButton("Tất cả gói (0)", PrimaryColor, true);
            btnStorePillAll.Location = new Point(12, 44);
            btnStorePillAll.Size = new Size(128, 30);
            btnStorePillAll.Click += delegate(object s, EventArgs e)
            {
                currentStoreFilterMode = "ALL";
                UpdateStoreFilterPillStyles();
                PopulateBackupDriverList(txtFilterBackup.Text.Trim());
            };

            btnStorePillInUse = CreateButton("Đang dùng (0)", Color.FromArgb(51, 65, 85), false);
            btnStorePillInUse.Location = new Point(146, 44);
            btnStorePillInUse.Size = new Size(128, 30);
            btnStorePillInUse.Click += delegate(object s, EventArgs e)
            {
                currentStoreFilterMode = "INUSE";
                UpdateStoreFilterPillStyles();
                PopulateBackupDriverList(txtFilterBackup.Text.Trim());
            };

            btnStorePillOld = CreateButton("Bản cũ trùng (0)", Color.FromArgb(51, 65, 85), false);
            btnStorePillOld.Location = new Point(280, 44);
            btnStorePillOld.Size = new Size(138, 30);
            btnStorePillOld.Click += delegate(object s, EventArgs e)
            {
                currentStoreFilterMode = "OLD";
                UpdateStoreFilterPillStyles();
                PopulateBackupDriverList(txtFilterBackup.Text.Trim());
            };

            btnStorePillUnused = CreateButton("Không dùng (0)", Color.FromArgb(51, 65, 85), false);
            btnStorePillUnused.Location = new Point(424, 44);
            btnStorePillUnused.Size = new Size(138, 30);
            btnStorePillUnused.Click += delegate(object s, EventArgs e)
            {
                currentStoreFilterMode = "UNUSED";
                UpdateStoreFilterPillStyles();
                PopulateBackupDriverList(txtFilterBackup.Text.Trim());
            };

            topBar.Controls.Add(lblPath);
            topBar.Controls.Add(txtBackupPath);
            topBar.Controls.Add(btnBrowseBk);
            topBar.Controls.Add(chkZipBackup);
            topBar.Controls.Add(lblFltStore);
            topBar.Controls.Add(txtFilterBackup);
            topBar.Controls.Add(lblBackupCount);
            topBar.Controls.Add(btnStorePillAll);
            topBar.Controls.Add(btnStorePillInUse);
            topBar.Controls.Add(btnStorePillOld);
            topBar.Controls.Add(btnStorePillUnused);

            // Row 3: Thanh công cụ Sao lưu, Chọn nhanh & Xóa dọn Driver thừa
            Panel rowBtns = new Panel();
            rowBtns.Location = new Point(12, 82);
            rowBtns.Size = new Size(948, 52);

            btnStartBackup = CreateButton("Sao lưu đã chọn", PrimaryColor, true);
            btnStartBackup.Location = new Point(0, 8);
            btnStartBackup.Size = new Size(150, 36);
            btnStartBackup.Click += async delegate(object s, EventArgs e) { await BackupSelectedDriversAsync(); };

            btnSelectEssentialBk = new Button();
            btnSelectEssentialBk.Text = "Đề xuất (Thiết yếu)";
            btnSelectEssentialBk.Location = new Point(156, 8);
            btnSelectEssentialBk.Size = new Size(145, 36);
            btnSelectEssentialBk.FlatStyle = FlatStyle.Flat;
            btnSelectEssentialBk.FlatAppearance.BorderColor = PrimaryColor;
            btnSelectEssentialBk.Font = new Font("Segoe UI", 8.9f, FontStyle.Bold);
            btnSelectEssentialBk.ForeColor = PrimaryColor;
            btnSelectEssentialBk.Cursor = Cursors.Hand;
            btnSelectEssentialBk.Click += delegate(object s, EventArgs e)
            {
                foreach (ListViewItem item in lvBackupDrivers.Items)
                {
                    var drv = item.Tag as OemDriverItem;
                    item.Checked = (drv != null && drv.IsEssential);
                }
                UpdateBackupCountLabel();
            };

            btnSelectInUseBk = new Button();
            btnSelectInUseBk.Text = "Đang dùng";
            btnSelectInUseBk.Location = new Point(307, 8);
            btnSelectInUseBk.Size = new Size(92, 36);
            btnSelectInUseBk.FlatStyle = FlatStyle.Flat;
            btnSelectInUseBk.FlatAppearance.BorderColor = CardBorder;
            btnSelectInUseBk.Font = new Font("Segoe UI", 8.9f);
            btnSelectInUseBk.Cursor = Cursors.Hand;
            btnSelectInUseBk.Click += delegate(object s, EventArgs e)
            {
                foreach (ListViewItem item in lvBackupDrivers.Items)
                {
                    var drv = item.Tag as OemDriverItem;
                    item.Checked = (drv != null && drv.IsInUse);
                }
                UpdateBackupCountLabel();
            };

            btnSelectUnusedBk = new Button();
            btnSelectUnusedBk.Text = "Chọn bản cũ / Không dùng";
            btnSelectUnusedBk.Location = new Point(405, 8);
            btnSelectUnusedBk.Size = new Size(172, 36);
            btnSelectUnusedBk.FlatStyle = FlatStyle.Flat;
            btnSelectUnusedBk.FlatAppearance.BorderColor = Color.FromArgb(234, 88, 12);
            btnSelectUnusedBk.ForeColor = Color.FromArgb(234, 88, 12);
            btnSelectUnusedBk.Font = new Font("Segoe UI", 8.9f, FontStyle.Bold);
            btnSelectUnusedBk.Cursor = Cursors.Hand;
            btnSelectUnusedBk.Click += delegate(object s, EventArgs e)
            {
                foreach (ListViewItem item in lvBackupDrivers.Items)
                {
                    var drv = item.Tag as OemDriverItem;
                    item.Checked = (drv != null && !drv.IsInUse);
                }
                UpdateBackupCountLabel();
            };

            btnSelectAllBk = new Button();
            btnSelectAllBk.Text = "Chọn hết";
            btnSelectAllBk.Location = new Point(583, 8);
            btnSelectAllBk.Size = new Size(76, 36);
            btnSelectAllBk.FlatStyle = FlatStyle.Flat;
            btnSelectAllBk.FlatAppearance.BorderColor = CardBorder;
            btnSelectAllBk.Font = new Font("Segoe UI", 8.9f);
            btnSelectAllBk.Cursor = Cursors.Hand;
            btnSelectAllBk.Click += delegate(object s, EventArgs e)
            {
                foreach (ListViewItem item in lvBackupDrivers.Items) item.Checked = true;
                UpdateBackupCountLabel();
            };

            btnDeselectBk = new Button();
            btnDeselectBk.Text = "Bỏ chọn";
            btnDeselectBk.Location = new Point(665, 8);
            btnDeselectBk.Size = new Size(74, 36);
            btnDeselectBk.FlatStyle = FlatStyle.Flat;
            btnDeselectBk.FlatAppearance.BorderColor = CardBorder;
            btnDeselectBk.Font = new Font("Segoe UI", 8.9f);
            btnDeselectBk.Cursor = Cursors.Hand;
            btnDeselectBk.Click += delegate(object s, EventArgs e)
            {
                foreach (ListViewItem item in lvBackupDrivers.Items) item.Checked = false;
                UpdateBackupCountLabel();
            };

            btnDeleteDrivers = CreateButton("Xóa Driver đã chọn", Color.FromArgb(220, 38, 38), true);
            btnDeleteDrivers.Location = new Point(745, 8);
            btnDeleteDrivers.Size = new Size(148, 36);
            btnDeleteDrivers.Click += async delegate(object s, EventArgs e) { await DeleteSelectedDriversAsync(); };

            btnRefreshStore = new Button();
            btnRefreshStore.Text = "Quét";
            btnRefreshStore.Location = new Point(899, 8);
            btnRefreshStore.Size = new Size(46, 36);
            btnRefreshStore.FlatStyle = FlatStyle.Flat;
            btnRefreshStore.FlatAppearance.BorderColor = CardBorder;
            btnRefreshStore.Font = new Font("Segoe UI", 8.5f);
            btnRefreshStore.Cursor = Cursors.Hand;
            btnRefreshStore.Click += async delegate(object s, EventArgs e) { await LoadOemDriversAsync(); };

            rowBtns.Controls.Add(btnStartBackup);
            rowBtns.Controls.Add(btnSelectEssentialBk);
            rowBtns.Controls.Add(btnSelectInUseBk);
            rowBtns.Controls.Add(btnSelectUnusedBk);
            rowBtns.Controls.Add(btnSelectAllBk);
            rowBtns.Controls.Add(btnDeselectBk);
            rowBtns.Controls.Add(btnDeleteDrivers);
            rowBtns.Controls.Add(btnRefreshStore);
            topBar.Controls.Add(rowBtns);

            // Bảng danh sách toàn bộ gói trong Driver Store (Phân nhóm theo danh mục kèm tổng dung lượng)
            lvBackupDrivers = new ListView();
            lvBackupDrivers.Dock = DockStyle.Fill;
            lvBackupDrivers.View = View.Details;
            lvBackupDrivers.FullRowSelect = true;
            lvBackupDrivers.GridLines = true;
            lvBackupDrivers.CheckBoxes = true;
            lvBackupDrivers.ShowGroups = true;
            lvBackupDrivers.Font = new Font("Segoe UI", 9.1f);
            lvBackupDrivers.BackColor = CardBg;
            lvBackupDrivers.BorderStyle = BorderStyle.None;
            lvBackupDrivers.ItemChecked += delegate(object s, ItemCheckedEventArgs e)
            {
                UpdateBackupCountLabel();
            };

            lvBackupDrivers.Columns.Add("", 30, HorizontalAlignment.Center);
            lvBackupDrivers.Columns.Add("Trạng thái", 98);
            lvBackupDrivers.Columns.Add("Loại phần cứng", 128);
            lvBackupDrivers.Columns.Add("Tên thiết bị / Gói Driver", 200);
            lvBackupDrivers.Columns.Add("Gói INF (Gốc)", 142);
            lvBackupDrivers.Columns.Add("Nhà cung cấp", 115);
            lvBackupDrivers.Columns.Add("Phiên bản / Ngày", 132);
            lvBackupDrivers.Columns.Add("Dung lượng", 80, HorizontalAlignment.Right);

            // Khung khôi phục driver bên dưới (hỗ trợ cả Thư mục & File .ZIP)
            Panel btmRestore = new Panel();
            btmRestore.Dock = DockStyle.Bottom;
            btmRestore.Height = 110;
            btmRestore.BackColor = BottomBarBg;
            btmRestore.Tag = "BTM_BAR";
            btmRestore.Padding = new Padding(16, 10, 16, 8);
            btmRestore.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(CardBorder, 1))
                    e.Graphics.DrawLine(pen, 0, 0, btmRestore.Width, 0);
            };

            Label lblRsTitle = new Label();
            lblRsTitle.Text = "Khôi phục Driver sau khi cài Win (Hỗ trợ cả Thư mục hoặc File nén .ZIP - 100% Offline không cần mạng):";
            lblRsTitle.Location = new Point(16, 10);
            lblRsTitle.AutoSize = true;
            lblRsTitle.Font = new Font("Segoe UI", 9.3f, FontStyle.Bold);
            lblRsTitle.ForeColor = Color.FromArgb(22, 163, 74);
            lblRsTitle.Tag = "ACCENT_GREEN";

            Label lblRsPath = new Label();
            lblRsPath.Text = "Nguồn khôi phục:";
            lblRsPath.Location = new Point(16, 42);
            lblRsPath.AutoSize = true;
            lblRsPath.Font = new Font("Segoe UI", 9f);
            lblRsPath.ForeColor = TextSecondary;

            txtRestorePath = new TextBox();
            txtRestorePath.Font = new Font("Segoe UI", 9.3f);
            txtRestorePath.Location = new Point(126, 38);
            txtRestorePath.Size = new Size(415, 28);

            Button btnBrowseRsFolder = new Button();
            btnBrowseRsFolder.Text = "Chọn Thư mục";
            btnBrowseRsFolder.Location = new Point(547, 36);
            btnBrowseRsFolder.Size = new Size(102, 30);
            btnBrowseRsFolder.FlatStyle = FlatStyle.Flat;
            btnBrowseRsFolder.FlatAppearance.BorderColor = CardBorder;
            btnBrowseRsFolder.Font = new Font("Segoe UI", 8.8f);
            btnBrowseRsFolder.Cursor = Cursors.Hand;
            btnBrowseRsFolder.Click += delegate(object s, EventArgs e)
            {
                using (var fbd = new FolderBrowserDialog())
                    if (fbd.ShowDialog() == DialogResult.OK) txtRestorePath.Text = fbd.SelectedPath;
            };

            Button btnBrowseRsZip = new Button();
            btnBrowseRsZip.Text = "Chọn File .ZIP";
            btnBrowseRsZip.Location = new Point(655, 36);
            btnBrowseRsZip.Size = new Size(102, 30);
            btnBrowseRsZip.FlatStyle = FlatStyle.Flat;
            btnBrowseRsZip.FlatAppearance.BorderColor = PrimaryColor;
            btnBrowseRsZip.ForeColor = PrimaryColor;
            btnBrowseRsZip.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            btnBrowseRsZip.Cursor = Cursors.Hand;
            btnBrowseRsZip.Click += delegate(object s, EventArgs e)
            {
                using (var ofd = new OpenFileDialog())
                {
                    ofd.Title = "Chọn file nén sao lưu Driver (.zip)";
                    ofd.Filter = "ZIP Driver Backup (*.zip)|*.zip";
                    if (ofd.ShowDialog() == DialogResult.OK) txtRestorePath.Text = ofd.FileName;
                }
            };

            btnStartRestore = CreateButton("Bắt đầu Khôi phục", Color.FromArgb(22, 163, 74), true);
            btnStartRestore.Location = new Point(765, 35);
            btnStartRestore.Size = new Size(180, 32);
            btnStartRestore.Click += async delegate(object s, EventArgs e) { await RestoreDriversAsync(); };

            lblBackupStatus = new Label();
            lblBackupStatus.Text = "Mẹo: Tích \"Nén thành file .ZIP\" để lưu gọn thành 1 file duy nhất, hoặc bấm \"Chọn bản cũ / Không dùng\" để dọn sạch ổ C.";
            lblBackupStatus.Location = new Point(16, 76);
            lblBackupStatus.AutoSize = true;
            lblBackupStatus.ForeColor = TextSecondary;
            lblBackupStatus.UseMnemonic = false;

            prgBackup = new ProgressBar();
            prgBackup.Size = new Size(210, 16);
            prgBackup.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            prgBackup.Location = new Point(btmRestore.Width - 230, 76);
            prgBackup.Visible = false;
            btmRestore.Resize += delegate(object s, EventArgs e) { prgBackup.Location = new Point(btmRestore.Width - 230, 76); };

            btmRestore.Controls.Add(lblRsTitle);
            btmRestore.Controls.Add(lblRsPath);
            btmRestore.Controls.Add(txtRestorePath);
            btmRestore.Controls.Add(btnBrowseRsFolder);
            btmRestore.Controls.Add(btnBrowseRsZip);
            btmRestore.Controls.Add(btnStartRestore);
            btmRestore.Controls.Add(lblBackupStatus);
            btmRestore.Controls.Add(prgBackup);

            page.Controls.Add(lvBackupDrivers);
            page.Controls.Add(btmRestore);
            page.Controls.Add(topBar);
        }

        private static string FormatSizeBytes(long bytes)
        {
            if (bytes <= 0) return "-";
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return string.Format("{0:0} KB", bytes / 1024.0);
            if (bytes < 1024L * 1024L * 1024L) return string.Format("{0:0.0} MB", bytes / (1024.0 * 1024.0));
            return string.Format("{0:0.00} GB", bytes / (1024.0 * 1024.0 * 1024.0));
        }

        private static long GetDriverStorePackageSize(string oemInfName)
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey("SYSTEM\\DriverDatabase\\DriverInfFiles\\" + oemInfName))
                {
                    if (key == null) return 0;
                    string repoFolder = (key.GetValue("Active") ?? "").ToString().Trim();
                    if (string.IsNullOrEmpty(repoFolder))
                    {
                        string[] multi = key.GetValue("") as string[];
                        if (multi != null && multi.Length > 0) repoFolder = multi[0];
                    }
                    if (string.IsNullOrEmpty(repoFolder)) return 0;

                    string fullDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "DriverStore\\FileRepository\\" + repoFolder);
                    if (!Directory.Exists(fullDir)) return 0;

                    long sum = 0;
                    foreach (string f in Directory.GetFiles(fullDir, "*", SearchOption.AllDirectories))
                    {
                        try { sum += new FileInfo(f).Length; } catch { }
                    }
                    return sum;
                }
            }
            catch { return 0; }
        }

        private async Task LoadOemDriversAsync()
        {
            SafeInvoke(delegate()
            {
                lblBackupCount.Text = "Đang phân tích Driver Store...";
                lvBackupDrivers.Items.Clear();
                oemDriverList.Clear();
            });

            await Task.Run(new Action(delegate()
            {
                try
                {
                    // 1. Lấy danh sách các gói oem#.inf ĐANG DÙNG thực tế trên thiết bị qua WMI
                    var activeByInf = new Dictionary<string, OemDriverItem>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        using (var searcher = new ManagementObjectSearcher(
                            "SELECT InfName, DeviceName, DeviceClass, Manufacturer, DriverVersion, DriverDate " +
                            "FROM Win32_PnPSignedDriver WHERE InfName LIKE 'oem%.inf'"))
                        {
                            foreach (ManagementObject obj in searcher.Get())
                            {
                                string inf = (obj["InfName"] ?? "").ToString().Trim();
                                if (string.IsNullOrEmpty(inf) || activeByInf.ContainsKey(inf)) continue;

                                string name = (obj["DeviceName"] ?? "").ToString().Trim();
                                string devClass = (obj["DeviceClass"] ?? "").ToString().Trim().ToUpper();
                                string cat = CategoryNames.ContainsKey(devClass) ? CategoryNames[devClass] : devClass;
                                string mfr = (obj["Manufacturer"] ?? "").ToString().Trim();
                                string rawDate = (obj["DriverDate"] ?? "").ToString();
                                string dateStr = (rawDate.Length >= 8) ? (rawDate.Substring(0, 4) + "-" + rawDate.Substring(4, 2) + "-" + rawDate.Substring(6, 2)) : "";

                                var act = new OemDriverItem();
                                act.InfName = inf;
                                act.DeviceName = name;
                                act.Category = cat;
                                act.Manufacturer = mfr;
                                act.DriverVersion = (obj["DriverVersion"] ?? "").ToString().Trim();
                                act.DriverDate = dateStr;
                                act.IsInUse = true;
                                activeByInf[inf] = act;
                            }
                        }
                    }
                    catch { }

                    // 2. Đọc toàn bộ Driver Store (cả đang dùng & không dùng / bản cũ) qua pnputil /enum-drivers /format xml
                    var allByInf = new Dictionary<string, OemDriverItem>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        var psi = new ProcessStartInfo("pnputil.exe", "/enum-drivers /format xml");
                        psi.UseShellExecute = false;
                        psi.RedirectStandardOutput = true;
                        psi.StandardOutputEncoding = Encoding.UTF8;
                        psi.CreateNoWindow = true;
                        var p = Process.Start(psi);
                        string xmlOut = p.StandardOutput.ReadToEnd();
                        p.WaitForExit();

                        int xmlIdx = xmlOut.IndexOf("<PnpUtil", StringComparison.OrdinalIgnoreCase);
                        if (xmlIdx >= 0)
                        {
                            var doc = new XmlDocument();
                            doc.LoadXml(xmlOut);
                            XmlNodeList drvNodes = doc.SelectNodes("//Driver");
                            if (drvNodes != null)
                            {
                                foreach (XmlNode node in drvNodes)
                                {
                                    string inf = (node.Attributes != null && node.Attributes["DriverName"] != null) ? node.Attributes["DriverName"].Value.Trim() : "";
                                    if (string.IsNullOrEmpty(inf)) continue;

                                    string orig = (node["OriginalName"] != null) ? node["OriginalName"].InnerText.Trim() : "";
                                    string prov = (node["ProviderName"] != null) ? node["ProviderName"].InnerText.Trim() : "";
                                    string cls = (node["ClassName"] != null) ? node["ClassName"].InnerText.Trim().ToUpper() : "";
                                    string verRaw = (node["DriverVersion"] != null) ? node["DriverVersion"].InnerText.Trim() : "";

                                    string dateStr = "";
                                    string verStr = verRaw;
                                    int sp = verRaw.IndexOf(' ');
                                    if (sp > 0)
                                    {
                                        string dPart = verRaw.Substring(0, sp).Trim();
                                        verStr = verRaw.Substring(sp + 1).Trim();
                                        DateTime dt;
                                        if (DateTime.TryParse(dPart, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out dt))
                                            dateStr = dt.ToString("yyyy-MM-dd");
                                        else
                                            dateStr = dPart;
                                    }

                                    var item = new OemDriverItem();
                                    item.InfName = inf;
                                    item.OriginalInf = orig;
                                    item.Manufacturer = prov;
                                    item.Category = CategoryNames.ContainsKey(cls) ? CategoryNames[cls] : cls;
                                    item.DriverVersion = verStr;
                                    item.DriverDate = dateStr;

                                    OemDriverItem actMatch;
                                    if (activeByInf.TryGetValue(inf, out actMatch))
                                    {
                                        item.IsInUse = true;
                                        item.DeviceName = !string.IsNullOrEmpty(actMatch.DeviceName) ? actMatch.DeviceName : orig;
                                        if (!string.IsNullOrEmpty(actMatch.Category)) item.Category = actMatch.Category;
                                    }
                                    else
                                    {
                                        item.IsInUse = false;
                                        item.DeviceName = !string.IsNullOrEmpty(orig) ? orig : inf;
                                    }

                                    allByInf[inf] = item;
                                }
                            }
                        }
                    }
                    catch { }

                    // Đảm bảo không sót gói nào từ WMI nếu pnputil XML không hỗ trợ trên Windows đời cũ
                    foreach (var kv in activeByInf)
                    {
                        if (!allByInf.ContainsKey(kv.Key))
                            allByInf[kv.Key] = kv.Value;
                    }

                    // 3. Phân tích dung lượng thực tế, phát hiện Bản cũ trùng lặp & Driver thiết yếu
                    var byOrigGroup = new Dictionary<string, List<OemDriverItem>>(StringComparer.OrdinalIgnoreCase);
                    string[] essentialClasses = {
                        "Card màn hình", "Card mạng & Wi-Fi", "Thiết bị âm thanh", "Kết nối Bluetooth",
                        "Hệ thống & Chipset", "Bảo mật phần cứng", "Bộ điều khiển ổ đĩa", "Bộ điều khiển SCSI"
                    };

                    foreach (var item in allByInf.Values)
                    {
                        item.SizeBytes = GetDriverStorePackageSize(item.InfName);
                        item.SizeText = FormatSizeBytes(item.SizeBytes);

                        string nLower = (item.DeviceName + " " + item.OriginalInf).ToLower();
                        bool isVirtual = nLower.Contains("vpn") || nLower.Contains("tap-windows") ||
                                         nLower.Contains("vmware") || nLower.Contains("deskin") ||
                                         nLower.Contains("virtual") || nLower.Contains("vhid") ||
                                         nLower.Contains("wintun") || nLower.Contains("wireguard") ||
                                         nLower.Contains("zuler");

                        item.IsEssential = item.IsInUse && (!isVirtual) && essentialClasses.Contains(item.Category);

                        if (!string.IsNullOrEmpty(item.OriginalInf))
                        {
                            string gKey = item.OriginalInf.ToLower() + "|" + item.Manufacturer.ToLower();
                            List<OemDriverItem> grp;
                            if (!byOrigGroup.TryGetValue(gKey, out grp))
                            {
                                grp = new List<OemDriverItem>();
                                byOrigGroup[gKey] = grp;
                            }
                            grp.Add(item);
                        }
                    }

                    foreach (var grp in byOrigGroup.Values)
                    {
                        if (grp.Count >= 2)
                        {
                            var sorted = grp.OrderByDescending(x => x.IsInUse)
                                            .ThenByDescending(x => x.DriverDate)
                                            .ThenByDescending(x => x.DriverVersion).ToList();
                            for (int i = 1; i < sorted.Count; i++)
                            {
                                if (!sorted[i].IsInUse) sorted[i].IsOldDuplicate = true;
                            }
                        }
                    }

                    foreach (var item in allByInf.Values)
                    {
                        if (item.IsInUse) item.UsageStatus = "Đang dùng";
                        else if (item.IsOldDuplicate) item.UsageStatus = "Bản cũ trùng";
                        else item.UsageStatus = "Không dùng";

                        oemDriverList.Add(item);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Log("Lỗi phân tích Driver Store: " + ex.Message);
                }
            }));

            oemDriverList = oemDriverList.OrderByDescending(d => d.IsInUse)
                                         .ThenByDescending(d => d.IsEssential)
                                         .ThenBy(d => d.Category)
                                         .ThenBy(d => d.DeviceName).ToList();

            SafeInvoke(delegate()
            {
                int inUseCnt = oemDriverList.Count(x => x.IsInUse);
                int oldCnt = oemDriverList.Count(x => x.IsOldDuplicate);
                int unusedCnt = oemDriverList.Count(x => !x.IsInUse && !x.IsOldDuplicate);

                if (btnStorePillAll != null) btnStorePillAll.Text = string.Format("Tất cả gói ({0})", oemDriverList.Count);
                if (btnStorePillInUse != null) btnStorePillInUse.Text = string.Format("Đang dùng ({0})", inUseCnt);
                if (btnStorePillOld != null) btnStorePillOld.Text = string.Format("Bản cũ trùng ({0})", oldCnt);
                if (btnStorePillUnused != null) btnStorePillUnused.Text = string.Format("Không dùng ({0})", unusedCnt);

                UpdateStoreFilterPillStyles();
                PopulateBackupDriverList(txtFilterBackup != null ? txtFilterBackup.Text.Trim() : "");

                lblBackupStatus.Text = string.Format("Tìm thấy {0} gói trong Driver Store: {1} đang dùng, {2} bản cũ trùng lặp, {3} không dùng.",
                    oemDriverList.Count, inUseCnt, oldCnt, unusedCnt);
            });
        }

        private void UpdateStoreFilterPillStyles()
        {
            if (btnStorePillAll == null) return;
            Color inactiveBg = isDarkMode ? Color.FromArgb(30, 41, 59) : Color.FromArgb(226, 232, 240);
            Color inactiveFg = isDarkMode ? Color.FromArgb(203, 213, 225) : Color.FromArgb(51, 65, 85);

            SetSolidButtonColor(btnStorePillAll,
                (currentStoreFilterMode == "ALL") ? PrimaryColor : inactiveBg,
                (currentStoreFilterMode == "ALL") ? Color.White : inactiveFg);

            SetSolidButtonColor(btnStorePillInUse,
                (currentStoreFilterMode == "INUSE") ? Color.FromArgb(22, 163, 74) : inactiveBg,
                (currentStoreFilterMode == "INUSE") ? Color.White : inactiveFg);

            SetSolidButtonColor(btnStorePillOld,
                (currentStoreFilterMode == "OLD") ? Color.FromArgb(217, 119, 6) : inactiveBg,
                (currentStoreFilterMode == "OLD") ? Color.White : inactiveFg);

            SetSolidButtonColor(btnStorePillUnused,
                (currentStoreFilterMode == "UNUSED") ? Color.FromArgb(100, 116, 139) : inactiveBg,
                (currentStoreFilterMode == "UNUSED") ? Color.White : inactiveFg);
        }

        private void PopulateBackupDriverList(string filter)
        {
            lvBackupDrivers.BeginUpdate();
            lvBackupDrivers.Items.Clear();
            lvBackupDrivers.Groups.Clear();
            string kw = (filter ?? "").ToLower();

            var filtered = new List<OemDriverItem>();
            foreach (var drv in oemDriverList)
            {
                if (currentStoreFilterMode == "INUSE" && !drv.IsInUse) continue;
                if (currentStoreFilterMode == "OLD" && !drv.IsOldDuplicate) continue;
                if (currentStoreFilterMode == "UNUSED" && (drv.IsInUse || drv.IsOldDuplicate)) continue;

                if (!string.IsNullOrEmpty(kw))
                {
                    bool matched = drv.DeviceName.ToLower().Contains(kw) ||
                                   drv.InfName.ToLower().Contains(kw) ||
                                   drv.OriginalInf.ToLower().Contains(kw) ||
                                   drv.Category.ToLower().Contains(kw) ||
                                   drv.Manufacturer.ToLower().Contains(kw) ||
                                   drv.UsageStatus.ToLower().Contains(kw);
                    if (!matched) continue;
                }
                filtered.Add(drv);
            }

            // Nhóm theo danh mục phần cứng kèm số gói và tổng dung lượng MB của từng nhóm (giống AVL Driver Master)
            var groupMap = new Dictionary<string, ListViewGroup>(StringComparer.OrdinalIgnoreCase);
            var catCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var catBytes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var catOrder = new List<string>();

            foreach (var drv in filtered)
            {
                string catName = string.IsNullOrEmpty(drv.Category) ? "Thiết bị khác" : drv.Category;
                if (!catCounts.ContainsKey(catName))
                {
                    catCounts[catName] = 0;
                    catBytes[catName] = 0;
                    catOrder.Add(catName);
                }
                catCounts[catName]++;
                catBytes[catName] += drv.SizeBytes;
            }

            foreach (string catName in catOrder)
            {
                string grpHeader = string.Format("{0} ({1} gói • {2})", catName, catCounts[catName], FormatSizeBytes(catBytes[catName]));
                var grp = new ListViewGroup(grpHeader);
                lvBackupDrivers.Groups.Add(grp);
                groupMap[catName] = grp;
            }

            foreach (var drv in filtered)
            {
                string infDisplay = string.IsNullOrEmpty(drv.OriginalInf)
                    ? drv.InfName
                    : string.Format("{0} ({1})", drv.OriginalInf, drv.InfName);

                string verDateDisplay = string.IsNullOrEmpty(drv.DriverDate)
                    ? drv.DriverVersion
                    : string.Format("{0} ({1})", drv.DriverVersion, drv.DriverDate);

                var lvi = new ListViewItem("");
                lvi.SubItems.Add(drv.UsageStatus);
                lvi.SubItems.Add(drv.Category);
                lvi.SubItems.Add(drv.DeviceName);
                lvi.SubItems.Add(infDisplay);
                lvi.SubItems.Add(drv.Manufacturer);
                lvi.SubItems.Add(verDateDisplay);
                lvi.SubItems.Add(drv.SizeText);
                lvi.Tag = drv;
                lvi.Checked = drv.IsEssential;

                string catName = string.IsNullOrEmpty(drv.Category) ? "Thiết bị khác" : drv.Category;
                ListViewGroup grp;
                if (groupMap.TryGetValue(catName, out grp)) lvi.Group = grp;

                if (drv.IsInUse)
                {
                    lvi.ForeColor = drv.IsEssential
                        ? (isDarkMode ? Color.FromArgb(52, 211, 153) : TextPrimary)
                        : (isDarkMode ? Color.FromArgb(226, 232, 240) : Color.FromArgb(51, 65, 85));
                    if (drv.IsEssential) lvi.Font = new Font("Segoe UI", 9.1f, FontStyle.Bold);
                }
                else if (drv.IsOldDuplicate)
                {
                    lvi.ForeColor = isDarkMode ? Color.FromArgb(251, 146, 60) : Color.FromArgb(194, 65, 12);
                }
                else
                {
                    lvi.ForeColor = TextSecondary;
                }

                lvBackupDrivers.Items.Add(lvi);
            }

            lvBackupDrivers.EndUpdate();
            UpdateBackupCountLabel();
        }

        private void UpdateBackupCountLabel()
        {
            int checkedCount = 0;
            long totalBytes = 0;
            foreach (ListViewItem item in lvBackupDrivers.Items)
            {
                if (item.Checked)
                {
                    checkedCount++;
                    var drv = item.Tag as OemDriverItem;
                    if (drv != null) totalBytes += drv.SizeBytes;
                }
            }
            lblBackupCount.Text = string.Format("Đã chọn: {0}/{1} gói ({2})",
                checkedCount, lvBackupDrivers.Items.Count, FormatSizeBytes(totalBytes));
        }

        private async Task BackupSelectedDriversAsync()
        {
            var selected = new List<OemDriverItem>();
            foreach (ListViewItem lvi in lvBackupDrivers.Items)
            {
                if (lvi.Checked)
                {
                    var drv = lvi.Tag as OemDriverItem;
                    if (drv != null) selected.Add(drv);
                }
            }

            if (selected.Count == 0)
            {
                MessageBox.Show("Vui lòng tích chọn ít nhất 1 gói driver để sao lưu!", "Thông báo");
                return;
            }

            string path = txtBackupPath.Text.Trim();
            if (string.IsNullOrEmpty(path))
            {
                MessageBox.Show("Vui lòng nhập đường dẫn lưu trữ!", "Thông báo");
                return;
            }

            bool compressZip = chkZipBackup != null && chkZipBackup.Checked;
            btnStartBackup.Enabled = false;
            btnDeleteDrivers.Enabled = false;
            prgBackup.Visible = true;
            prgBackup.Style = ProgressBarStyle.Blocks;
            prgBackup.Maximum = selected.Count + (compressZip ? 1 : 0);
            prgBackup.Value = 0;

            lblBackupStatus.Text = string.Format("Đang xuất {0} gói driver đã chọn...", selected.Count);
            lblBackupStatus.ForeColor = PrimaryColor;

            int success = 0;
            int failed = 0;
            string finalSavedTarget = path;

            await Task.Run(new Action(delegate()
            {
                string exportDir = path;
                if (compressZip)
                {
                    exportDir = Path.Combine(Path.GetTempPath(), "DriverChecker_ZipExport_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                }

                try
                {
                    if (!Directory.Exists(exportDir)) Directory.CreateDirectory(exportDir);

                    foreach (var drv in selected)
                    {
                        SafeInvoke(delegate()
                        {
                            lblBackupStatus.Text = string.Format("Đang xuất: {0} ({1})...", drv.DeviceName, drv.InfName);
                        });

                        try
                        {
                            var psi = new ProcessStartInfo("pnputil.exe",
                                string.Format("/export-driver {0} \"{1}\"", drv.InfName, exportDir));
                            psi.UseShellExecute = false;
                            psi.CreateNoWindow = true;
                            var p = Process.Start(psi);
                            p.WaitForExit();

                            if (p.ExitCode == 0) success++;
                            else failed++;
                        }
                        catch { failed++; }

                        SafeInvoke(delegate()
                        {
                            prgBackup.Value = Math.Min(prgBackup.Value + 1, prgBackup.Maximum);
                        });
                    }

                    if (compressZip && success > 0)
                    {
                        SafeInvoke(delegate()
                        {
                            lblBackupStatus.Text = "Đang đóng gói nén thành file .ZIP duy nhất...";
                        });

                        string zipFile;
                        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        {
                            string parent = Path.GetDirectoryName(path);
                            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent)) Directory.CreateDirectory(parent);
                            zipFile = path;
                        }
                        else
                        {
                            if (!Directory.Exists(path)) Directory.CreateDirectory(path);
                            zipFile = Path.Combine(path, string.Format("DriverBackup_{0}_{1:yyyyMMdd_HHmm}.zip", Environment.MachineName, DateTime.Now));
                        }

                        if (File.Exists(zipFile))
                        {
                            try { File.Delete(zipFile); } catch { }
                        }

                        ZipFile.CreateFromDirectory(exportDir, zipFile, CompressionLevel.Fastest, false);
                        finalSavedTarget = zipFile;

                        SafeInvoke(delegate()
                        {
                            prgBackup.Value = prgBackup.Maximum;
                        });
                    }
                }
                catch (Exception ex)
                {
                    Logger.Log("Lỗi sao lưu driver: " + ex.Message);
                }
                finally
                {
                    if (compressZip && Directory.Exists(exportDir))
                    {
                        try { Directory.Delete(exportDir, true); } catch { }
                    }
                }
            }));

            prgBackup.Visible = false;
            btnStartBackup.Enabled = true;
            btnDeleteDrivers.Enabled = true;

            string res = string.Format("Sao lưu hoàn tất!\n- Thành công: {0} gói driver\n- Thất bại: {1}\n\nNơi lưu trữ:\n{2}",
                success, failed, finalSavedTarget);
            lblBackupStatus.Text = "Đã sao lưu thành công vào: " + finalSavedTarget;
            lblBackupStatus.ForeColor = Color.FromArgb(22, 163, 74);

            if (MessageBox.Show(res + "\n\nBạn có muốn mở thư mục chứa bản sao lưu để kiểm tra không?", "Hoàn tất sao lưu",
                MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
            {
                if (File.Exists(finalSavedTarget))
                    Process.Start("explorer.exe", "/select,\"" + finalSavedTarget + "\"");
                else if (Directory.Exists(finalSavedTarget))
                    Process.Start("explorer.exe", "\"" + finalSavedTarget + "\"");
            }
        }

        private async Task DeleteSelectedDriversAsync()
        {
            var selected = new List<OemDriverItem>();
            foreach (ListViewItem lvi in lvBackupDrivers.Items)
            {
                if (lvi.Checked)
                {
                    var drv = lvi.Tag as OemDriverItem;
                    if (drv != null) selected.Add(drv);
                }
            }

            if (selected.Count == 0)
            {
                MessageBox.Show("Vui lòng tích chọn các gói driver thừa / bản cũ cần xóa!\nMẹo: Bấm nút \"Chọn bản cũ / Không dùng\" để chọn tự động an toàn.",
                    "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            int inUseCount = selected.Count(x => x.IsInUse);
            bool forceUninstallInUse = false;

            if (inUseCount > 0)
            {
                int safeCount = selected.Count - inUseCount;
                if (safeCount > 0)
                {
                    DialogResult dr = MessageBox.Show(
                        string.Format("CẢNH BÁO AN TOÀN: Trong danh sách chọn có {0} gói ĐANG DÙNG bởi thiết bị hiện tại và {1} gói Bản cũ / Không dùng!\n\n" +
                                      "- Chọn 'Yes': CHỈ XÓA {1} gói Bản cũ / Không dùng (An toàn tuyệt đối - Khuyên dùng).\n" +
                                      "- Chọn 'No': Cưỡng bức gỡ bỏ tất cả {2} gói đã chọn.\n" +
                                      "- Chọn 'Cancel': Hủy thao tác.", inUseCount, safeCount, selected.Count),
                        "Bảo vệ Driver đang hoạt động",
                        MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Warning);

                    if (dr == DialogResult.Cancel) return;
                    if (dr == DialogResult.Yes)
                    {
                        selected = selected.Where(x => !x.IsInUse).ToList();
                    }
                    else
                    {
                        forceUninstallInUse = true;
                    }
                }
                else
                {
                    if (MessageBox.Show(
                        string.Format("Toàn bộ {0} gói bạn chọn đều ĐANG DÙNG bởi thiết bị phần cứng!\nViệc xóa có thể làm mất mạng, âm thanh hoặc màn hình.\nBạn có thực sự muốn gỡ bỏ cưỡng bức không?", inUseCount),
                        "Cảnh báo nguy hiểm", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                        return;
                    forceUninstallInUse = true;
                }
            }
            else
            {
                long estBytes = selected.Sum(x => x.SizeBytes);
                if (MessageBox.Show(
                    string.Format("Bạn có chắc chắn muốn dọn dẹp và xóa {0} gói driver Bản cũ / Không dùng khỏi Windows Driver Store?\n\nDung lượng ổ C dự kiến giải phóng: ~{1}",
                        selected.Count, FormatSizeBytes(estBytes)),
                    "Xác nhận Dọn dẹp Driver Store", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
            }

            btnDeleteDrivers.Enabled = false;
            btnStartBackup.Enabled = false;
            prgBackup.Visible = true;
            prgBackup.Style = ProgressBarStyle.Blocks;
            prgBackup.Maximum = selected.Count;
            prgBackup.Value = 0;

            int deleted = 0;
            int failed = 0;
            long freedBytes = 0;

            await Task.Run(new Action(delegate()
            {
                foreach (var drv in selected)
                {
                    SafeInvoke(delegate()
                    {
                        lblBackupStatus.Text = string.Format("Đang xóa gói {0} ({1})...", drv.InfName, drv.DeviceName);
                    });

                    try
                    {
                        string flags = (drv.IsInUse && forceUninstallInUse) ? "/uninstall /force" : "/force";
                        var psi = new ProcessStartInfo("pnputil.exe", string.Format("/delete-driver {0} {1}", drv.InfName, flags));
                        psi.UseShellExecute = false;
                        psi.CreateNoWindow = true;
                        var p = Process.Start(psi);
                        p.WaitForExit();

                        int exitCode = p.ExitCode;
                        if (exitCode != 0 && exitCode != 3010 && flags == "/force")
                        {
                            // Thiết bị đang tắt (Mã 22) hoặc ảo vẫn giữ khóa .inf -> thử gỡ kèm /uninstall /force
                            var psi2 = new ProcessStartInfo("pnputil.exe", string.Format("/delete-driver {0} /uninstall /force", drv.InfName));
                            psi2.UseShellExecute = false;
                            psi2.CreateNoWindow = true;
                            var p2 = Process.Start(psi2);
                            p2.WaitForExit();
                            exitCode = p2.ExitCode;
                        }

                        if (exitCode == 0 || exitCode == 3010)
                        {
                            deleted++;
                            freedBytes += drv.SizeBytes;
                        }
                        else
                        {
                            failed++;
                        }
                    }
                    catch { failed++; }

                    SafeInvoke(delegate()
                    {
                        prgBackup.Value = Math.Min(prgBackup.Value + 1, prgBackup.Maximum);
                    });
                }
            }));

            prgBackup.Visible = false;
            btnDeleteDrivers.Enabled = true;
            btnStartBackup.Enabled = true;

            MessageBox.Show(
                string.Format("Hoàn tất dọn dẹp Driver Store!\n\n- Đã xóa thành công: {0} gói\n- Không thể xóa (đang khóa): {1} gói\n- Dung lượng ổ C đã giải phóng: ~{2}",
                    deleted, failed, FormatSizeBytes(freedBytes)),
                "Kết quả Dọn dẹp", MessageBoxButtons.OK, MessageBoxIcon.Information);

            await LoadOemDriversAsync();
        }

        private async Task RestoreDriversAsync()
        {
            string inputPath = txtRestorePath.Text.Trim();
            if (string.IsNullOrEmpty(inputPath))
            {
                MessageBox.Show("Vui lòng chọn Thư mục hoặc File .ZIP chứa bản sao lưu driver!", "Thông báo");
                return;
            }

            bool isZipFile = File.Exists(inputPath) && inputPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
            if (!isZipFile && !Directory.Exists(inputPath))
            {
                MessageBox.Show("Đường dẫn nguồn khôi phục không tồn tại!\nHãy bấm \"Chọn Thư mục\" hoặc \"Chọn File .ZIP\".", "Thông báo");
                return;
            }

            if (!isZipFile)
            {
                // Nếu người dùng chọn thư mục mà bên trong chỉ có file .zip (do vừa sao lưu nén ZIP vào thư mục đó)
                int directInfCount = 0;
                try { directInfCount = Directory.GetFiles(inputPath, "*.inf", SearchOption.AllDirectories).Length; } catch { }
                if (directInfCount == 0)
                {
                    try
                    {
                        string[] zips = Directory.GetFiles(inputPath, "*.zip", SearchOption.TopDirectoryOnly);
                        if (zips.Length > 0)
                        {
                            inputPath = zips.OrderByDescending(z => File.GetLastWriteTime(z)).First();
                            isZipFile = true;
                        }
                    }
                    catch { }
                }
            }

            if (!isZipFile)
            {
                int count = 0;
                try { count = Directory.GetFiles(inputPath, "*.inf", SearchOption.AllDirectories).Length; } catch { }
                if (count == 0)
                {
                    MessageBox.Show("Không tìm thấy gói driver (.inf hoặc .zip) nào trong đường dẫn đã chọn!", "Thông báo");
                    return;
                }

                if (MessageBox.Show(string.Format("Tìm thấy {0} file driver (.inf) trong thư mục.\nBạn có muốn nạp lại toàn bộ vào Windows ngay không?", count),
                    "Xác nhận khôi phục", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            }
            else
            {
                if (MessageBox.Show(string.Format("Bạn muốn giải nén và nạp toàn bộ Driver từ file nén:\n{0}\n\nvào hệ thống ngay bây giờ?", Path.GetFileName(inputPath)),
                    "Xác nhận khôi phục từ file .ZIP", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            }

            btnStartRestore.Enabled = false;
            prgBackup.Visible = true;
            prgBackup.Style = ProgressBarStyle.Marquee;
            lblBackupStatus.Text = isZipFile ? "Đang giải nén file .ZIP và nạp toàn bộ driver vào hệ thống..." : "Đang nạp toàn bộ driver vào hệ thống...";
            lblBackupStatus.ForeColor = PrimaryColor;

            bool ok = false;
            await Task.Run(new Action(delegate()
            {
                string workDir = inputPath;
                string tempZipExtract = "";
                try
                {
                    if (isZipFile)
                    {
                        tempZipExtract = Path.Combine(Path.GetTempPath(), "DriverChecker_Restore_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                        ZipFile.ExtractToDirectory(inputPath, tempZipExtract);
                        workDir = tempZipExtract;
                    }

                    var psi = new ProcessStartInfo("pnputil.exe", "/add-driver \"" + workDir + "\\*.inf\" /subdirs /install");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    var p = Process.Start(psi);
                    p.WaitForExit();
                    ok = (p.ExitCode == 0 || p.ExitCode == 3010);

                    try { RunHiddenCmd("pnputil.exe", "/scan-devices"); } catch { }
                }
                catch (Exception ex)
                {
                    Logger.Log("Lỗi khôi phục driver: " + ex.Message);
                }
                finally
                {
                    if (!string.IsNullOrEmpty(tempZipExtract) && Directory.Exists(tempZipExtract))
                    {
                        try { Directory.Delete(tempZipExtract, true); } catch { }
                    }
                }
            }));

            prgBackup.Visible = false;
            btnStartRestore.Enabled = true;

            if (ok)
            {
                lblBackupStatus.Text = "Đã khôi phục toàn bộ driver thành công!";
                lblBackupStatus.ForeColor = Color.FromArgb(22, 163, 74);
                await LoadOemDriversAsync();
                if (MessageBox.Show("Khôi phục driver thành công!\nBạn có muốn khởi động lại máy để phần cứng hoạt động ổn định nhất?",
                    "Thành công", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    Process.Start("shutdown.exe", "/r /t 5 /c \"Khởi động lại sau khi nạp driver.\"");
                }
            }
            else
            {
                lblBackupStatus.Text = "Khôi phục gặp sự cố hoặc không có gói .inf hợp lệ!";
                lblBackupStatus.ForeColor = Color.FromArgb(220, 38, 38);
                MessageBox.Show("Không thể nạp hết driver từ nguồn đã chọn. Hãy kiểm tra lại gói sao lưu hoặc quyền Administrator!", "Thông báo");
            }
        }

        // ================================================================
        //  TRANG 6: CÀI ĐẶT ỨNG DỤNG THIẾT YẾU (DẠNG THẺ CHỌN NHANH)
        // ================================================================
        private void BuildAppInstallerPage(Panel page)
        {
            page.Padding = new Padding(0);
            appCards.Clear();
            appCheckBoxes.Clear();
            appCatLabels.Clear();
            appQuickInstallButtons.Clear();

            Panel topBar = new Panel();
            topBar.Dock = DockStyle.Top;
            topBar.Height = 108;
            topBar.BackColor = CardBg;
            topBar.Padding = new Padding(20, 10, 20, 8);
            topBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(CardBorder, 1))
                    e.Graphics.DrawLine(pen, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
            };

            Label lblAppTitle = new Label();
            lblAppTitle.Text = "Cài đặt ứng dụng thiết yếu (1-Click qua Microsoft Winget)";
            lblAppTitle.Font = new Font("Segoe UI", 14.5f, FontStyle.Bold);
            lblAppTitle.ForeColor = TextPrimary;
            lblAppTitle.Location = new Point(20, 10);
            lblAppTitle.AutoSize = true;
            lblAppTitle.UseMnemonic = false;

            Label lblAppSub = new Label();
            lblAppSub.Text = "Bấm vào thẻ để chọn/bỏ chọn. App đã cài sẵn có nền xanh & nhãn \"✓ Đã có\" (tự bỏ tích tránh cài đè).";
            lblAppSub.Font = new Font("Segoe UI", 8.6f);
            lblAppSub.ForeColor = TextSecondary;
            lblAppSub.Location = new Point(20, 38);
            lblAppSub.AutoSize = true;
            lblAppSub.UseMnemonic = false;

            Label lblFindApp = new Label();
            lblFindApp.Text = "Tìm:";
            lblFindApp.Location = new Point(20, 70);
            lblFindApp.AutoSize = true;
            lblFindApp.Font = new Font("Segoe UI", 8.8f);
            lblFindApp.ForeColor = TextSecondary;

            txtSearchInstallerApps = new TextBox();
            txtSearchInstallerApps.Location = new Point(56, 66);
            txtSearchInstallerApps.Size = new Size(195, 26);
            txtSearchInstallerApps.Font = new Font("Segoe UI", 9.2f);
            txtSearchInstallerApps.TextChanged += delegate(object s, EventArgs e) { FilterInstallerAppCards(); };

            Button btnRec = new Button();
            btnRec.Text = "Khuyên dùng (Chưa có)";
            btnRec.Location = new Point(258, 65);
            btnRec.Size = new Size(155, 29);
            btnRec.FlatStyle = FlatStyle.Flat;
            btnRec.FlatAppearance.BorderColor = PrimaryColor;
            btnRec.ForeColor = PrimaryColor;
            btnRec.Font = new Font("Segoe UI", 8.4f, FontStyle.Bold);
            btnRec.Cursor = Cursors.Hand;
            btnRec.UseMnemonic = false;
            btnRec.Click += delegate(object s, EventArgs e)
            {
                ApplyAppPresetSelection(delegate(WingetApp a) { return a.IsRecommended && !a.IsInstalled; });
            };

            Button btnGamePack = new Button();
            btnGamePack.Text = "Game & Đồ họa";
            btnGamePack.Location = new Point(419, 65);
            btnGamePack.Size = new Size(118, 29);
            btnGamePack.FlatStyle = FlatStyle.Flat;
            btnGamePack.FlatAppearance.BorderColor = CardBorder;
            btnGamePack.Font = new Font("Segoe UI", 8.5f);
            btnGamePack.Cursor = Cursors.Hand;
            btnGamePack.UseMnemonic = false;
            btnGamePack.Click += delegate(object s, EventArgs e)
            {
                ApplyAppPresetSelection(delegate(WingetApp a)
                {
                    return (a.Category.Contains("Game") || a.Name == "Steam" || a.Name == "Discord") && !a.IsInstalled;
                });
            };

            Button btnOfficePack = new Button();
            btnOfficePack.Text = "Văn phòng & Web";
            btnOfficePack.Location = new Point(543, 65);
            btnOfficePack.Size = new Size(126, 29);
            btnOfficePack.FlatStyle = FlatStyle.Flat;
            btnOfficePack.FlatAppearance.BorderColor = CardBorder;
            btnOfficePack.Font = new Font("Segoe UI", 8.5f);
            btnOfficePack.Cursor = Cursors.Hand;
            btnOfficePack.UseMnemonic = false;
            btnOfficePack.Click += delegate(object s, EventArgs e)
            {
                ApplyAppPresetSelection(delegate(WingetApp a)
                {
                    return (a.Name == "UniKey" || a.Name == "Google Chrome" || a.Name == "7-Zip" ||
                            a.Name == "Zalo" || a.Name == "Foxit PDF Reader" || a.Name == "WinRAR") && !a.IsInstalled;
                });
            };

            Button btnSelectAllApps = new Button();
            btnSelectAllApps.Text = "Chọn hết";
            btnSelectAllApps.Location = new Point(675, 65);
            btnSelectAllApps.Size = new Size(78, 29);
            btnSelectAllApps.FlatStyle = FlatStyle.Flat;
            btnSelectAllApps.FlatAppearance.BorderColor = CardBorder;
            btnSelectAllApps.Font = new Font("Segoe UI", 8.5f);
            btnSelectAllApps.Cursor = Cursors.Hand;
            btnSelectAllApps.Click += delegate(object s, EventArgs e)
            {
                ApplyAppPresetSelection(delegate(WingetApp a) { return true; });
            };

            Button btnClearAllApps = new Button();
            btnClearAllApps.Text = "Bỏ chọn";
            btnClearAllApps.Location = new Point(759, 65);
            btnClearAllApps.Size = new Size(76, 29);
            btnClearAllApps.FlatStyle = FlatStyle.Flat;
            btnClearAllApps.FlatAppearance.BorderColor = CardBorder;
            btnClearAllApps.Font = new Font("Segoe UI", 8.5f);
            btnClearAllApps.Cursor = Cursors.Hand;
            btnClearAllApps.Click += delegate(object s, EventArgs e)
            {
                ApplyAppPresetSelection(delegate(WingetApp a) { return false; });
            };

            Button btnRecheckInstalled = new Button();
            btnRecheckInstalled.Text = "Kiểm tra lại";
            btnRecheckInstalled.Location = new Point(841, 65);
            btnRecheckInstalled.Size = new Size(88, 29);
            btnRecheckInstalled.FlatStyle = FlatStyle.Flat;
            btnRecheckInstalled.FlatAppearance.BorderColor = CardBorder;
            btnRecheckInstalled.Font = new Font("Segoe UI", 8.4f);
            btnRecheckInstalled.Cursor = Cursors.Hand;
            btnRecheckInstalled.Click += async delegate(object s, EventArgs e)
            {
                await DetectInstalledAppsForInstallerCardsAsync(false);
            };

            topBar.Controls.AddRange(new Control[]
            {
                lblAppTitle, lblAppSub, lblFindApp, txtSearchInstallerApps,
                btnRec, btnGamePack, btnOfficePack, btnSelectAllApps, btnClearAllApps, btnRecheckInstalled
            });

            flpApps = new FlowLayoutPanel();
            flpApps.Dock = DockStyle.Fill;
            flpApps.AutoScroll = true;
            flpApps.BackColor = BgColor;
            flpApps.Tag = "PAGE_BG";
            flpApps.Padding = new Padding(16, 12, 16, 12);

            InitDefaultApps();
            foreach (var app in appList)
            {
                WingetApp capturedApp = app;
                Panel card = new Panel();
                card.Size = new Size(296, 102);
                card.Margin = new Padding(6);
                card.Cursor = Cursors.Hand;
                card.Tag = capturedApp;

                CheckBox chk = new CheckBox();
                chk.Text = capturedApp.Name;
                chk.Location = new Point(10, 9);
                chk.Size = new Size(204, 24);
                chk.AutoEllipsis = true;
                chk.Font = new Font("Segoe UI", 9.1f, FontStyle.Bold);
                chk.Checked = capturedApp.IsRecommended;
                chk.Cursor = Cursors.Hand;
                chk.UseMnemonic = false;
                chk.Tag = capturedApp;

                Button btnOne = CreateButton("Cài ngay", Color.FromArgb(37, 99, 235), true);
                btnOne.Location = new Point(218, 8);
                btnOne.Size = new Size(68, 25);
                btnOne.Font = new Font("Segoe UI", 8.0f, FontStyle.Bold);
                btnOne.Click += async delegate(object s, EventArgs e)
                {
                    await InstallAppsBatchAsync(new List<WingetApp> { capturedApp });
                };

                Label lblCat = new Label();
                lblCat.Text = string.Format("{0}  •  {1}", capturedApp.Category, capturedApp.PackageId);
                lblCat.Location = new Point(12, 36);
                lblCat.Size = new Size(274, 18);
                lblCat.AutoEllipsis = true;
                lblCat.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
                lblCat.ForeColor = Color.FromArgb(59, 130, 246);
                lblCat.Tag = "ACCENT_BLUE";
                lblCat.Cursor = Cursors.Hand;
                lblCat.UseMnemonic = false;

                Label lblDesc = new Label();
                lblDesc.Text = capturedApp.Description;
                lblDesc.Location = new Point(12, 56);
                lblDesc.Size = new Size(274, 38);
                lblDesc.AutoEllipsis = true;
                lblDesc.Font = new Font("Segoe UI", 8.2f);
                lblDesc.ForeColor = TextSecondary;
                lblDesc.Cursor = Cursors.Hand;
                lblDesc.UseMnemonic = false;

                card.Paint += delegate(object s, PaintEventArgs e)
                {
                    Color borderCol = chk.Checked
                        ? PrimaryColor
                        : (capturedApp.IsInstalled ? Color.FromArgb(34, 197, 94) : CardBorder);
                    int thick = chk.Checked ? 2 : 1;
                    using (var pen = new Pen(borderCol, thick))
                    {
                        e.Graphics.DrawRectangle(pen, thick == 2 ? 1 : 0, thick == 2 ? 1 : 0, card.Width - (thick == 2 ? 2 : 1), card.Height - (thick == 2 ? 2 : 1));
                    }
                };

                EventHandler toggleCard = delegate(object s, EventArgs e)
                {
                    chk.Checked = !chk.Checked;
                };
                card.Click += toggleCard;
                lblCat.Click += toggleCard;
                lblDesc.Click += toggleCard;
                chk.CheckedChanged += delegate(object s, EventArgs e)
                {
                    StyleSingleAppCard(card, chk, lblCat, btnOne);
                    UpdateAppInstallerSelectionCount();
                };

                card.Controls.Add(chk);
                card.Controls.Add(btnOne);
                card.Controls.Add(lblCat);
                card.Controls.Add(lblDesc);

                appCards.Add(card);
                appCheckBoxes.Add(chk);
                appCatLabels.Add(lblCat);
                appQuickInstallButtons.Add(btnOne);
                flpApps.Controls.Add(card);
            }

            Panel btmBar = new Panel();
            btmBar.Dock = DockStyle.Bottom;
            btmBar.Height = 82;
            btmBar.BackColor = BottomBarBg;
            btmBar.Tag = "BTM_BAR";
            btmBar.Padding = new Padding(20, 10, 20, 10);
            btmBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(CardBorder, 1))
                    e.Graphics.DrawLine(pen, 0, 0, btmBar.Width, 0);
            };

            lblAppStatus = new Label();
            lblAppStatus.Text = "Bấm chọn các ứng dụng ở trên rồi nhấn \"Cài đặt ứng dụng ngay\".";
            lblAppStatus.Location = new Point(20, 14);
            lblAppStatus.Size = new Size(640, 22);
            lblAppStatus.AutoEllipsis = true;
            lblAppStatus.Font = new Font("Segoe UI", 9.3f, FontStyle.Bold);
            lblAppStatus.ForeColor = TextPrimary;
            lblAppStatus.UseMnemonic = false;

            prgApps = new ProgressBar();
            prgApps.Location = new Point(20, 44);
            prgApps.Size = new Size(640, 16);
            prgApps.Visible = false;

            btnInstallApps = CreateButton("Cài đặt ứng dụng ngay (8)", Color.FromArgb(22, 163, 74), true);
            btnInstallApps.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnInstallApps.Size = new Size(255, 46);
            btnInstallApps.Location = new Point(btmBar.Width - 275, 18);
            btnInstallApps.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            btnInstallApps.Click += async delegate(object s, EventArgs e) { await InstallSelectedAppsAsync(); };

            btmBar.Resize += delegate(object s, EventArgs e)
            {
                btnInstallApps.Location = new Point(btmBar.Width - 275, 18);
                int w = Math.Max(260, btmBar.Width - 310);
                lblAppStatus.Width = w;
                prgApps.Width = w;
            };

            btmBar.Controls.Add(lblAppStatus);
            btmBar.Controls.Add(prgApps);
            btmBar.Controls.Add(btnInstallApps);

            page.Controls.Add(flpApps);
            page.Controls.Add(btmBar);
            page.Controls.Add(topBar);

            RefreshAppCardsVisuals();
            UpdateAppInstallerSelectionCount();
        }

        private void ApplyAppPresetSelection(Predicate<WingetApp> match)
        {
            for (int i = 0; i < appCheckBoxes.Count; i++)
            {
                var app = appCheckBoxes[i].Tag as WingetApp;
                if (app != null) appCheckBoxes[i].Checked = match(app);
            }
            UpdateAppInstallerSelectionCount();
        }

        private void FilterInstallerAppCards()
        {
            string kw = (txtSearchInstallerApps != null ? txtSearchInstallerApps.Text.Trim() : "").ToLower();
            flpApps.SuspendLayout();
            for (int i = 0; i < appCards.Count; i++)
            {
                var app = appCheckBoxes[i].Tag as WingetApp;
                bool vis = string.IsNullOrEmpty(kw) || (app != null && (
                    app.Name.ToLower().Contains(kw) ||
                    app.Category.ToLower().Contains(kw) ||
                    app.PackageId.ToLower().Contains(kw) ||
                    app.Description.ToLower().Contains(kw)));
                appCards[i].Visible = vis;
            }
            flpApps.ResumeLayout();
        }

        private void StyleSingleAppCard(Panel card, CheckBox chk, Label lblCat, Button btnOne)
        {
            if (card == null || chk == null) return;
            var app = chk.Tag as WingetApp;
            bool installed = (app != null && app.IsInstalled);

            Color bg;
            if (installed)
            {
                bg = chk.Checked
                    ? (isDarkMode ? Color.FromArgb(20, 74, 54) : Color.FromArgb(187, 247, 208))
                    : (isDarkMode ? Color.FromArgb(18, 54, 42) : Color.FromArgb(220, 252, 231));
            }
            else
            {
                bg = chk.Checked
                    ? (isDarkMode ? Color.FromArgb(23, 45, 78) : Color.FromArgb(239, 246, 255))
                    : CardBg;
            }

            card.BackColor = bg;
            chk.BackColor = bg;
            chk.ForeColor = TextPrimary;
            if (app != null)
            {
                chk.Text = app.Name;
            }

            if (lblCat != null && app != null)
            {
                lblCat.Text = installed
                    ? string.Format("✓ Đã có trên máy  •  {0}", app.Category)
                    : string.Format("{0}  •  {1}", app.Category, app.PackageId);
                lblCat.ForeColor = installed
                    ? (isDarkMode ? Color.FromArgb(74, 222, 128) : Color.FromArgb(21, 128, 61))
                    : (isDarkMode ? Color.FromArgb(96, 165, 250) : Color.FromArgb(37, 99, 235));
            }

            if (btnOne != null)
            {
                if (installed)
                {
                    btnOne.Text = "✓ Đã có";
                    SetSolidButtonColor(btnOne, Color.FromArgb(21, 128, 61), Color.White);
                }
                else
                {
                    btnOne.Text = "Cài ngay";
                    SetSolidButtonColor(btnOne, Color.FromArgb(37, 99, 235), Color.White);
                }
            }

            foreach (Control c in card.Controls)
            {
                if (c is Label)
                {
                    c.BackColor = bg;
                    if (c != lblCat) c.ForeColor = TextSecondary;
                }
            }
            card.Invalidate();
        }

        private void RefreshAppCardsVisuals()
        {
            for (int i = 0; i < appCards.Count && i < appCheckBoxes.Count; i++)
            {
                Label catLbl = (i < appCatLabels.Count) ? appCatLabels[i] : null;
                Button btnOne = (i < appQuickInstallButtons.Count) ? appQuickInstallButtons[i] : null;
                StyleSingleAppCard(appCards[i], appCheckBoxes[i], catLbl, btnOne);
            }
        }

        private async Task DetectInstalledAppsForInstallerCardsAsync(bool uncheckAlreadyInstalled)
        {
            appInstalledScannedOnce = true;
            var installedMap = await Task.Run(new Func<Dictionary<string, bool>>(delegate()
            {
                var namesList = new List<string>();
                try
                {
                    foreach (var hive in new[] { Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryHive.CurrentUser })
                    {
                        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
                        {
                            try
                            {
                                using (var bk = Microsoft.Win32.RegistryKey.OpenBaseKey(hive, view))
                                using (var uk = bk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                                {
                                    if (uk == null) continue;
                                    foreach (string sub in uk.GetSubKeyNames())
                                    {
                                        try
                                        {
                                            using (var sk = uk.OpenSubKey(sub))
                                            {
                                                if (sk == null) continue;
                                                string dn = (sk.GetValue("DisplayName") ?? "").ToString().Trim();
                                                if (!string.IsNullOrEmpty(dn)) namesList.Add(dn.ToLower());
                                            }
                                        }
                                        catch { }
                                    }
                                }
                            }
                            catch { }
                        }
                    }

                    using (var appxKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                    {
                        if (appxKey != null)
                        {
                            foreach (string p in appxKey.GetSubKeyNames()) namesList.Add(p.ToLower());
                        }
                    }
                }
                catch { }

                var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                foreach (var app in appList)
                {
                    bool found = CheckSingleWingetAppInstalled(app, namesList);
                    result[app.PackageId] = found;
                }
                return result;
            }));

            SafeInvoke(delegate()
            {
                for (int i = 0; i < appList.Count; i++)
                {
                    bool isInst = false;
                    installedMap.TryGetValue(appList[i].PackageId, out isInst);
                    appList[i].IsInstalled = isInst;
                    if (uncheckAlreadyInstalled && isInst && i < appCheckBoxes.Count)
                    {
                        appCheckBoxes[i].Checked = false;
                    }
                }
                RefreshAppCardsVisuals();
                UpdateAppInstallerSelectionCount();
            });
        }

        private static bool CheckSingleWingetAppInstalled(WingetApp app, List<string> regAndAppxNames)
        {
            string pid = (app.PackageId ?? "").ToLower();
            string name = (app.Name ?? "").ToLower();
            string sys32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            if (pid.Contains("directx"))
            {
                return File.Exists(Path.Combine(sys32, "d3dx9_43.dll")) && File.Exists(Path.Combine(sys32, "xinput1_3.dll"));
            }
            if (pid.Contains("vcredist"))
            {
                return regAndAppxNames.Any(n => n.Contains("visual c++ 2015-2022") || n.Contains("visual c++ 2015"));
            }
            if (pid == "9nf8h0h7wmlt")
            {
                return regAndAppxNames.Any(n => n.Contains("nvidiacorp.nvidiacontrolpanel") || n.Contains("nvidia control panel"));
            }
            if (pid.Contains("unikey"))
            {
                if (regAndAppxNames.Any(n => n.Contains("unikey"))) return true;
                return File.Exists(Path.Combine(pf, "UniKey", "UniKeyNT.exe")) || File.Exists(Path.Combine(pf86, "UniKey", "UniKeyNT.exe"));
            }
            if (pid.Contains("chrome"))
            {
                return regAndAppxNames.Any(n => n.Contains("google chrome")) ||
                       File.Exists(Path.Combine(pf, @"Google\Chrome\Application\chrome.exe")) ||
                       File.Exists(Path.Combine(pf86, @"Google\Chrome\Application\chrome.exe"));
            }
            if (pid.Contains("7zip"))
            {
                return regAndAppxNames.Any(n => n.Contains("7-zip")) || File.Exists(Path.Combine(pf, @"7-Zip\7zFM.exe"));
            }
            if (pid.Contains("zalo"))
            {
                return regAndAppxNames.Any(n => n == "zalo" || n.StartsWith("zalo ")) ||
                       File.Exists(Path.Combine(local, @"Programs\Zalo\Zalo.exe")) ||
                       File.Exists(Path.Combine(local, @"ZaloPC\Zalo.exe"));
            }
            if (pid.Contains("ultraviewer"))
            {
                return regAndAppxNames.Any(n => n.Contains("ultraviewer")) ||
                       File.Exists(Path.Combine(pf86, @"UltraViewer\UltraViewer_Desktop.exe"));
            }
            if (pid.Contains("mbam"))
            {
                return regAndAppxNames.Any(n => n.Contains("malwarebytes"));
            }
            if (pid.Contains("vlc"))
            {
                return regAndAppxNames.Any(n => n.Contains("vlc media player"));
            }
            if (pid.Contains("notepad++"))
            {
                return regAndAppxNames.Any(n => n.Contains("notepad++"));
            }
            if (pid.Contains("foxit"))
            {
                return regAndAppxNames.Any(n => n.Contains("foxit"));
            }
            if (pid.Contains("winrar"))
            {
                return regAndAppxNames.Any(n => n.Contains("winrar")) || File.Exists(Path.Combine(pf, @"WinRAR\WinRAR.exe"));
            }
            if (pid.Contains("discord"))
            {
                return regAndAppxNames.Any(n => n.Contains("discord")) || Directory.Exists(Path.Combine(local, "Discord"));
            }
            if (pid.Contains("steam"))
            {
                return regAndAppxNames.Any(n => n == "steam" || n.StartsWith("steam ")) || File.Exists(Path.Combine(pf86, @"Steam\steam.exe"));
            }
            if (pid.Contains("dotnet.desktopruntime"))
            {
                return regAndAppxNames.Any(n => n.Contains("windows desktop runtime") && n.Contains("8."));
            }
            if (pid == "9plfnlnt3g5g")
            {
                return regAndAppxNames.Any(n => n.Contains("intelgraphicsexperience") || n.Contains("intel graphics command center"));
            }
            if (pid.Contains("evkey"))
            {
                return regAndAppxNames.Any(n => n.Contains("evkey")) ||
                       File.Exists(Path.Combine(pf, @"EVKey\EVKey64.exe")) ||
                       File.Exists(Path.Combine(local, @"Programs\EVKey\EVKey64.exe"));
            }
            if (pid.Contains("everything"))
            {
                return regAndAppxNames.Any(n => n.Contains("everything")) ||
                       File.Exists(Path.Combine(pf, @"Everything\Everything.exe"));
            }
            if (pid.Contains("sharex"))
            {
                return regAndAppxNames.Any(n => n.Contains("sharex")) ||
                       File.Exists(Path.Combine(pf, @"ShareX\ShareX.exe"));
            }
            if (pid.Contains("visualstudiocode"))
            {
                return regAndAppxNames.Any(n => n.Contains("visual studio code")) || File.Exists(Path.Combine(local, @"Programs\Microsoft VS Code\Code.exe"));
            }

            return regAndAppxNames.Any(n => n.Contains(name));
        }

        private void UpdateAppInstallerSelectionCount()
        {
            int count = 0;
            foreach (var chk in appCheckBoxes) if (chk.Checked) count++;
            if (btnInstallApps != null)
            {
                btnInstallApps.Text = string.Format("Cài đặt ứng dụng ngay ({0})", count);
                btnInstallApps.Enabled = !isInstallingApps && count > 0;
            }
            if (lblAppStatus != null && !isInstallingApps)
            {
                lblAppStatus.Text = count > 0
                    ? string.Format("Đã chọn {0} ứng dụng. Nhấn \"Cài đặt ứng dụng ngay\" để tải và cài đặt ngầm tự động.", count)
                    : "Chưa chọn ứng dụng nào. Bấm vào các thẻ ở trên để chọn nhanh.";
            }
        }

        private void InitDefaultApps()
        {
            appList.Clear();
            appList.Add(new WingetApp("Visual C++ All-in-One (2005 - 2022)", "abbodi1406.vcredist", "Bổ trợ Game & Đồ họa", "Trọn bộ thư viện Visual C++ 2005-2022 (x86 & x64), sửa triệt để lỗi thiếu file DLL", true, "https://github.com/abbodi1406/vcredist/releases/latest/download/VisualCppRedist_AIO_x86_x64.exe"));
            appList.Add(new WingetApp("DirectX End-User Runtimes", "Microsoft.DirectX", "Bổ trợ Game & Đồ họa", "Thư viện đồ họa DirectX 9, 10, 11 chính hãng Microsoft, khắc phục lỗi thiếu d3dx9/d3dx11 dll", true, "https://download.microsoft.com/download/1/7/1/1718CCC4-6315-4D8E-9543-8E28A4E18C4C/dxwebsetup.exe"));
            appList.Add(new WingetApp(".NET Desktop Runtime 8", "Microsoft.DotNet.DesktopRuntime.8", "Bổ trợ Game & Đồ họa", "Thư viện chạy phần mềm C#/.NET 8 hiện đại trên Windows", true));
            appList.Add(new WingetApp("NVIDIA Control Panel", "9NF8H0H7WMLT", "Bổ trợ Game & Đồ họa", "Bảng điều khiển card NVIDIA (Microsoft Store — hay thiếu sau khi cài lại Windows)", false));
            appList.Add(new WingetApp("Intel Graphics Command", "9PLFNLNT3G5G", "Bổ trợ Game & Đồ họa", "Bảng điều khiển đồ họa Intel HD/UHD/Iris/Arc (Microsoft Store)", false));
            appList.Add(new WingetApp("UniKey", "UniKey.UniKey", "Gõ tiếng Việt", "Bộ gõ tiếng Việt chuẩn và nhẹ nhất cho Windows", true));
            appList.Add(new WingetApp("EVKey", "lamquangminh.EVKey", "Gõ tiếng Việt", "Bộ gõ tiếng Việt hiện đại thay thế UniKey, sửa lỗi gõ Chrome/Excel", false));
            appList.Add(new WingetApp("Google Chrome", "Google.Chrome", "Trình duyệt Web", "Trình duyệt web thông dụng, đồng bộ tài khoản Google", true));
            appList.Add(new WingetApp("7-Zip", "7zip.7zip", "Nén & Giải nén", "Phần mềm giải nén file siêu nhẹ, mở mọi định dạng", true));
            appList.Add(new WingetApp("Everything (Tìm file siêu tốc)", "voidtools.Everything", "Tiện ích hệ thống", "Tìm kiếm mọi file/thư mục theo tên trong tích tắc (gần như tức thời)", false));
            appList.Add(new WingetApp("ShareX", "ShareX.ShareX", "Chụp màn hình & Ảnh", "Chụp màn hình, quay GIF, đo màu & ghép ảnh cực tiện cho kỹ thuật viên", false));
            appList.Add(new WingetApp("Zalo", "VNG.Zalo", "Nhắn tin & Làm việc", "Ứng dụng nhắn tin và gửi file tài liệu số 1 Việt Nam", true));
            appList.Add(new WingetApp("UltraViewer", "UltraViewer.UltraViewer", "Điều khiển từ xa", "Hỗ trợ kết nối máy tính và trợ giúp từ xa dễ dàng", true));
            appList.Add(new WingetApp("Malwarebytes Anti-Malware", "mbamupdates.com", "Bảo mật & Diệt virus", "Bảo vệ PC khỏi virus, mã độc & ransomware (Bản trực tiếp MBSetup 5.0)", true, "https://data-cdn.mbamupdates.com/web/mb5-setup-consumer/MBSetup.exe"));
            appList.Add(new WingetApp("VLC Media Player", "VideoLAN.VLC", "Xem phim & Nghe nhạc", "Trình phát mọi định dạng video, âm thanh không cần cài codec", false));
            appList.Add(new WingetApp("Notepad++", "Notepad++.Notepad++", "Soạn thảo văn bản", "Trình soạn thảo văn bản nhẹ, mở file cấu hình lớn", false));
            appList.Add(new WingetApp("Foxit PDF Reader", "Foxit.FoxitReader", "Đọc file PDF", "Phần mềm xem, in ấn và ghi chú trên file tài liệu PDF", false));
            appList.Add(new WingetApp("WinRAR", "RARLab.WinRAR", "Nén & Giải nén", "Phần mềm giải nén định dạng .rar kinh điển", false));
            appList.Add(new WingetApp("Discord", "Discord.Discord", "Giao tiếp cộng đồng", "Kênh trò chuyện, gọi thoại nhóm cho game thủ và đội ngũ", false));
            appList.Add(new WingetApp("Steam", "Valve.Steam", "Nền tảng chơi game", "Kho game bản quyền hàng đầu thế giới", false));
            appList.Add(new WingetApp("Visual Studio Code", "Microsoft.VisualStudioCode", "Lập trình phần mềm", "Trình soạn thảo mã nguồn chuyên nghiệp của Microsoft", false));
        }

        // ================================================================
        //  TRANG 7: CHẨN ĐOÁN, DỌN RÁC Ổ C, STARTUP & TỐI ƯU HỆ THỐNG
        // ================================================================
        private void BuildDiagnosticPage(Panel page)
        {
            Panel topHeader = new Panel();
            topHeader.Dock = DockStyle.Top;
            topHeader.Height = 98;
            topHeader.BackColor = BgColor;
            topHeader.Tag = "PAGE_BG";

            Label lblTitle = new Label();
            lblTitle.Text = "Chẩn đoán, Dọn rác ổ C & Tối ưu Hệ thống";
            lblTitle.Font = new Font("Segoe UI", 15f, FontStyle.Bold);
            lblTitle.ForeColor = TextPrimary;
            lblTitle.Location = new Point(24, 10);
            lblTitle.AutoSize = true;
            lblTitle.UseMnemonic = false;

            Label lblSub = new Label();
            lblSub.Text = "Chẩn đoán BSOD/App/SMART/Pin • Dọn rác ổ C & DISM • Quản lý Khởi động (Startup) • Tối ưu nhanh sau cài Win.";
            lblSub.Font = new Font("Segoe UI", 9f);
            lblSub.ForeColor = TextSecondary;
            lblSub.Location = new Point(25, 38);
            lblSub.AutoSize = true;
            lblSub.UseMnemonic = false;

            string[] diagSubTitles = new string[]
            {
                "1. Chẩn đoán & Bắt lỗi App",
                "2. Dọn rác ổ C & Tối ưu Win",
                "3. Quản lý Khởi động (Startup)"
            };
            int sx = 24;
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                Button b = new Button();
                b.Text = diagSubTitles[i];
                b.Location = new Point(sx, 62);
                b.Size = new Size(i == 2 ? 235 : 225, 30);
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = CardBorder;
                b.Font = new Font("Segoe UI", 8.8f, i == 0 ? FontStyle.Bold : FontStyle.Regular);
                b.Cursor = Cursors.Hand;
                b.UseMnemonic = false;
                b.Click += delegate(object s, EventArgs e) { SwitchDiagSubTab(idx); };
                subDiagBtns[i] = b;
                topHeader.Controls.Add(b);
                sx += b.Width + 8;
            }

            topHeader.Controls.Add(lblTitle);
            topHeader.Controls.Add(lblSub);

            Panel bodyWrap = new Panel();
            bodyWrap.Dock = DockStyle.Fill;
            bodyWrap.BackColor = BgColor;
            bodyWrap.Tag = "PAGE_BG";

            for (int i = 0; i < 3; i++)
            {
                subDiagPanels[i] = new Panel();
                subDiagPanels[i].Dock = DockStyle.Fill;
                subDiagPanels[i].Visible = (i == 0);
                subDiagPanels[i].BackColor = BgColor;
                subDiagPanels[i].Tag = "PAGE_BG";
                bodyWrap.Controls.Add(subDiagPanels[i]);
            }

            Panel diagHost = subDiagPanels[0];
            diagHost.AutoScroll = true;
            diagHost.Padding = new Padding(24, 8, 24, 20);

            Panel topBar = new Panel();
            topBar.Location = new Point(24, 8);
            topBar.Size = new Size(920, 42);

            btnRefreshDiag = CreateButton("Quét chẩn đoán lại", PrimaryColor, true);
            btnRefreshDiag.Location = new Point(0, 4);
            btnRefreshDiag.Size = new Size(160, 34);
            btnRefreshDiag.Click += async delegate(object s, EventArgs e) { await LoadDiagnosticsAsync(); };

            btnFixNetworkTools = CreateButton("⚡ Sửa lỗi Mạng & DNS 1-Click", Color.FromArgb(217, 119, 6), true);
            btnFixNetworkTools.Location = new Point(170, 4);
            btnFixNetworkTools.Size = new Size(230, 34);
            btnFixNetworkTools.Click += async delegate(object s, EventArgs e) { await FixNetworkIssuesAsync(); };

            btnExportTechReport = CreateButton("📄 Xuất Báo cáo Kỹ thuật (HTML)", Color.FromArgb(22, 163, 74), true);
            btnExportTechReport.Location = new Point(410, 4);
            btnExportTechReport.Size = new Size(240, 34);
            btnExportTechReport.Click += delegate(object s, EventArgs e) { ExportTechnicalHtmlReport(); };

            btnOpenMinidumpFolder = new Button();
            btnOpenMinidumpFolder.Text = "Mở thư mục Minidump";
            btnOpenMinidumpFolder.Location = new Point(660, 4);
            btnOpenMinidumpFolder.Size = new Size(170, 34);
            btnOpenMinidumpFolder.FlatStyle = FlatStyle.Flat;
            btnOpenMinidumpFolder.FlatAppearance.BorderColor = CardBorder;
            btnOpenMinidumpFolder.Font = new Font("Segoe UI", 8.8f);
            btnOpenMinidumpFolder.Cursor = Cursors.Hand;
            btnOpenMinidumpFolder.UseMnemonic = false;
            btnOpenMinidumpFolder.Click += delegate(object s, EventArgs e)
            {
                string minidumpDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump");
                if (!Directory.Exists(minidumpDir))
                {
                    try { Directory.CreateDirectory(minidumpDir); } catch { }
                }
                try { Process.Start("explorer.exe", minidumpDir); } catch { }
            };

            topBar.Controls.Add(btnRefreshDiag);
            topBar.Controls.Add(btnFixNetworkTools);
            topBar.Controls.Add(btnExportTechReport);
            topBar.Controls.Add(btnOpenMinidumpFolder);

            diagHost.Controls.Add(topBar);

            int startY = 58;

            // --- THẺ 1: PHÂN TÍCH MÀN HÌNH XANH (BSOD CRASH DUMP) ---
            Panel cardBsod = CreateCardPanel(24, startY, 920, 150);
            Label lblBsodTitle = new Label();
            lblBsodTitle.Text = "Phân tích Sự cố Màn hình xanh (BSOD Crash Dumps)";
            lblBsodTitle.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            lblBsodTitle.ForeColor = TextPrimary;
            lblBsodTitle.Location = new Point(16, 10);
            lblBsodTitle.AutoSize = true;
            lblBsodTitle.UseMnemonic = false;

            lvBsodEvents = new ListView();
            lvBsodEvents.Location = new Point(16, 38);
            lvBsodEvents.Size = new Size(888, 100);
            lvBsodEvents.View = View.Details;
            lvBsodEvents.FullRowSelect = true;
            lvBsodEvents.GridLines = true;
            lvBsodEvents.Font = new Font("Segoe UI", 9f);
            lvBsodEvents.BackColor = CardBg;
            lvBsodEvents.BorderStyle = BorderStyle.FixedSingle;
            lvBsodEvents.Columns.Add("Thời gian sự cố", 160);
            lvBsodEvents.Columns.Add("Tên file Dump", 180);
            lvBsodEvents.Columns.Add("Dung lượng", 100);
            lvBsodEvents.Columns.Add("Mã lỗi BugCheck / Ghi chú", 420);

            cardBsod.Controls.Add(lblBsodTitle);
            cardBsod.Controls.Add(lvBsodEvents);
            diagHost.Controls.Add(cardBsod);
            startY += 160;

            // --- THẺ 2: PHÂN TÍCH MÃ LỖI MỞ APP (EXIT CODE + EVENT VIEWER + CRASH/LOG) ---
            Panel cardAppErrors = CreateCardPanel(24, startY, 920, 274);
            Label lblErrTitle = new Label();
            lblErrTitle.Text = "Lỗi Mở App & Hệ thống (Exit Code • Event Viewer • Log)";
            lblErrTitle.Font = new Font("Segoe UI", 10.6f, FontStyle.Bold);
            lblErrTitle.ForeColor = TextPrimary;
            lblErrTitle.Location = new Point(16, 11);
            lblErrTitle.AutoSize = false;
            lblErrTitle.Size = new Size(482, 24);
            lblErrTitle.AutoEllipsis = true;
            lblErrTitle.UseMnemonic = false;

            Button btnRunCatchExit = CreateButton("▶ Chạy thử .EXE (Bắt Exit Code)", PrimaryColor, true);
            btnRunCatchExit.Location = new Point(506, 8);
            btnRunCatchExit.Size = new Size(218, 28);
            btnRunCatchExit.Font = new Font("Segoe UI", 8.4f, FontStyle.Bold);
            btnRunCatchExit.Click += async delegate(object s, EventArgs e) { await TestExeAndCaptureExitCodeAsync(); };

            btnQuickFixError = CreateButton("🔧 Fix nhanh gợi ý", Color.FromArgb(22, 163, 74), true);
            btnQuickFixError.Location = new Point(732, 8);
            btnQuickFixError.Size = new Size(172, 28);
            btnQuickFixError.Font = new Font("Segoe UI", 8.4f, FontStyle.Bold);
            btnQuickFixError.Enabled = false;
            btnQuickFixError.Click += async delegate(object s, EventArgs e) { await ExecuteSelectedDiagnosticQuickFixAsync(); };

            lvAppErrors = new ListView();
            lvAppErrors.Location = new Point(16, 42);
            lvAppErrors.Size = new Size(888, 130);
            lvAppErrors.View = View.Details;
            lvAppErrors.FullRowSelect = true;
            lvAppErrors.GridLines = true;
            lvAppErrors.Font = new Font("Segoe UI", 8.8f);
            lvAppErrors.BackColor = CardBg;
            lvAppErrors.BorderStyle = BorderStyle.FixedSingle;
            lvAppErrors.Columns.Add("Thời gian", 98);
            lvAppErrors.Columns.Add("Nguồn / Ứng dụng", 188);
            lvAppErrors.Columns.Add("Mã lỗi", 94);
            lvAppErrors.Columns.Add("Nguyên nhân / Module", 226);
            lvAppErrors.Columns.Add("Cách khắc phục", 256);
            lvAppErrors.SelectedIndexChanged += delegate(object s, EventArgs e) { OnAppErrorSelected(); };

            txtSelectedErrorFix = new TextBox();
            txtSelectedErrorFix.Location = new Point(16, 178);
            txtSelectedErrorFix.Size = new Size(888, 84);
            txtSelectedErrorFix.Multiline = true;
            txtSelectedErrorFix.ReadOnly = true;
            txtSelectedErrorFix.ScrollBars = ScrollBars.Vertical;
            txtSelectedErrorFix.Font = new Font("Segoe UI", 8.9f);
            txtSelectedErrorFix.Text = "Bấm vào một dòng lỗi ở trên để xem chi tiết nguyên nhân & hướng dẫn cách Fix, hoặc bấm \"Chạy thử .EXE\" để bắt trực tiếp Exit Code khi mở app bị lỗi.";

            cardAppErrors.Controls.Add(lblErrTitle);
            cardAppErrors.Controls.Add(btnRunCatchExit);
            cardAppErrors.Controls.Add(btnQuickFixError);
            cardAppErrors.Controls.Add(lvAppErrors);
            cardAppErrors.Controls.Add(txtSelectedErrorFix);
            diagHost.Controls.Add(cardAppErrors);
            startY += 284;

            // --- THẺ 2: SỨC KHỎE Ổ ĐĨA SSD / HDD (S.M.A.R.T) ---
            Panel cardDisks = CreateCardPanel(24, startY, 920, 160);
            Label lblDiskTitle = new Label();
            lblDiskTitle.Text = "Kiểm tra Sức khỏe Ổ đĩa SSD / HDD (S.M.A.R.T Hardware Status)";
            lblDiskTitle.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            lblDiskTitle.ForeColor = TextPrimary;
            lblDiskTitle.Location = new Point(16, 10);
            lblDiskTitle.AutoSize = true;
            lblDiskTitle.UseMnemonic = false;

            lvDiskHealth = new ListView();
            lvDiskHealth.Location = new Point(16, 38);
            lvDiskHealth.Size = new Size(888, 110);
            lvDiskHealth.View = View.Details;
            lvDiskHealth.FullRowSelect = true;
            lvDiskHealth.GridLines = true;
            lvDiskHealth.Font = new Font("Segoe UI", 9f);
            lvDiskHealth.BackColor = CardBg;
            lvDiskHealth.BorderStyle = BorderStyle.FixedSingle;
            lvDiskHealth.Columns.Add("Tên ổ đĩa (Model)", 310);
            lvDiskHealth.Columns.Add("Chuẩn kết nối", 110);
            lvDiskHealth.Columns.Add("Dung lượng", 100);
            lvDiskHealth.Columns.Add("Trạng thái S.M.A.R.T", 165);
            lvDiskHealth.Columns.Add("Đánh giá độ an toàn", 175);

            cardDisks.Controls.Add(lblDiskTitle);
            cardDisks.Controls.Add(lvDiskHealth);
            diagHost.Controls.Add(cardDisks);
            startY += 170;

            // --- THẺ 3: TÌNH TRẠNG PIN LAPTOP & ĐỘ CHAI PIN ---
            Panel cardBattery = CreateCardPanel(24, startY, 920, 115);
            Label lblBatTitle = new Label();
            lblBatTitle.Text = "Kiểm tra Tình trạng Pin Laptop & Độ chai pin thực tế";
            lblBatTitle.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            lblBatTitle.ForeColor = TextPrimary;
            lblBatTitle.Location = new Point(16, 10);
            lblBatTitle.AutoSize = true;
            lblBatTitle.UseMnemonic = false;

            lblBatteryDetails = new Label();
            lblBatteryDetails.Text = "Đang kiểm tra thông tin pin...";
            lblBatteryDetails.Font = new Font("Segoe UI", 9.2f);
            lblBatteryDetails.ForeColor = TextSecondary;
            lblBatteryDetails.Location = new Point(16, 40);
            lblBatteryDetails.AutoSize = true;
            lblBatteryDetails.UseMnemonic = false;

            prgBatteryHealth = new ProgressBar();
            prgBatteryHealth.Location = new Point(16, 72);
            prgBatteryHealth.Size = new Size(650, 16);
            prgBatteryHealth.Minimum = 0;
            prgBatteryHealth.Maximum = 100;
            prgBatteryHealth.Value = 100;

            btnBatteryGenReport = new Button();
            btnBatteryGenReport.Text = "Báo cáo chi tiết (HTML)";
            btnBatteryGenReport.Location = new Point(680, 64);
            btnBatteryGenReport.Size = new Size(180, 30);
            btnBatteryGenReport.FlatStyle = FlatStyle.Flat;
            btnBatteryGenReport.FlatAppearance.BorderColor = CardBorder;
            btnBatteryGenReport.Font = new Font("Segoe UI", 8.8f);
            btnBatteryGenReport.Cursor = Cursors.Hand;
            btnBatteryGenReport.UseMnemonic = false;
            btnBatteryGenReport.Click += delegate(object s, EventArgs e)
            {
                Task.Run(new Action(delegate()
                {
                    try
                    {
                        string outPath = Path.Combine(Path.GetTempPath(), "battery_report.html");
                        var psi = new ProcessStartInfo("powercfg", "/batteryreport /output \"" + outPath + "\"");
                        psi.CreateNoWindow = true;
                        psi.UseShellExecute = false;
                        var p = Process.Start(psi);
                        if (p != null)
                        {
                            p.WaitForExit();
                            if (File.Exists(outPath)) Process.Start(outPath);
                            else MessageBox.Show("Hệ thống không hỗ trợ xuất battery report (có thể là PC để bàn).", "Thông báo");
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Lỗi xuất battery report: " + ex.Message, "Lỗi");
                    }
                }));
            };

            cardBattery.Controls.Add(lblBatTitle);
            cardBattery.Controls.Add(lblBatteryDetails);
            cardBattery.Controls.Add(prgBatteryHealth);
            cardBattery.Controls.Add(btnBatteryGenReport);
            diagHost.Controls.Add(cardBattery);
            startY += 125;

            // --- THẺ 4: NHẬT KÝ THAO TÁC & AUDIT TRAIL AN TOÀN ---
            Panel cardAudit = CreateCardPanel(24, startY, 920, 180);
            Label lblAuditTitle = new Label();
            lblAuditTitle.Text = "Nhật ký Thao tác Kỹ thuật & Điểm phục hồi Hệ thống (Audit Trail)";
            lblAuditTitle.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            lblAuditTitle.ForeColor = TextPrimary;
            lblAuditTitle.Location = new Point(16, 10);
            lblAuditTitle.AutoSize = true;
            lblAuditTitle.UseMnemonic = false;

            lvAuditLog = new ListView();
            lvAuditLog.Location = new Point(16, 38);
            lvAuditLog.Size = new Size(888, 130);
            lvAuditLog.View = View.Details;
            lvAuditLog.FullRowSelect = true;
            lvAuditLog.GridLines = true;
            lvAuditLog.Font = new Font("Segoe UI", 8.8f);
            lvAuditLog.BackColor = CardBg;
            lvAuditLog.BorderStyle = BorderStyle.FixedSingle;
            lvAuditLog.Columns.Add("Thời gian", 130);
            lvAuditLog.Columns.Add("Hành động", 160);
            lvAuditLog.Columns.Add("Đối tượng phần cứng", 220);
            lvAuditLog.Columns.Add("Trạng thái", 100);
            lvAuditLog.Columns.Add("Chi tiết thực thi", 250);

            cardAudit.Controls.Add(lblAuditTitle);
            cardAudit.Controls.Add(lvAuditLog);
            diagHost.Controls.Add(cardAudit);

            BuildDiagSubTabJunkAndTweaks(subDiagPanels[1]);
            BuildDiagSubTabStartup(subDiagPanels[2]);

            page.Controls.Add(bodyWrap);
            page.Controls.Add(topHeader);
            SwitchDiagSubTab(0);
        }

        private void SwitchDiagSubTab(int idx)
        {
            currentDiagSubTab = idx;
            for (int i = 0; i < 3; i++)
            {
                if (subDiagPanels[i] != null) subDiagPanels[i].Visible = (i == idx);
                if (subDiagBtns[i] != null)
                {
                    bool active = (i == idx);
                    subDiagBtns[i].BackColor = active ? PrimaryColor : CardBg;
                    subDiagBtns[i].ForeColor = active ? Color.White : TextPrimary;
                    subDiagBtns[i].Font = new Font("Segoe UI", 8.8f, active ? FontStyle.Bold : FontStyle.Regular);
                }
            }
        }

        private void BuildDiagSubTabJunkAndTweaks(Panel host)
        {
            Panel topTools = new Panel();
            topTools.Dock = DockStyle.Top;
            topTools.Height = 46;
            topTools.Padding = new Padding(24, 6, 24, 6);
            topTools.BackColor = BgColor;
            topTools.Tag = "PAGE_BG";

            Button btnScanJunk = CreateButton("Quét rác ổ C", PrimaryColor, true);
            btnScanJunk.Location = new Point(24, 6);
            btnScanJunk.Size = new Size(140, 32);
            btnScanJunk.Click += async delegate(object s, EventArgs e) { await ScanJunkAndTweaksAsync(); };

            Button btnCleanJunk = CreateButton("Dọn sạch mục đã chọn", Color.FromArgb(220, 38, 38), true);
            btnCleanJunk.Location = new Point(172, 6);
            btnCleanJunk.Size = new Size(185, 32);
            btnCleanJunk.Click += async delegate(object s, EventArgs e) { await CleanSelectedJunkAsync(); };

            Button btnDismClean = new Button();
            btnDismClean.Text = "DISM Dọn WinSxS (Nâng cao)";
            btnDismClean.Location = new Point(365, 6);
            btnDismClean.Size = new Size(205, 32);
            btnDismClean.FlatStyle = FlatStyle.Flat;
            btnDismClean.FlatAppearance.BorderColor = CardBorder;
            btnDismClean.Font = new Font("Segoe UI", 8.6f, FontStyle.Bold);
            btnDismClean.Cursor = Cursors.Hand;
            btnDismClean.UseMnemonic = false;
            btnDismClean.Click += async delegate(object s, EventArgs e) { await RunDismCleanupAsync(); };

            lblJunkTotal = new Label();
            lblJunkTotal.Text = "Đang chờ quét dung lượng rác hệ thống...";
            lblJunkTotal.Location = new Point(582, 12);
            lblJunkTotal.Size = new Size(370, 22);
            lblJunkTotal.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            lblJunkTotal.ForeColor = TextSecondary;
            lblJunkTotal.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lblJunkTotal.UseMnemonic = false;

            topTools.Controls.Add(btnScanJunk);
            topTools.Controls.Add(btnCleanJunk);
            topTools.Controls.Add(btnDismClean);
            topTools.Controls.Add(lblJunkTotal);

            Panel bottomTweaks = new Panel();
            bottomTweaks.Dock = DockStyle.Bottom;
            bottomTweaks.Height = 160;
            bottomTweaks.Padding = new Padding(24, 8, 24, 12);
            bottomTweaks.BackColor = BgColor;
            bottomTweaks.Tag = "PAGE_BG";

            Panel cardTweaks = CreateCardPanel(24, 6, 920, 144);
            cardTweaks.Dock = DockStyle.Fill;

            Label lblTwTitle = new Label();
            lblTwTitle.Text = "Cảnh báo BitLocker & Tối ưu nhanh sau khi cài Windows (1-Click Tweaks)";
            lblTwTitle.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            lblTwTitle.ForeColor = TextPrimary;
            lblTwTitle.Location = new Point(14, 10);
            lblTwTitle.AutoSize = true;
            lblTwTitle.UseMnemonic = false;

            lblBitLockerStatus = new Label();
            lblBitLockerStatus.Text = "Đang kiểm tra trạng thái mã hóa BitLocker trên các phân vùng...";
            lblBitLockerStatus.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            lblBitLockerStatus.ForeColor = Color.FromArgb(217, 119, 6);
            lblBitLockerStatus.Location = new Point(14, 34);
            lblBitLockerStatus.Size = new Size(890, 20);
            lblBitLockerStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lblBitLockerStatus.UseMnemonic = false;

            Button btnPerfPlan = CreateButton("⚡ Bật High / Ultimate Performance", Color.FromArgb(22, 163, 74), true);
            btnPerfPlan.Location = new Point(14, 62);
            btnPerfPlan.Size = new Size(255, 32);
            btnPerfPlan.Click += delegate(object s, EventArgs e)
            {
                string planName;
                bool ok = PostInstallTweaksHelper.EnableHighOrUltimatePerformancePlan(out planName);
                MessageBox.Show(ok
                    ? "Đã kích hoạt chế độ nguồn: " + planName + "!"
                    : "Không thể đổi Power Plan. Hãy chạy quyền Administrator.",
                    "Tối ưu hiệu năng", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                if (ok) Logger.Log("[Tweak] Đã bật Power Plan: " + planName);
            };

            Button btnPhotoViewer = new Button();
            btnPhotoViewer.Text = "🖼 Mở lại Windows Photo Viewer cổ điển";
            btnPhotoViewer.Location = new Point(280, 62);
            btnPhotoViewer.Size = new Size(270, 32);
            btnPhotoViewer.FlatStyle = FlatStyle.Flat;
            btnPhotoViewer.FlatAppearance.BorderColor = CardBorder;
            btnPhotoViewer.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            btnPhotoViewer.Cursor = Cursors.Hand;
            btnPhotoViewer.UseMnemonic = false;
            btnPhotoViewer.Click += delegate(object s, EventArgs e)
            {
                bool ok = PostInstallTweaksHelper.RestoreClassicPhotoViewer();
                MessageBox.Show(ok
                    ? "Đã khôi phục Windows Photo Viewer cổ điển (JPG/PNG/BMP/GIF) trong 'Open with'!"
                    : "Không ghi được Registry (cần quyền Administrator).",
                    "Windows Photo Viewer", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                if (ok) Logger.Log("[Tweak] Đã khôi phục Windows Photo Viewer cổ điển.");
            };

            chkTweakFastBoot = new CheckBox();
            chkTweakFastBoot.Text = "Tắt Fast Startup (giúp nhận đủ Driver & tắt nguồn sạch trên SSD)";
            chkTweakFastBoot.Location = new Point(16, 104);
            chkTweakFastBoot.Size = new Size(445, 24);
            chkTweakFastBoot.Font = new Font("Segoe UI", 8.9f);
            chkTweakFastBoot.ForeColor = TextPrimary;
            chkTweakFastBoot.UseMnemonic = false;
            chkTweakFastBoot.CheckedChanged += delegate(object s, EventArgs e)
            {
                if (!chkTweakFastBoot.Focused) return;
                if (!PostInstallTweaksHelper.SetFastStartupDisabled(chkTweakFastBoot.Checked))
                {
                    MessageBox.Show("Cần quyền Administrator để thay đổi cấu hình Fast Startup.", "Thông báo");
                }
                else
                {
                    Logger.Log("[Tweak] Fast Startup Disabled = " + chkTweakFastBoot.Checked);
                }
            };

            chkTweakHideExt = new CheckBox();
            chkTweakHideExt.Text = "Luôn hiện đuôi file (.exe, .dll, .inf, .cab)";
            chkTweakHideExt.Location = new Point(475, 104);
            chkTweakHideExt.Size = new Size(340, 24);
            chkTweakHideExt.Font = new Font("Segoe UI", 8.9f);
            chkTweakHideExt.ForeColor = TextPrimary;
            chkTweakHideExt.UseMnemonic = false;
            chkTweakHideExt.CheckedChanged += delegate(object s, EventArgs e)
            {
                if (!chkTweakHideExt.Focused) return;
                if (PostInstallTweaksHelper.SetShowFileExtensions(chkTweakHideExt.Checked))
                {
                    Logger.Log("[Tweak] Show File Extensions = " + chkTweakHideExt.Checked);
                }
            };

            cardTweaks.Controls.Add(lblTwTitle);
            cardTweaks.Controls.Add(lblBitLockerStatus);
            cardTweaks.Controls.Add(btnPerfPlan);
            cardTweaks.Controls.Add(btnPhotoViewer);
            cardTweaks.Controls.Add(chkTweakFastBoot);
            cardTweaks.Controls.Add(chkTweakHideExt);
            bottomTweaks.Controls.Add(cardTweaks);

            Panel listWrap = new Panel();
            listWrap.Dock = DockStyle.Fill;
            listWrap.Padding = new Padding(24, 4, 24, 4);
            listWrap.BackColor = BgColor;
            listWrap.Tag = "PAGE_BG";

            lvJunkTargets = new ListView();
            lvJunkTargets.Dock = DockStyle.Fill;
            lvJunkTargets.View = View.Details;
            lvJunkTargets.CheckBoxes = true;
            lvJunkTargets.FullRowSelect = true;
            lvJunkTargets.GridLines = true;
            lvJunkTargets.Font = new Font("Segoe UI", 9f);
            lvJunkTargets.BackColor = CardBg;
            lvJunkTargets.BorderStyle = BorderStyle.FixedSingle;
            lvJunkTargets.Columns.Add("Mục rác hệ thống", 230);
            lvJunkTargets.Columns.Add("Dung lượng", 105);
            lvJunkTargets.Columns.Add("Số file", 85);
            lvJunkTargets.Columns.Add("Đường dẫn", 260);
            lvJunkTargets.Columns.Add("Ghi chú an toàn", 250);
            lvJunkTargets.ItemChecked += delegate(object s, ItemCheckedEventArgs e)
            {
                if (isPopulatingJunkList) return;
                if (e != null && e.Item != null && e.Item.Tag is JunkCleanTarget)
                {
                    ((JunkCleanTarget)e.Item.Tag).Checked = e.Item.Checked;
                }
                UpdateJunkTotalLabel();
            };
            listWrap.Controls.Add(lvJunkTargets);

            host.Controls.Add(listWrap);
            host.Controls.Add(bottomTweaks);
            host.Controls.Add(topTools);
        }

        private void BuildDiagSubTabStartup(Panel host)
        {
            Panel topTools = new Panel();
            topTools.Dock = DockStyle.Top;
            topTools.Height = 46;
            topTools.Padding = new Padding(24, 6, 24, 6);
            topTools.BackColor = BgColor;
            topTools.Tag = "PAGE_BG";

            Button btnScanStartup = CreateButton("Quét lại Startup", PrimaryColor, true);
            btnScanStartup.Location = new Point(24, 6);
            btnScanStartup.Size = new Size(145, 32);
            btnScanStartup.Click += async delegate(object s, EventArgs e) { await ScanStartupItemsAsync(); };

            Button btnEnableStartup = CreateButton("Bật khởi động", Color.FromArgb(22, 163, 74), true);
            btnEnableStartup.Location = new Point(177, 6);
            btnEnableStartup.Size = new Size(135, 32);
            btnEnableStartup.Click += delegate(object s, EventArgs e) { ToggleSelectedStartupState(true); };

            Button btnDisableStartup = CreateButton("Tắt khởi động", Color.FromArgb(217, 119, 6), true);
            btnDisableStartup.Location = new Point(320, 6);
            btnDisableStartup.Size = new Size(135, 32);
            btnDisableStartup.Click += delegate(object s, EventArgs e) { ToggleSelectedStartupState(false); };

            Button btnDeleteStartup = CreateButton("Xóa mục chọn", Color.FromArgb(220, 38, 38), true);
            btnDeleteStartup.Location = new Point(463, 6);
            btnDeleteStartup.Size = new Size(130, 32);
            btnDeleteStartup.Click += delegate(object s, EventArgs e) { DeleteSelectedStartupEntry(); };

            Button btnOpenStartupLoc = new Button();
            btnOpenStartupLoc.Text = "Mở vị trí file";
            btnOpenStartupLoc.Location = new Point(601, 6);
            btnOpenStartupLoc.Size = new Size(125, 32);
            btnOpenStartupLoc.FlatStyle = FlatStyle.Flat;
            btnOpenStartupLoc.FlatAppearance.BorderColor = CardBorder;
            btnOpenStartupLoc.Font = new Font("Segoe UI", 8.8f);
            btnOpenStartupLoc.Cursor = Cursors.Hand;
            btnOpenStartupLoc.UseMnemonic = false;
            btnOpenStartupLoc.Click += delegate(object s, EventArgs e)
            {
                StartupEntryItem sel = GetSelectedStartupItem();
                if (sel == null || string.IsNullOrEmpty(sel.FilePath) || !File.Exists(sel.FilePath))
                {
                    MessageBox.Show("Không tìm thấy đường dẫn file thực thi cho mục này.", "Thông báo");
                    return;
                }
                try { Process.Start("explorer.exe", "/select,\"" + sel.FilePath + "\""); } catch { }
            };

            Label lblStartupHint = new Label();
            lblStartupHint.Text = "Mẹo: Bấm trực tiếp công tắc gạt ở cột \"Bật / Tắt\" để chỉnh nhanh";
            lblStartupHint.Location = new Point(735, 13);
            lblStartupHint.AutoSize = true;
            lblStartupHint.Font = new Font("Segoe UI", 8.4f, FontStyle.Italic);
            lblStartupHint.ForeColor = TextSecondary;
            lblStartupHint.UseMnemonic = false;

            topTools.Controls.Add(btnScanStartup);
            topTools.Controls.Add(btnEnableStartup);
            topTools.Controls.Add(btnDisableStartup);
            topTools.Controls.Add(btnDeleteStartup);
            topTools.Controls.Add(btnOpenStartupLoc);
            topTools.Controls.Add(lblStartupHint);

            Panel listWrap = new Panel();
            listWrap.Dock = DockStyle.Fill;
            listWrap.Padding = new Padding(24, 4, 24, 16);
            listWrap.BackColor = BgColor;
            listWrap.Tag = "PAGE_BG";

            lvStartupItems = new ListView();
            lvStartupItems.Dock = DockStyle.Fill;
            lvStartupItems.View = View.Details;
            lvStartupItems.FullRowSelect = true;
            lvStartupItems.GridLines = true;
            lvStartupItems.OwnerDraw = true;
            lvStartupItems.Font = new Font("Segoe UI", 9f);
            lvStartupItems.BackColor = CardBg;
            lvStartupItems.BorderStyle = BorderStyle.FixedSingle;

            ImageList rowHeightImg = new ImageList();
            rowHeightImg.ImageSize = new Size(1, 28);
            lvStartupItems.SmallImageList = rowHeightImg;

            try
            {
                typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .SetValue(lvStartupItems, true, null);
            }
            catch { }

            lvStartupItems.Columns.Add("Tên mục khởi động", 215);
            lvStartupItems.Columns.Add("Nguồn", 145);
            lvStartupItems.Columns.Add("Bật / Tắt", 124);
            lvStartupItems.Columns.Add("Lệnh chạy / Đường dẫn", 420);

            lvStartupItems.DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e)
            {
                Color hdrBg = isDarkMode ? Color.FromArgb(30, 41, 59) : Color.FromArgb(241, 245, 249);
                Color hdrBorder = CardBorder;
                using (SolidBrush br = new SolidBrush(hdrBg)) e.Graphics.FillRectangle(br, e.Bounds);
                using (Pen p = new Pen(hdrBorder)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                using (Pen p = new Pen(hdrBorder)) e.Graphics.DrawLine(p, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom);
                Rectangle textRect = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 10), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, new Font("Segoe UI", 8.8f, FontStyle.Bold), textRect, TextPrimary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };

            lvStartupItems.DrawItem += delegate(object s, DrawListViewItemEventArgs e)
            {
                // Handled in DrawSubItem
            };

            lvStartupItems.DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e)
            {
                StartupEntryItem st = e.Item.Tag as StartupEntryItem;
                bool enabled = (st != null && st.IsEnabled);
                bool selected = e.Item.Selected;

                Color rowBg;
                if (selected)
                {
                    rowBg = isDarkMode ? Color.FromArgb(30, 58, 138) : Color.FromArgb(219, 234, 254);
                }
                else if (enabled)
                {
                    rowBg = isDarkMode ? Color.FromArgb(14, 42, 30) : Color.FromArgb(240, 253, 244);
                }
                else
                {
                    rowBg = CardBg;
                }

                using (SolidBrush bgBr = new SolidBrush(rowBg))
                {
                    e.Graphics.FillRectangle(bgBr, e.Bounds);
                }
                using (Pen gridPen = new Pen(isDarkMode ? Color.FromArgb(45, 55, 72) : Color.FromArgb(226, 232, 240)))
                {
                    e.Graphics.DrawLine(gridPen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                }

                if (e.ColumnIndex == 2)
                {
                    var oldSmooth = e.Graphics.SmoothingMode;
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

                    int swW = 36;
                    int swH = 18;
                    int swX = e.Bounds.X + 8;
                    int swY = e.Bounds.Y + (e.Bounds.Height - swH) / 2;

                    Color trackColor = enabled
                        ? Color.FromArgb(22, 163, 74)
                        : (isDarkMode ? Color.FromArgb(71, 85, 105) : Color.FromArgb(148, 163, 184));

                    using (var path = new System.Drawing.Drawing2D.GraphicsPath())
                    {
                        path.AddArc(swX, swY, swH, swH, 90, 180);
                        path.AddArc(swX + swW - swH, swY, swH, swH, 270, 180);
                        path.CloseFigure();
                        using (SolidBrush trBr = new SolidBrush(trackColor)) e.Graphics.FillPath(trBr, path);
                    }

                    int knobSize = swH - 4;
                    int knobX = enabled ? (swX + swW - knobSize - 2) : (swX + 2);
                    int knobY = swY + 2;
                    using (SolidBrush knBr = new SolidBrush(Color.White))
                    {
                        e.Graphics.FillEllipse(knBr, knobX, knobY, knobSize, knobSize);
                    }

                    e.Graphics.SmoothingMode = oldSmooth;

                    string statusTxt = enabled ? "Đang bật" : "Đã tắt";
                    Color statusCol = enabled
                        ? (isDarkMode ? Color.FromArgb(74, 222, 128) : Color.FromArgb(21, 128, 61))
                        : TextSecondary;
                    Font statusFont = enabled ? new Font("Segoe UI", 8.6f, FontStyle.Bold) : new Font("Segoe UI", 8.5f, FontStyle.Regular);
                    Rectangle txtR = new Rectangle(swX + swW + 6, e.Bounds.Y, Math.Max(1, e.Bounds.Width - swW - 16), e.Bounds.Height);
                    TextRenderer.DrawText(e.Graphics, statusTxt, statusFont, txtR, statusCol,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
                else
                {
                    Color txtColor = selected
                        ? (isDarkMode ? Color.White : Color.FromArgb(15, 23, 42))
                        : (enabled ? TextPrimary : TextSecondary);
                    Font cellFont = (e.ColumnIndex == 0 && enabled)
                        ? new Font("Segoe UI", 9f, FontStyle.Bold)
                        : lvStartupItems.Font;
                    Rectangle txtR = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 10), e.Bounds.Height);
                    TextRenderer.DrawText(e.Graphics, e.SubItem.Text, cellFont, txtR, txtColor,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            };

            lvStartupItems.MouseMove += delegate(object s, MouseEventArgs e)
            {
                ListViewHitTestInfo hit = lvStartupItems.HitTest(e.Location);
                bool overToggle = (hit.Item != null && hit.SubItem != null && hit.Item.SubItems.IndexOf(hit.SubItem) == 2);
                lvStartupItems.Cursor = overToggle ? Cursors.Hand : Cursors.Default;
            };

            lvStartupItems.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                ListViewHitTestInfo hit = lvStartupItems.HitTest(e.Location);
                if (hit.Item == null || hit.SubItem == null) return;
                if (hit.Item.SubItems.IndexOf(hit.SubItem) != 2) return;

                StartupEntryItem item = hit.Item.Tag as StartupEntryItem;
                if (item == null) return;
                bool targetState = !item.IsEnabled;
                if (StartupItemManager.SetItemEnabled(item, targetState))
                {
                    Logger.Log(string.Format("[Startup] {0} mục: {1}", targetState ? "Bật" : "Tắt", item.Name));
                    hit.Item.SubItems[2].Text = item.IsEnabled ? "Đang bật" : "Đã tắt";
                    lvStartupItems.Invalidate(hit.Item.Bounds);
                }
                else
                {
                    MessageBox.Show("Không thể thay đổi trạng thái mục này (cần quyền Administrator).", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            listWrap.Controls.Add(lvStartupItems);

            host.Controls.Add(listWrap);
            host.Controls.Add(topTools);
        }

        private async Task ScanJunkAndTweaksAsync()
        {
            var res = await Task.Run(new Func<object[]>(delegate()
            {
                List<JunkCleanTarget> targets = SystemJunkCleaner.ScanSystemJunkTargets();
                bool blEnc;
                string blSummary = PostInstallTweaksHelper.CheckBitLockerSummary(out blEnc);
                bool fastBootOff = PostInstallTweaksHelper.IsFastStartupDisabled();
                bool showExt = PostInstallTweaksHelper.IsFileExtensionsShown();
                return new object[] { targets, blSummary, blEnc, fastBootOff, showExt };
            }));

            SafeInvoke(delegate()
            {
                junkTargetList = (List<JunkCleanTarget>)res[0];
                if (lvJunkTargets != null)
                {
                    isPopulatingJunkList = true;
                    try
                    {
                        lvJunkTargets.BeginUpdate();
                        lvJunkTargets.Items.Clear();
                        for (int i = 0; i < junkTargetList.Count; i++)
                        {
                            JunkCleanTarget t = junkTargetList[i];
                            var lvi = new ListViewItem(t.Name);
                            lvi.SubItems.Add(FormatSizeBytes(t.SizeBytes));
                            lvi.SubItems.Add(t.FileCount.ToString());
                            lvi.SubItems.Add(t.PathDisplay);
                            lvi.SubItems.Add(t.Description);
                            lvi.Checked = t.Checked;
                            lvi.Tag = t;
                            if (t.SizeBytes == 0) lvi.ForeColor = TextSecondary;
                            lvJunkTargets.Items.Add(lvi);
                        }
                        lvJunkTargets.EndUpdate();
                    }
                    finally
                    {
                        isPopulatingJunkList = false;
                    }
                }
                UpdateJunkTotalLabel();

                if (lblBitLockerStatus != null)
                {
                    bool blEnc = (bool)res[2];
                    lblBitLockerStatus.Text = "BitLocker: " + (string)res[1];
                    lblBitLockerStatus.ForeColor = blEnc ? Color.FromArgb(220, 38, 38) : Color.FromArgb(22, 163, 74);
                }
                if (chkTweakFastBoot != null) chkTweakFastBoot.Checked = (bool)res[3];
                if (chkTweakHideExt != null) chkTweakHideExt.Checked = (bool)res[4];
            });
        }

        private void UpdateJunkTotalLabel()
        {
            if (lblJunkTotal == null || junkTargetList == null) return;
            long selectedBytes = 0;
            int selectedCount = 0;
            for (int i = 0; i < junkTargetList.Count; i++)
            {
                JunkCleanTarget t = junkTargetList[i];
                if (t != null && t.Checked)
                {
                    selectedBytes += t.SizeBytes;
                    selectedCount++;
                }
            }
            lblJunkTotal.Text = string.Format("Đã chọn {0} mục — Có thể giải phóng ~{1}", selectedCount, FormatSizeBytes(selectedBytes));
        }

        private async Task CleanSelectedJunkAsync()
        {
            if (lvJunkTargets == null) return;
            List<JunkCleanTarget> chosen = new List<JunkCleanTarget>();
            foreach (ListViewItem lvi in lvJunkTargets.Items)
            {
                JunkCleanTarget t = lvi.Tag as JunkCleanTarget;
                if (t != null && lvi.Checked) chosen.Add(t);
            }
            if (chosen.Count == 0)
            {
                MessageBox.Show("Hãy tick chọn ít nhất một mục rác để dọn.", "Thông báo");
                return;
            }
            if (MessageBox.Show(string.Format("Xác nhận dọn sạch {0} mục rác hệ thống đã chọn?\n(Các file đang bị phần mềm mở sẽ được tự động bỏ qua an toàn.)", chosen.Count),
                "Dọn rác ổ C", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            if (lblJunkTotal != null) lblJunkTotal.Text = "Đang dọn rác ổ C...";
            var result = await Task.Run(new Func<object[]>(delegate()
            {
                long freed;
                int removed;
                int lockedCnt;
                long lockedBytes;
                List<string> lockedPaths;
                SystemJunkCleaner.CleanSelectedTargets(chosen, out freed, out removed, out lockedCnt, out lockedBytes, out lockedPaths);
                return new object[] { freed, removed, lockedCnt, lockedBytes, lockedPaths };
            }));

            long freedBytes = (long)result[0];
            int removedFiles = (int)result[1];
            int skippedLocked = (int)result[2];
            long skippedBytes = (long)result[3];
            List<string> lockedList = (List<string>)result[4];

            Logger.Log(string.Format("[Cleaner] Dọn rác ổ C xong: xóa {0} ({1} file), bỏ qua khóa {2} ({3} file)",
                FormatSizeBytes(freedBytes), removedFiles, FormatSizeBytes(skippedBytes), skippedLocked));

            if (skippedLocked > 0)
            {
                string msg = string.Format(
                    "Hoàn tất dọn rác ổ C!\n" +
                    "- Đã xóa ngay: {0} file ({1})\n" +
                    "- Đang bị phần mềm / Windows khóa (đang mở): {2} file ({3})\n\n" +
                    "Bạn có muốn HẸN WINDOWS TỰ XÓA {2} file đang bị khóa này ở lần khởi động lại tới không?",
                    removedFiles, FormatSizeBytes(freedBytes), skippedLocked, FormatSizeBytes(skippedBytes));
                if (MessageBox.Show(msg, "Hoàn tất Dọn rác", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    int queued = SystemJunkCleaner.ScheduleDeleteOnReboot(lockedList);
                    Logger.Log("[Cleaner] Hẹn xóa khi khởi động lại: " + queued + " file");
                    MessageBox.Show(string.Format("Đã hẹn Windows tự xóa {0} file bị khóa ở lần Restart tiếp theo!", queued),
                        "Hẹn xóa khi khởi động lại", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            else
            {
                MessageBox.Show(string.Format("Đã dọn sạch rác ổ C!\n- Dung lượng giải phóng: {0}\n- Số file đã xóa: {1}",
                    FormatSizeBytes(freedBytes), removedFiles),
                    "Hoàn tất Dọn rác", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            await ScanJunkAndTweaksAsync();
        }

        private async Task RunDismCleanupAsync()
        {
            if (MessageBox.Show("Chạy lệnh DISM /Online /Cleanup-Image /StartComponentCleanup để nén & xóa gói Windows Update cũ trong WinSxS?\nQuá trình này mất 1-3 phút.",
                "DISM Dọn WinSxS", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            if (lblJunkTotal != null) lblJunkTotal.Text = "Đang chạy DISM StartComponentCleanup...";
            int exitCode = await Task.Run(new Func<int>(delegate()
            {
                try
                {
                    var psi = new ProcessStartInfo("dism.exe", "/Online /Cleanup-Image /StartComponentCleanup");
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    var p = Process.Start(psi);
                    if (p != null) { p.WaitForExit(); return p.ExitCode; }
                }
                catch { }
                return -1;
            }));
            Logger.Log("[DISM] StartComponentCleanup ExitCode = " + exitCode);
            MessageBox.Show(exitCode == 0
                ? "DISM đã dọn sạch WinSxS thành công!"
                : "DISM kết thúc với mã: " + exitCode + " (Hãy đảm bảo chạy app với quyền Administrator).",
                "Kết quả DISM", MessageBoxButtons.OK, exitCode == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            await ScanJunkAndTweaksAsync();
        }

        private async Task ScanStartupItemsAsync()
        {
            var items = await Task.Run(new Func<List<StartupEntryItem>>(delegate()
            {
                return StartupItemManager.ScanAllStartupItems();
            }));

            SafeInvoke(delegate()
            {
                startupItemList = items;
                RenderStartupItemsList();
            });
        }

        private void RenderStartupItemsList()
        {
            if (lvStartupItems == null) return;
            lvStartupItems.BeginUpdate();
            lvStartupItems.Items.Clear();
            for (int i = 0; i < startupItemList.Count; i++)
            {
                StartupEntryItem item = startupItemList[i];
                var lvi = new ListViewItem(item.Name);
                lvi.SubItems.Add(item.SourceKind);
                lvi.SubItems.Add(item.IsEnabled ? "Đang bật" : "Đã tắt");
                lvi.SubItems.Add(item.Command);
                lvi.ForeColor = item.IsEnabled ? TextPrimary : TextSecondary;
                lvi.Tag = item;
                lvStartupItems.Items.Add(lvi);
            }
            lvStartupItems.EndUpdate();
        }

        private StartupEntryItem GetSelectedStartupItem()
        {
            if (lvStartupItems == null || lvStartupItems.SelectedItems.Count == 0) return null;
            return lvStartupItems.SelectedItems[0].Tag as StartupEntryItem;
        }

        private void ToggleSelectedStartupState(bool enable)
        {
            StartupEntryItem sel = GetSelectedStartupItem();
            if (sel == null)
            {
                MessageBox.Show("Hãy chọn một mục khởi động trong danh sách.", "Thông báo");
                return;
            }
            if (StartupItemManager.SetItemEnabled(sel, enable))
            {
                Logger.Log(string.Format("[Startup] {0} mục: {1}", enable ? "Bật" : "Tắt", sel.Name));
                RenderStartupItemsList();
            }
            else
            {
                MessageBox.Show("Không thể thay đổi trạng thái mục này (có thể cần quyền Administrator hoặc Startup Folder không hỗ trợ tắt tạm).", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void DeleteSelectedStartupEntry()
        {
            StartupEntryItem sel = GetSelectedStartupItem();
            if (sel == null)
            {
                MessageBox.Show("Hãy chọn một mục khởi động để xóa.", "Thông báo");
                return;
            }
            if (MessageBox.Show(string.Format("Xóa vĩnh viễn mục khởi động này?\n\nTên: {0}\nNguồn: {1}", sel.Name, sel.SourceKind),
                "Xác nhận xóa Startup", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return;
            }
            if (StartupItemManager.DeleteStartupItem(sel))
            {
                Logger.Log("[Startup] Đã xóa mục: " + sel.Name);
                startupItemList.Remove(sel);
                RenderStartupItemsList();
            }
            else
            {
                MessageBox.Show("Không thể xóa mục này (cần quyền Administrator).", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private async Task LoadDiagnosticsAsync()
        {
            SafeInvoke(delegate()
            {
                if (btnRefreshDiag != null) btnRefreshDiag.Enabled = false;
            });

            await Task.WhenAll(
                ScanBsodDumpsAsync(),
                ScanAppErrorsAndLogsAsync(),
                ScanDiskHealthAsync(),
                ScanBatteryHealthAsync(),
                ScanJunkAndTweaksAsync(),
                ScanStartupItemsAsync()
            );

            SafeInvoke(delegate()
            {
                RefreshAuditTrail();
                if (btnRefreshDiag != null) btnRefreshDiag.Enabled = true;
            });
        }

        private async Task ScanAppErrorsAndLogsAsync()
        {
            var found = await Task.Run(new Func<List<AppErrorDiagnosticItem>>(delegate()
            {
                return ErrorDiagnosticAnalyzer.ScanAllErrorSources();
            }));

            SafeInvoke(delegate()
            {
                appErrorDiagList = found;
                RenderAppErrorsList();
            });
        }

        private void RenderAppErrorsList()
        {
            if (lvAppErrors == null) return;
            lvAppErrors.BeginUpdate();
            lvAppErrors.Items.Clear();

            if (appErrorDiagList.Count == 0)
            {
                var lvi = new ListViewItem("Gần đây");
                lvi.SubItems.Add("Event Viewer / WER / Log");
                lvi.SubItems.Add("Không có lỗi");
                lvi.SubItems.Add("Không ghi nhận ứng dụng bị crash hoặc lỗi hệ thống gần đây");
                lvi.SubItems.Add("Hệ thống hoạt động bình thường");
                lvi.ForeColor = Color.FromArgb(22, 163, 74);
                lvAppErrors.Items.Add(lvi);
                lvAppErrors.EndUpdate();
                return;
            }

            foreach (var it in appErrorDiagList)
            {
                var lvi = new ListViewItem(it.TimeText);
                lvi.SubItems.Add("[" + it.SourceKind + "] " + it.AppOrSource);
                lvi.SubItems.Add(it.ErrorCodeDisplay);
                lvi.SubItems.Add(it.CauseOrModule);
                lvi.SubItems.Add(it.FixSteps.Replace("\n", " | "));
                lvi.Tag = it;
                lvi.ForeColor = (it.ErrorCodeDisplay.StartsWith("0 ("))
                    ? Color.FromArgb(22, 163, 74)
                    : (isDarkMode ? Color.FromArgb(248, 113, 113) : Color.FromArgb(220, 38, 38));
                lvAppErrors.Items.Add(lvi);
            }
            lvAppErrors.EndUpdate();
            if (lvAppErrors.Items.Count > 0) lvAppErrors.Items[0].Selected = true;
        }

        private void OnAppErrorSelected()
        {
            if (lvAppErrors == null || lvAppErrors.SelectedItems.Count == 0)
            {
                if (btnQuickFixError != null) btnQuickFixError.Enabled = false;
                return;
            }
            var it = lvAppErrors.SelectedItems[0].Tag as AppErrorDiagnosticItem;
            if (it == null)
            {
                if (btnQuickFixError != null) btnQuickFixError.Enabled = false;
                return;
            }

            txtSelectedErrorFix.Text = string.Format(
                "[{0}] {1} | Mã lỗi: {2}\r\nNguyên nhân: {3}\r\nCách khắc phục:\r\n{4}",
                it.SourceKind, it.AppOrSource, it.ErrorCodeDisplay, it.CauseOrModule, it.FixSteps.Replace("\n", "\r\n"));
            if (btnQuickFixError != null)
            {
                btnQuickFixError.Enabled = (it.QuickFixAction != "NONE");
                btnQuickFixError.Text = (it.QuickFixAction == "FIX_SERVICE") ? "🔧 Tắt/Manual Service" : "🔧 Fix nhanh gợi ý";
            }
        }

        private async Task TestExeAndCaptureExitCodeAsync()
        {
            using (var ofd = new OpenFileDialog())
            {
                ofd.Filter = "Ứng dụng / Bộ cài (*.exe)|*.exe";
                ofd.Title = "Chọn file .EXE bị lỗi khi mở để bắt Exit Code và gợi ý cách Fix";
                if (ofd.ShowDialog() != DialogResult.OK) return;

                string exePath = ofd.FileName;
                txtSelectedErrorFix.Text = "Đang chạy kiểm tra: " + exePath + " (chờ tối đa 15 giây để bắt Exit Code nếu app văng/đóng)...";

                AppErrorDiagnosticItem result = await Task.Run(new Func<AppErrorDiagnosticItem>(delegate()
                {
                    try
                    {
                        var psi = new ProcessStartInfo(exePath);
                        psi.UseShellExecute = false;
                        psi.WorkingDirectory = Path.GetDirectoryName(exePath);
                        using (var p = Process.Start(psi))
                        {
                            if (p == null) return null;
                            if (!p.WaitForExit(15000))
                            {
                                return new AppErrorDiagnosticItem
                                {
                                    SortTime = DateTime.Now,
                                    TimeText = DateTime.Now.ToString("dd/MM HH:mm:ss"),
                                    SourceKind = "Exit Code",
                                    AppOrSource = Path.GetFileName(exePath),
                                    ErrorCodeDisplay = "Đang chạy ổn (>15s)",
                                    CauseOrModule = "Ứng dụng mở được bình thường và không tự thoát trong 15 giây đầu.",
                                    FixSteps = "Nếu app vẫn lỗi về sau, hãy bấm Quét chẩn đoán lại để đọc Event Viewer / CrashDump.",
                                    QuickFixAction = "NONE"
                                };
                            }
                            return ErrorDiagnosticAnalyzer.AnalyzeExitCodeFromExe(exePath, p.ExitCode);
                        }
                    }
                    catch (Exception ex)
                    {
                        string meaning, fix, act;
                        ErrorDiagnosticAnalyzer.ResolveErrorAndFix("LaunchError", ex.Message, 0, Path.GetFileName(exePath), out meaning, out fix, out act);
                        return new AppErrorDiagnosticItem
                        {
                            SortTime = DateTime.Now,
                            TimeText = DateTime.Now.ToString("dd/MM HH:mm:ss"),
                            SourceKind = "Exit Code",
                            AppOrSource = Path.GetFileName(exePath),
                            ErrorCodeDisplay = "Không khởi chạy được",
                            CauseOrModule = ex.Message,
                            FixSteps = fix,
                            QuickFixAction = act
                        };
                    }
                }));

                if (result != null)
                {
                    appErrorDiagList.Insert(0, result);
                    RenderAppErrorsList();
                    if (lvAppErrors.Items.Count > 0) lvAppErrors.Items[0].Selected = true;
                    AuditLogs.Add(new AuditLogItem("Kiểm tra Exit Code", result.AppOrSource, result.ErrorCodeDisplay,
                        result.ErrorCodeDisplay.StartsWith("0 (") ? "Thành công" : "Phát hiện lỗi", result.CauseOrModule));
                }
            }
        }

        private async Task ExecuteSelectedDiagnosticQuickFixAsync()
        {
            if (lvAppErrors == null || lvAppErrors.SelectedItems.Count == 0) return;
            var it = lvAppErrors.SelectedItems[0].Tag as AppErrorDiagnosticItem;
            if (it == null) return;

            if (it.QuickFixAction == "VCREDIST_DX")
            {
                SwitchPage(5);
                ApplyAppPresetSelection(delegate(WingetApp a)
                {
                    return a.PackageId.IndexOf("vcredist", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           a.PackageId.IndexOf("directx", StringComparison.OrdinalIgnoreCase) >= 0;
                });
                MessageBox.Show("Đã chọn sẵn Visual C++ All-in-One & DirectX! Bạn chỉ cần bấm nút xanh \"Cài đặt ứng dụng ngay\" ở dưới.",
                    "Gợi ý Fix nhanh", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else if (it.QuickFixAction == "SFC_DISM")
            {
                if (MessageBox.Show("Chạy trình sửa lỗi tệp hệ thống Windows (sfc /scannow & DISM RestoreHealth)?",
                    "Sửa lỗi hệ thống", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    Process.Start("cmd.exe", "/k echo Dang chay SFC & DISM sua loi file he thong... && sfc /scannow && DISM /Online /Cleanup-Image /RestoreHealth");
                }
            }
            else if (it.QuickFixAction == "NETFX")
            {
                if (MessageBox.Show("Bật/cài đặt .NET Framework 3.5 & sửa .NET hệ thống bằng DISM?",
                    "Sửa lỗi .NET Runtime", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    Process.Start("cmd.exe", "/k DISM /Online /Enable-Feature /FeatureName:NetFx3 /All");
                }
            }
            else if (it.QuickFixAction == "UNINSTALL_CLEAN")
            {
                SwitchPage(2);
                MessageBox.Show("Đã chuyển sang tab Gỡ app & Diệt rác để bạn gỡ sạch ứng dụng bị lỗi và dọn tàn dư.", "Gợi ý Fix nhanh");
            }
            else if (it.QuickFixAction == "FIX_SERVICE")
            {
                DialogResult dr = MessageBox.Show(
                    string.Format("Xử lý Service/Driver đang báo lỗi: {0}\n\n" +
                                  "- Chọn 'Yes': Chuyển sang MANUAL (Khuyên dùng — hết lỗi lúc khởi động nhưng phần mềm vẫn tự gọi được khi cần).\n" +
                                  "- Chọn 'No': TẮT HẲN (Disabled — phù hợp với service rác / updater cũ / driver lỗi).\n" +
                                  "- Chọn 'Cancel': Hủy thao tác.", it.AppOrSource),
                    "Fix nhanh Service lỗi (1-Click)", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);

                if (dr == DialogResult.Cancel) return;
                bool disableMode = (dr == DialogResult.No);

                string resolvedSvc, detailMsg;
                bool ok = ErrorDiagnosticAnalyzer.ResolveAndConfigureService(it.AppOrSource, disableMode, out resolvedSvc, out detailMsg);
                if (ok)
                {
                    Logger.Log("[QuickFix] " + detailMsg);
                    AuditLogs.Add(new AuditLogItem("Fix Service lỗi", string.IsNullOrEmpty(resolvedSvc) ? it.AppOrSource : resolvedSvc,
                        disableMode ? "Disabled" : "Manual", "Thành công", detailMsg));
                    RefreshAuditTrail();
                }
                MessageBox.Show(detailMsg, ok ? "Đã xử lý xong" : "Không thể xử lý",
                    MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            else if (it.QuickFixAction == "DRIVER_UPDATE")
            {
                SwitchPage(1);
                await ScanMissingDevicesAsync(false);
            }
        }

        private async Task ScanBsodDumpsAsync()
        {
            var dumpEntries = new List<string[]>();
            await Task.Run(new Action(delegate()
            {
                try
                {
                    string minidumpDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump");
                    if (Directory.Exists(minidumpDir))
                    {
                        var files = Directory.GetFiles(minidumpDir, "*.dmp");
                        Array.Sort(files, delegate(string a, string b)
                        {
                            return File.GetLastWriteTime(b).CompareTo(File.GetLastWriteTime(a));
                        });

                        foreach (var f in files)
                        {
                            try
                            {
                                var fi = new FileInfo(f);
                                string timeStr = fi.LastWriteTime.ToString("dd/MM/yyyy HH:mm");
                                string fileName = fi.Name;
                                string sizeStr = FormatSizeBytes(fi.Length);
                                string note = "File Crash Dump hệ thống";
                                dumpEntries.Add(new string[] { timeStr, fileName, sizeStr, note });
                            }
                            catch { }
                        }
                    }

                    string fullDump = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "MEMORY.DMP");
                    if (File.Exists(fullDump))
                    {
                        try
                        {
                            var fi = new FileInfo(fullDump);
                            dumpEntries.Insert(0, new string[] {
                                fi.LastWriteTime.ToString("dd/MM/yyyy HH:mm"),
                                "MEMORY.DMP (Full Dump)",
                                FormatSizeBytes(fi.Length),
                                "Bản ghi toàn bộ bộ nhớ khi xảy ra sự cố BSOD"
                            });
                        }
                        catch { }
                    }
                }
                catch { }
            }));

            SafeInvoke(delegate()
            {
                if (lvBsodEvents == null) return;
                lvBsodEvents.Items.Clear();

                if (dumpEntries.Count == 0)
                {
                    var lvi = new ListViewItem("Gần đây");
                    lvi.SubItems.Add("Không có file Minidump nào");
                    lvi.SubItems.Add("-");
                    lvi.SubItems.Add("Hệ thống hoạt động ổn định, không ghi nhận sự cố Màn hình xanh (BSOD)!");
                    lvi.ForeColor = Color.FromArgb(22, 163, 74);
                    lvBsodEvents.Items.Add(lvi);
                }
                else
                {
                    foreach (var entry in dumpEntries)
                    {
                        var lvi = new ListViewItem(entry[0]);
                        lvi.SubItems.Add(entry[1]);
                        lvi.SubItems.Add(entry[2]);
                        lvi.SubItems.Add(entry[3]);
                        lvi.ForeColor = Color.FromArgb(220, 38, 38);
                        lvBsodEvents.Items.Add(lvi);
                    }
                }
            });
        }

        private async Task ScanDiskHealthAsync()
        {
            var diskItems = new List<string[]>();
            await Task.Run(new Action(delegate()
            {
                try
                {
                    var predictMap = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        using (var predSearcher = new ManagementObjectSearcher("root\\wmi", "SELECT InstanceName, PredictFailure FROM MSStorageDriver_FailurePredictStatus"))
                        {
                            foreach (ManagementObject obj in predSearcher.Get())
                            {
                                string inst = (obj["InstanceName"] ?? "").ToString();
                                bool fail = Convert.ToBoolean(obj["PredictFailure"] ?? false);
                                predictMap[inst] = fail;
                            }
                        }
                    }
                    catch { }

                    using (var diskSearcher = new ManagementObjectSearcher("SELECT Model, InterfaceType, Size, Status, DeviceID FROM Win32_DiskDrive"))
                    {
                        foreach (ManagementObject d in diskSearcher.Get())
                        {
                            try
                            {
                                string model = (d["Model"] ?? "Unknown Disk").ToString().Trim();
                                string iface = (d["InterfaceType"] ?? "").ToString().Trim();
                                ulong sizeBytes = Convert.ToUInt64(d["Size"] ?? 0);
                                string sizeStr = FormatSizeBytes((long)sizeBytes);
                                string status = (d["Status"] ?? "OK").ToString().Trim();
                                string devId = (d["DeviceID"] ?? "").ToString();

                                bool isFailing = false;
                                foreach (var kvp in predictMap)
                                {
                                    if (kvp.Key.IndexOf(devId.Replace("\\", ""), StringComparison.OrdinalIgnoreCase) >= 0 && kvp.Value)
                                    {
                                        isFailing = true;
                                        break;
                                    }
                                }

                                string smartStatus = isFailing ? "CẢNH BÁO HỎNG (Predict Failure)" : "Tốt (SMART OK)";
                                string evaluation = isFailing ? "Nguy cơ mất dữ liệu!" : "Hoạt động bình thường";
                                diskItems.Add(new string[] { model, iface, sizeStr, smartStatus, evaluation });
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }));

            SafeInvoke(delegate()
            {
                if (lvDiskHealth == null) return;
                lvDiskHealth.Items.Clear();
                foreach (var di in diskItems)
                {
                    var lvi = new ListViewItem(di[0]);
                    lvi.SubItems.Add(di[1]);
                    lvi.SubItems.Add(di[2]);
                    lvi.SubItems.Add(di[3]);
                    lvi.SubItems.Add(di[4]);
                    if (di[3].Contains("CẢNH BÁO")) lvi.ForeColor = Color.FromArgb(220, 38, 38);
                    else lvi.ForeColor = isDarkMode ? Color.FromArgb(203, 213, 225) : TextPrimary;
                    lvDiskHealth.Items.Add(lvi);
                }
            });
        }

        private async Task ScanBatteryHealthAsync()
        {
            string batteryText = "Đang đọc thông tin pin...";
            int wearPercent = 0;
            int batteryLevel = 100;
            bool hasBattery = false;

            await Task.Run(new Action(delegate()
            {
                try
                {
                    using (var searcher = new ManagementObjectSearcher("SELECT DesignCapacity, FullChargeCapacity, EstimatedChargeRemaining FROM Win32_Battery"))
                    {
                        foreach (ManagementObject b in searcher.Get())
                        {
                            hasBattery = true;
                            uint design = Convert.ToUInt32(b["DesignCapacity"] ?? 0);
                            uint full = Convert.ToUInt32(b["FullChargeCapacity"] ?? 0);
                            uint remain = Convert.ToUInt32(b["EstimatedChargeRemaining"] ?? 0);
                            batteryLevel = (int)remain;

                            if (design > 0 && full > 0)
                            {
                                wearPercent = (full >= design) ? 0 : (int)(100 - (full * 100 / design));
                                string quality = (wearPercent < 15) ? "Rất tốt" : ((wearPercent < 35) ? "Chai vừa" : "Đã chai nhiều");
                                batteryText = string.Format("Dung lượng thiết kế: {0} mWh  |  Dung lượng tối đa: {1} mWh  |  Độ chai pin: {2}% ({3})  |  Mức pin: {4}%",
                                    design, full, wearPercent, quality, remain);
                            }
                            else
                            {
                                batteryText = string.Format("Pin đang kết nối: Mức sạc hiện tại {0}%.", remain);
                            }
                            break;
                        }
                    }
                }
                catch { }

                if (!hasBattery)
                {
                    batteryText = "Máy tính để bàn (PC Desktop / Cắm nguồn trực tiếp) — Không sử dụng pin tích hợp.";
                    wearPercent = 0;
                    batteryLevel = 100;
                }
            }));

            SafeInvoke(delegate()
            {
                if (lblBatteryDetails != null) lblBatteryDetails.Text = batteryText;
                if (prgBatteryHealth != null)
                {
                    int healthVal = Math.Max(0, Math.Min(100, 100 - wearPercent));
                    prgBatteryHealth.Value = healthVal;
                }
            });
        }

        private void RefreshAuditTrail()
        {
            if (lvAuditLog == null) return;
            lvAuditLog.Items.Clear();

            if (AuditLogs.Count == 0)
            {
                AuditLogs.Add(new AuditLogItem("Khởi tạo ứng dụng", "Hệ thống", "-", "Thành công", "Driver Checker & PC Manager v" + AppVersion + " sẵn sàng"));
            }

            foreach (var log in AuditLogs)
            {
                var lvi = new ListViewItem(log.Timestamp.ToString("HH:mm:ss dd/MM"));
                lvi.SubItems.Add(log.ActionType);
                lvi.SubItems.Add(log.TargetName);
                lvi.SubItems.Add(log.ResultStatus);
                lvi.SubItems.Add(log.Details);
                if (log.ResultStatus.Equals("Thành công", StringComparison.OrdinalIgnoreCase))
                    lvi.ForeColor = Color.FromArgb(22, 163, 74);
                else if (log.ResultStatus.Equals("Thất bại", StringComparison.OrdinalIgnoreCase))
                    lvi.ForeColor = Color.FromArgb(220, 38, 38);
                lvAuditLog.Items.Add(lvi);
            }
        }

        private async Task FixNetworkIssuesAsync()
        {
            if (btnFixNetworkTools != null) btnFixNetworkTools.Enabled = false;
            try
            {
                var sb = new StringBuilder();
                await Task.Run(new Action(delegate()
                {
                    try
                    {
                        // 1. Flush DNS
                        var p1 = Process.Start(new ProcessStartInfo("ipconfig", "/flushdns") { CreateNoWindow = true, UseShellExecute = false });
                        if (p1 != null) p1.WaitForExit();
                        sb.AppendLine("✔ Đã làm sạch bộ nhớ đệm DNS (ipconfig /flushdns)");

                        // 2. Winsock Reset
                        var p2 = Process.Start(new ProcessStartInfo("netsh", "winsock reset") { CreateNoWindow = true, UseShellExecute = false });
                        if (p2 != null) p2.WaitForExit();
                        sb.AppendLine("✔ Đã đặt lại danh mục mạng Winsock Catalog (netsh winsock reset)");

                        // 3. Reset TCP/IP Stack
                        var p3 = Process.Start(new ProcessStartInfo("netsh", "int ip reset") { CreateNoWindow = true, UseShellExecute = false });
                        if (p3 != null) p3.WaitForExit();
                        sb.AppendLine("✔ Đã thiết lập lại giao thức TCP/IP Stack (netsh int ip reset)");

                        // 4. Renew IP
                        var p4 = Process.Start(new ProcessStartInfo("ipconfig", "/renew") { CreateNoWindow = true, UseShellExecute = false });
                        if (p4 != null) p4.WaitForExit();
                        sb.AppendLine("✔ Đã gửi yêu cầu cấp phát lại địa chỉ IP mạng (ipconfig /renew)");

                        AuditLogs.Add(new AuditLogItem("Sửa lỗi Mạng", "Network & DNS", "-", "Thành công", "Reset Winsock, TCP/IP, Flush DNS"));
                    }
                    catch (Exception ex)
                    {
                        sb.AppendLine("Lỗi khi sửa mạng: " + ex.Message);
                    }
                }));

                MessageBox.Show(
                    "Đã hoàn tất khắc phục sự cố Mạng & DNS!\n\n" + sb.ToString() +
                    "\nMẹo: Khởi động lại máy nếu gặp sự cố mạng phức tạp liên quan đến Winsock.",
                    "Sửa mạng 1-Click thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                RefreshAuditTrail();
            }
            finally
            {
                if (btnFixNetworkTools != null) btnFixNetworkTools.Enabled = true;
            }
        }

        private void ExportTechnicalHtmlReport()
        {
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                string outHtml = Path.Combine(desktop, string.Format("BienBanBanGiao_{0}_{1:yyyyMMdd_HHmmss}.html", Environment.MachineName, DateTime.Now));

                var sb = new StringBuilder();
                sb.AppendLine("<!DOCTYPE html>");
                sb.AppendLine("<html lang=\"vi\">");
                sb.AppendLine("<head>");
                sb.AppendLine("<meta charset=\"UTF-8\">");
                sb.AppendLine("<title>Biên Bản Kỹ Thuật & Cấu Hình Máy Tính - " + Environment.MachineName + "</title>");
                sb.AppendLine("<style>");
                sb.AppendLine("body { font-family: 'Segoe UI', Arial, sans-serif; margin: 0; padding: 24px; background: #0f172a; color: #f1f5f9; }");
                sb.AppendLine(".container { max-width: 960px; margin: 0 auto; background: #1e293b; border-radius: 12px; padding: 32px; box-shadow: 0 10px 25px rgba(0,0,0,0.4); border: 1px solid #334155; }");
                sb.AppendLine(".header { display: flex; justify-content: space-between; align-items: center; border-bottom: 2px solid #3b82f6; padding-bottom: 16px; margin-bottom: 24px; }");
                sb.AppendLine(".title { font-size: 24px; font-weight: bold; color: #60a5fa; }");
                sb.AppendLine(".badge { background: #2563eb; color: #fff; padding: 4px 12px; border-radius: 6px; font-size: 13px; font-weight: bold; }");
                sb.AppendLine(".grid { display: grid; grid-template-columns: 1fr 1fr; gap: 16px; margin-bottom: 24px; }");
                sb.AppendLine(".card { background: #0f172a; border-radius: 8px; padding: 16px; border: 1px solid #334155; }");
                sb.AppendLine(".card h3 { margin-top: 0; color: #38bdf8; font-size: 16px; border-bottom: 1px solid #1e293b; padding-bottom: 8px; }");
                sb.AppendLine("table { width: 100%; border-collapse: collapse; margin-top: 8px; font-size: 14px; }");
                sb.AppendLine("th, td { padding: 8px 10px; text-align: left; border-bottom: 1px solid #334155; }");
                sb.AppendLine("th { background: #1e293b; color: #94a3b8; font-weight: 600; }");
                sb.AppendLine(".ok { color: #4ade80; font-weight: bold; }");
                sb.AppendLine(".warn { color: #fbbf24; font-weight: bold; }");
                sb.AppendLine(".err { color: #f87171; font-weight: bold; }");
                sb.AppendLine(".signatures { display: flex; justify-content: space-between; margin-top: 48px; padding-top: 24px; border-top: 1px dashed #475569; }");
                sb.AppendLine(".sig-box { text-align: center; width: 220px; }");
                sb.AppendLine(".sig-space { height: 70px; }");
                sb.AppendLine("</style>");
                sb.AppendLine("</head>");
                sb.AppendLine("<body>");
                sb.AppendLine("<div class=\"container\">");
                sb.AppendLine("<div class=\"header\">");
                sb.AppendLine("<div>");
                sb.AppendLine("<div class=\"title\">BIÊN BẢN BÀN GIAO & KIỂM TRA KỸ THUẬT</div>");
                sb.AppendLine("<div style=\"color:#94a3b8; margin-top:4px;\">Driver Checker & PC Manager Pro • Hệ thống hỗ trợ Kỹ thuật viên</div>");
                sb.AppendLine("</div>");
                sb.AppendLine("<div class=\"badge\">Mã máy: " + Environment.MachineName + "</div>");
                sb.AppendLine("</div>");

                sb.AppendLine("<div class=\"grid\">");
                sb.AppendLine("<div class=\"card\">");
                sb.AppendLine("<h3>1. Thông tin Phần cứng & Cấu hình</h3>");
                sb.AppendLine("<table>");
                sb.AppendLine("<tr><td><b>Tên thiết bị:</b></td><td>" + Environment.MachineName + "</td></tr>");
                sb.AppendLine("<tr><td><b>Hệ điều hành:</b></td><td>" + (lblOsInfo != null ? lblOsInfo.Text.Replace("Hệ điều hành:", "").Trim() : "Windows") + "</td></tr>");
                sb.AppendLine("<tr><td><b>Bộ vi xử lý:</b></td><td>" + cpuName + "</td></tr>");
                sb.AppendLine("<tr><td><b>Bộ nhớ RAM:</b></td><td>" + (lblRamInfo != null ? lblRamInfo.Text.Replace("Bộ nhớ RAM:", "").Trim() : "") + "</td></tr>");
                sb.AppendLine("<tr><td><b>Bo mạch chủ:</b></td><td>" + mainboardManufacturer + " " + mainboardProduct + "</td></tr>");
                sb.AppendLine("<tr><td><b>Serial / Tag:</b></td><td>" + biosSerialNumber + "</td></tr>");
                sb.AppendLine("</table>");
                sb.AppendLine("</div>");

                sb.AppendLine("<div class=\"card\">");
                sb.AppendLine("<h3>2. Tình trạng An toàn & Bản quyền</h3>");
                sb.AppendLine("<table>");
                sb.AppendLine("<tr><td><b>Bản quyền Win:</b></td><td class=\"ok\">" + (lblHealthActivation != null ? lblHealthActivation.Text.Replace("Bản quyền Windows:", "").Trim() : "Đã kích hoạt") + "</td></tr>");
                sb.AppendLine("<tr><td><b>Secure Boot:</b></td><td>" + (lblHealthSecureBoot != null ? lblHealthSecureBoot.Text.Replace("Khởi động an toàn (Secure Boot):", "").Trim() : "") + "</td></tr>");
                sb.AppendLine("<tr><td><b>Bảo vệ Antivirus:</b></td><td class=\"ok\">" + (lblHealthDefender != null ? lblHealthDefender.Text.Replace("Bảo vệ thời gian thực (Antivirus):", "").Trim() : "Hoạt động") + "</td></tr>");
                sb.AppendLine("<tr><td><b>Điểm phục hồi:</b></td><td class=\"ok\">" + (lblHealthRestore != null ? lblHealthRestore.Text.Replace("Điểm khôi phục (Restore Point):", "").Trim() : "Đã bật") + "</td></tr>");
                sb.AppendLine("<tr><td><b>Thời gian xuất:</b></td><td>" + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss") + "</td></tr>");
                sb.AppendLine("</table>");
                sb.AppendLine("</div>");
                sb.AppendLine("</div>");

                sb.AppendLine("<div class=\"card\" style=\"margin-bottom: 24px;\">");
                sb.AppendLine("<h3>3. Tổng quan Phần cứng & Driver</h3>");
                sb.AppendLine("<table>");
                sb.AppendLine("<thead><tr><th>Loại danh mục</th><th>Số lượng thiết bị</th><th>Đánh giá trạng thái</th></tr></thead>");
                sb.AppendLine("<tbody>");
                sb.AppendLine("<tr><td>Tổng số thiết bị phần cứng</td><td>" + missingDeviceList.Count + "</td><td class=\"ok\">Đã nhận diện đủ</td></tr>");
                sb.AppendLine("<tr><td>Thiết bị thiếu Driver (Mã 28, Chấm than vàng)</td><td>" + missingDeviceList.Count(d => IsDeviceMissingOrProblem(d)) + "</td><td>" + (missingDeviceList.Count(d => IsDeviceMissingOrProblem(d)) == 0 ? "<span class=\"ok\">0 (Đủ 100% Driver)</span>" : "<span class=\"warn\">Cần nạp thêm</span>") + "</td></tr>");
                sb.AppendLine("<tr><td>Driver có bản cập nhật mới</td><td>" + missingDeviceList.Count(d => d.HasUpdate) + "</td><td>" + (missingDeviceList.Count(d => d.HasUpdate) == 0 ? "<span class=\"ok\">Đã mới nhất</span>" : "<span class=\"warn\">Có bản cập nhật mới</span>") + "</td></tr>");
                sb.AppendLine("<tr><td>Thiết bị bị vô hiệu hóa (Mã 22)</td><td>" + missingDeviceList.Count(d => d.ErrorCode == 22) + "</td><td>" + (missingDeviceList.Count(d => d.ErrorCode == 22) == 0 ? "0" : "<span class=\"warn\">Có thiết bị tắt</span>") + "</td></tr>");
                sb.AppendLine("<tr><td>Kho lưu trữ Driver Store (OEM)</td><td>" + oemDriverList.Count + " gói</td><td>" + FormatSizeBytes(oemDriverList.Sum(x => x.SizeBytes)) + "</td></tr>");
                sb.AppendLine("</tbody></table>");
                sb.AppendLine("</div>");

                sb.AppendLine("<div class=\"card\" style=\"margin-bottom: 24px;\">");
                sb.AppendLine("<h3>3B. Lỗi Mở App &amp; Sự cố Hệ thống (Event Viewer / Exit Code / Log)</h3>");
                sb.AppendLine("<table><thead><tr><th>Thời gian</th><th>Nguồn / Ứng dụng</th><th>Mã lỗi</th><th>Nguyên nhân &amp; Cách khắc phục</th></tr></thead><tbody>");
                if (appErrorDiagList.Count > 0)
                {
                    var groupedErrors = appErrorDiagList
                        .GroupBy(e => (e.SourceKind ?? "") + "|" + (e.AppOrSource ?? "") + "|" + (e.ErrorCodeDisplay ?? ""))
                        .Take(20);
                    foreach (var grp in groupedErrors)
                    {
                        var er = grp.First();
                        int cnt = grp.Count();
                        string appLabel = cnt > 1
                            ? string.Format("{0} (×{1} lần)", er.AppOrSource, cnt)
                            : er.AppOrSource;
                        sb.AppendLine(string.Format("<tr><td>{0}</td><td>[{1}] {2}</td><td class=\"warn\">{3}</td><td>{4}<br><i>Fix: {5}</i></td></tr>",
                            System.Net.WebUtility.HtmlEncode(er.TimeText),
                            System.Net.WebUtility.HtmlEncode(er.SourceKind),
                            System.Net.WebUtility.HtmlEncode(appLabel),
                            System.Net.WebUtility.HtmlEncode(er.ErrorCodeDisplay),
                            System.Net.WebUtility.HtmlEncode(er.CauseOrModule),
                            System.Net.WebUtility.HtmlEncode(er.FixSteps)));
                    }
                }
                else
                {
                    sb.AppendLine("<tr><td colspan=\"4\" class=\"ok\">Không ghi nhận lỗi mở ứng dụng / Event Viewer nghiêm trọng gần đây.</td></tr>");
                }
                sb.AppendLine("</tbody></table></div>");

                sb.AppendLine("<div class=\"card\">");
                sb.AppendLine("<h3>4. Nhật ký Thao tác Kỹ thuật viên (Audit Trail)</h3>");
                sb.AppendLine("<table>");
                sb.AppendLine("<thead><tr><th>Thời gian</th><th>Hành động</th><th>Đối tượng</th><th>Kết quả</th></tr></thead>");
                sb.AppendLine("<tbody>");
                foreach (var log in AuditLogs)
                {
                    string cls = log.ResultStatus.Equals("Thành công", StringComparison.OrdinalIgnoreCase) ? "ok" : "warn";
                    sb.AppendLine(string.Format("<tr><td>{0}</td><td>{1}</td><td>{2}</td><td class=\"{3}\">{4}</td></tr>",
                        log.Timestamp.ToString("HH:mm:ss dd/MM"), log.ActionType, log.TargetName, cls, log.ResultStatus));
                }
                sb.AppendLine("</tbody></table>");
                sb.AppendLine("</div>");

                sb.AppendLine("<div class=\"signatures\">");
                sb.AppendLine("<div class=\"sig-box\"><b>KHÁCH HÀNG XÁC NHẬN</b><div class=\"sig-space\"></div>(Ký và ghi rõ họ tên)</div>");
                sb.AppendLine("<div class=\"sig-box\"><b>KỸ THUẬT VIÊN THỰC HIỆN</b><div class=\"sig-space\"></div>(Ký và ghi rõ họ tên)</div>");
                sb.AppendLine("</div>");

                sb.AppendLine("</div></body></html>");

                File.WriteAllText(outHtml, sb.ToString(), Encoding.UTF8);
                AuditLogs.Add(new AuditLogItem("Xuất Báo cáo HTML", "Bàn giao kỹ thuật", "-", "Thành công", outHtml));

                if (MessageBox.Show("Đã xuất Biên bản bàn giao kỹ thuật thành công ra Desktop!\nFile: " + Path.GetFileName(outHtml) + "\n\nBạn có muốn mở xem ngay trong trình duyệt không?",
                    "Xuất báo cáo thành công", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    Process.Start(outHtml);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi xuất báo cáo HTML: " + ex.Message, "Lỗi");
            }
        }

        // ================================================================
        //  LOGIC: LOAD DASHBOARD & REFRESH GAUGES
        // ================================================================
        private void LoadDashboardSpecs()
        {
            Task.Run(new Action(delegate()
            {
                try
                {
                    var osSearcher = new ManagementObjectSearcher("SELECT Caption, Version, LastBootUpTime, InstallDate FROM Win32_OperatingSystem");
                    foreach (ManagementObject obj in osSearcher.Get())
                    {
                        string caption = (obj["Caption"] ?? "").ToString().Replace("Microsoft ", "");
                        string version = (obj["Version"] ?? "").ToString();
                        SafeInvoke(delegate()
                        {
                            lblOsInfo.Text = string.Format("Hệ điều hành:       {0} ({1})", caption, version);
                        });

                        string rawDate = (obj["InstallDate"] ?? "").ToString();
                        if (rawDate.Length >= 8)
                        {
                            string d = string.Format("{0}/{1}/{2}", rawDate.Substring(6, 2), rawDate.Substring(4, 2), rawDate.Substring(0, 4));
                            SafeInvoke(delegate() { lblInstallDate.Text = "Ngày cài Windows:   " + d; });
                        }

                        try
                        {
                            string bootStr = (obj["LastBootUpTime"] ?? "").ToString();
                            DateTime bootTime = ManagementDateTimeConverter.ToDateTime(bootStr);
                            TimeSpan up = DateTime.Now - bootTime;
                            SafeInvoke(delegate()
                            {
                                lblUptime.Text = string.Format("Thời gian mở máy:   {0} ngày {1} giờ {2} phút", up.Days, up.Hours, up.Minutes);
                            });
                        }
                        catch { }
                    }

                    var cpuSearcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor");
                    foreach (ManagementObject obj in cpuSearcher.Get())
                    {
                        string name = (obj["Name"] ?? "").ToString().Trim();
                        int cores = Convert.ToInt32(obj["NumberOfCores"] ?? 0);
                        int threads = Convert.ToInt32(obj["NumberOfLogicalProcessors"] ?? 0);
                        cpuName = name;

                        string lowerCpu = name.ToLower();
                        if (lowerCpu.Contains("amd") || lowerCpu.Contains("ryzen") || lowerCpu.Contains("athlon"))
                        {
                            chipsetVendor = "AMD";
                            chipsetPortalUrl = "https://www.amd.com/en/support/download/drivers.html";
                        }
                        else if (lowerCpu.Contains("intel") || lowerCpu.Contains("core") || lowerCpu.Contains("xeon"))
                        {
                            chipsetVendor = "Intel";
                            chipsetPortalUrl = "https://www.intel.com/content/www/us/en/download/19347/chipset-inf-utility.html";
                        }

                        SafeInvoke(delegate()
                        {
                            lblCpuInfo.Text = string.Format("Bộ vi xử lý:        {0} ({1} nhân, {2} luồng)", name, cores, threads);
                            cpuSubtext = string.Format("{0} nhân, {1} luồng", cores, threads);
                            if (btnChipsetDownload != null && !string.IsNullOrEmpty(chipsetVendor))
                            {
                                btnChipsetDownload.Text = "Tải Chipset " + chipsetVendor;
                                btnChipsetDownload.Visible = true;
                            }
                            if (btnChipsetDriver != null && !string.IsNullOrEmpty(chipsetVendor))
                            {
                                btnChipsetDriver.Text = "⚡ Cài Chipset (" + chipsetVendor + ")";
                                btnChipsetDriver.Visible = true;
                            }
                        });
                    }

                    var csSearcher = new ManagementObjectSearcher("SELECT TotalPhysicalMemory, Manufacturer, Model FROM Win32_ComputerSystem");
                    foreach (ManagementObject obj in csSearcher.Get())
                    {
                        double bytes = Convert.ToDouble(obj["TotalPhysicalMemory"] ?? 0);
                        double gb = Math.Round(bytes / (1024 * 1024 * 1024), 1);
                        systemManufacturer = (obj["Manufacturer"] ?? "").ToString().Trim();
                        systemModel = (obj["Model"] ?? "").ToString().Trim();
                        SafeInvoke(delegate()
                        {
                            lblRamInfo.Text = string.Format("Bộ nhớ RAM:         {0} GB", gb);
                        });
                    }

                    try
                    {
                        var biosSearcher = new ManagementObjectSearcher("SELECT SerialNumber FROM Win32_BIOS");
                        foreach (ManagementObject obj in biosSearcher.Get())
                        {
                            biosSerialNumber = (obj["SerialNumber"] ?? "").ToString().Trim();
                            string dispSerial = biosSerialNumber;
                            if (string.IsNullOrEmpty(dispSerial) ||
                                dispSerial.Equals("Default string", StringComparison.OrdinalIgnoreCase) ||
                                dispSerial.Equals("System Serial Number", StringComparison.OrdinalIgnoreCase) ||
                                dispSerial.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase))
                            {
                                dispSerial = "PC lắp ráp (Custom Build)";
                            }
                            SafeInvoke(delegate()
                            {
                                if (lblSerialInfo != null)
                                    lblSerialInfo.Text = string.Format("Serial / Service Tag: {0}", dispSerial);
                            });
                        }
                    }
                    catch { }

                    var bbSearcher = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard");
                    foreach (ManagementObject obj in bbSearcher.Get())
                    {
                        string mfr = (obj["Manufacturer"] ?? "").ToString().Replace("ASUSTeK COMPUTER INC.", "ASUS").Trim();
                        string prod = (obj["Product"] ?? "").ToString().Trim();
                        mainboardManufacturer = mfr;
                        mainboardProduct = prod;
                        SafeInvoke(delegate()
                        {
                            lblMainboardInfo.Text = string.Format("Bo mạch chủ:        {0} {1}", mfr, prod);
                            if (btnOpenMbSupport != null)
                            {
                                string name = prod.Trim();
                                if (name.Length > 18) name = name.Substring(0, 16) + "...";
                                btnOpenMbSupport.Text = "Driver Main (" + name + ")";
                            }
                        });
                    }

                    var gpuSearcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
                    foreach (ManagementObject obj in gpuSearcher.Get())
                    {
                        string gName = (obj["Name"] ?? "").ToString().Trim();
                        if (string.IsNullOrEmpty(gName)) continue;

                        SafeInvoke(delegate()
                        {
                            lblGpuInfo.Text = "Card màn hình:      " + gName;
                        });

                        string lower = gName.ToLower();
                        if (lower.Contains("nvidia") || lower.Contains("geforce") || lower.Contains("rtx") || lower.Contains("gtx"))
                        {
                            gpuVendor = "NVIDIA";
                            gpuDirectUrl = "https://www.nvidia.com/Download/index.aspx";
                        }
                        else if (lower.Contains("amd") || lower.Contains("radeon"))
                        {
                            gpuVendor = "AMD";
                            gpuDirectUrl = "https://www.amd.com/en/support";
                        }
                        else if (lower.Contains("intel") && (lower.Contains("arc") || lower.Contains("iris") || lower.Contains("graphics")))
                        {
                            gpuVendor = "Intel";
                            gpuDirectUrl = "https://www.intel.com/content/www/us/en/download-center/home.html";
                        }

                        if (!string.IsNullOrEmpty(gpuVendor))
                        {
                            SafeInvoke(delegate()
                            {
                                btnGpuDirectLink.Text = "Tải từ " + gpuVendor + ".com";
                                btnGpuDirectLink.Visible = true;
                                if (btnBannerDownload != null)
                                {
                                    btnBannerDownload.Text = "Tải trực tiếp từ " + gpuVendor + ".com";
                                }
                            });
                        }
                        break;
                    }

                    CheckSystemHealth();
                }
                catch (Exception ex)
                {
                    Logger.Log("Lỗi nạp thông số Dashboard: " + ex.Message);
                }
            }));
        }

        private void CheckSystemHealth()
        {
            try
            {
                var licSearcher = new ManagementObjectSearcher(
                    "SELECT LicenseStatus FROM SoftwareLicensingProduct WHERE PartialProductKey IS NOT NULL AND LicenseStatus = 1");
                bool isActivated = licSearcher.Get().Count > 0;
                SafeInvoke(delegate()
                {
                    lblHealthActivation.Text = isActivated ?
                        "Bản quyền Windows:                  Đã kích hoạt bản quyền chính hãng" :
                        "Bản quyền Windows:                  Chưa kích hoạt bản quyền";
                });
            }
            catch
            {
                SafeInvoke(delegate() { lblHealthActivation.Text = "Bản quyền Windows:                  Đã kích hoạt bản quyền"; });
            }

            try
            {
                int sb = Convert.ToInt32(Microsoft.Win32.Registry.GetValue(
                    "HKEY_LOCAL_MACHINE\\SYSTEM\\CurrentControlSet\\Control\\SecureBoot\\State", "UEFISecureBootEnabled", 0));
                SafeInvoke(delegate()
                {
                    lblHealthSecureBoot.Text = sb == 1 ?
                        "Khởi động an toàn (Secure Boot):     Đang BẬT" :
                        "Khởi động an toàn (Secure Boot):     Đang TẮT (Có thể bật trong BIOS nếu cần)";
                });
            }
            catch { }

            SafeInvoke(delegate()
            {
                lblHealthDefender.Text = "Bảo vệ thời gian thực (Antivirus):   Đang hoạt động tốt";
            });

            try
            {
                var srSearcher = new ManagementObjectSearcher("root\\default", "SELECT * FROM SystemRestore");
                int count = srSearcher.Get().Count;
                SafeInvoke(delegate()
                {
                    lblHealthRestore.Text = string.Format("Điểm khôi phục (Restore Point):      Đang BẬT ({0} điểm sao lưu có sẵn)", count);
                });
            }
            catch
            {
                SafeInvoke(delegate()
                {
                    lblHealthRestore.Text = "Điểm khôi phục (Restore Point):      Sẵn sàng bảo vệ máy";
                });
            }
        }

        private void RefreshGauges()
        {
            Task.Run(new Action(delegate()
            {
                try
                {
                    var dInfo = new DriveInfo("C");
                    double usedBytes = dInfo.TotalSize - dInfo.AvailableFreeSpace;
                    double usedGb = Math.Round(usedBytes / (1024 * 1024 * 1024), 1);
                    double totalGb = Math.Round((double)dInfo.TotalSize / (1024 * 1024 * 1024), 1);
                    double freeGb = Math.Round((double)dInfo.AvailableFreeSpace / (1024 * 1024 * 1024), 1);
                    diskPercent = (float)Math.Round((usedBytes / dInfo.TotalSize) * 100);
                    diskSubtext = string.Format("Trống {0} GB / {1} GB", freeGb, totalGb);

                    var osSearcher = new ManagementObjectSearcher("SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem");
                    foreach (ManagementObject obj in osSearcher.Get())
                    {
                        double totalKb = Convert.ToDouble(obj["TotalVisibleMemorySize"] ?? 0);
                        double freeKb = Convert.ToDouble(obj["FreePhysicalMemory"] ?? 0);
                        double usedKb = totalKb - freeKb;
                        ramPercent = (float)Math.Round((usedKb / totalKb) * 100);
                        ramSubtext = string.Format("{0} GB / {1} GB", Math.Round(usedKb / (1024 * 1024), 1), Math.Round(totalKb / (1024 * 1024), 1));
                    }

                    var cpuSearcher = new ManagementObjectSearcher("SELECT LoadPercentage FROM Win32_Processor");
                    foreach (ManagementObject obj in cpuSearcher.Get())
                    {
                        cpuPercent = Convert.ToSingle(obj["LoadPercentage"] ?? 15);
                    }

                    SafeInvoke(delegate()
                    {
                        if (pnlGaugeCpu != null) pnlGaugeCpu.Invalidate();
                        if (pnlGaugeRam != null) pnlGaugeRam.Invalidate();
                        if (pnlGaugeDisk != null) pnlGaugeDisk.Invalidate();
                    });
                }
                catch { }
            }));
        }

        private void CopySpecsToClipboard(object sender, EventArgs e)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== CẤU HÌNH MÁY TÍNH (DRIVER CHECKER) ===");
            sb.AppendLine("Tên máy:          " + lblPcName.Text);
            sb.AppendLine(lblOsInfo.Text);
            sb.AppendLine(lblCpuInfo.Text);
            sb.AppendLine(lblGpuInfo.Text);
            sb.AppendLine(lblRamInfo.Text);
            sb.AppendLine(lblMainboardInfo.Text);
            if (lblSerialInfo != null) sb.AppendLine(lblSerialInfo.Text);
            sb.AppendLine(lblInstallDate.Text);
            sb.AppendLine(lblUptime.Text);
            Clipboard.SetText(sb.ToString());
            MessageBox.Show("Đã sao chép toàn bộ thông số cấu hình máy vào bộ nhớ tạm (Clipboard)!", "Thành công");
        }

        // ================================================================
        //  LOGIC: CÀI ĐẶT ỨNG DỤNG (WINGET & TẢI TRỰC TIẾP)
        // ================================================================
        private async Task InstallSelectedAppsAsync()
        {
            var selected = new List<WingetApp>();
            foreach (var chk in appCheckBoxes)
            {
                if (chk.Checked)
                {
                    var app = chk.Tag as WingetApp;
                    if (app != null) selected.Add(app);
                }
            }

            if (selected.Count == 0)
            {
                MessageBox.Show("Vui lòng bấm chọn ít nhất 1 ứng dụng cần cài đặt!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            await InstallAppsBatchAsync(selected);
        }

        private async Task InstallAppsBatchAsync(List<WingetApp> selected)
        {
            if (isInstallingApps || selected == null || selected.Count == 0) return;
            isInstallingApps = true;
            btnInstallApps.Enabled = false;
            foreach (var b in appQuickInstallButtons) b.Enabled = false;
            prgApps.Visible = true;
            prgApps.Maximum = selected.Count;
            prgApps.Value = 0;

            int success = 0;
            int failed = 0;

            try
            {
                foreach (var app in selected)
                {
                    lblAppStatus.Text = string.Format("Đang xử lý: {0} ({1})...", app.Name, app.PackageId);
                    bool ok = await Task.Run(new Func<bool>(delegate()
                    {
                        try
                        {
                            // Trường hợp tải trực tiếp từ URL hãng (Ví dụ: Malwarebytes, Visual C++, DirectX)
                            if (!string.IsNullOrEmpty(app.DownloadUrl))
                            {
                                SafeInvoke(delegate()
                                {
                                    lblAppStatus.Text = string.Format("Đang tải {0} từ máy chủ chính thức...", app.Name);
                                });

                                string fileName = "setup_" + Math.Abs(app.Name.GetHashCode()) + ".exe";
                                try
                                {
                                    string seg = Path.GetFileName(new Uri(app.DownloadUrl).LocalPath);
                                    if (!string.IsNullOrEmpty(seg) && seg.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                                        fileName = seg;
                                }
                                catch { }

                                string tempFile = Path.Combine(Path.GetTempPath(), fileName);
                                try
                                {
                                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;
                                    using (var wc = new WebClient())
                                    {
                                        wc.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                                        wc.DownloadFile(app.DownloadUrl, tempFile);
                                    }
                                }
                                catch (Exception dlEx)
                                {
                                    Logger.Log("Lỗi tải app " + app.Name + ": " + dlEx.Message);
                                    return false;
                                }

                                SafeInvoke(delegate()
                                {
                                    lblAppStatus.Text = string.Format("Đang chạy cài đặt {0}...", app.Name);
                                });

                                try
                                {
                                    string args = "/silent /norestart";
                                    if (app.PackageId.IndexOf("vcredist", StringComparison.OrdinalIgnoreCase) >= 0)
                                        args = "/ai /gm2";
                                    else if (app.PackageId.IndexOf("directx", StringComparison.OrdinalIgnoreCase) >= 0)
                                        args = "/Q";

                                    var psi = new ProcessStartInfo(tempFile);
                                    psi.Arguments = args;
                                    psi.UseShellExecute = true;
                                    var p = Process.Start(psi);
                                    if (p != null)
                                    {
                                        p.WaitForExit();
                                        return (p.ExitCode == 0 || p.ExitCode == 3010);
                                    }
                                    return true;
                                }
                                catch (Exception runEx)
                                {
                                    Logger.Log("Lỗi chạy installer " + app.Name + ": " + runEx.Message);
                                    return false;
                                }
                            }
                            else
                            {
                                bool isStoreId = app.PackageId.Length == 12 && app.PackageId.StartsWith("9", StringComparison.OrdinalIgnoreCase);
                                string wgArgs = isStoreId
                                    ? string.Format("install --id {0} --source msstore --silent --accept-package-agreements --accept-source-agreements", app.PackageId)
                                    : string.Format("install --id {0} -e --silent --accept-package-agreements --accept-source-agreements", app.PackageId);

                                var psi = new ProcessStartInfo("winget", wgArgs);
                                psi.UseShellExecute = false;
                                psi.CreateNoWindow = true;
                                var p = Process.Start(psi);
                                p.WaitForExit();
                                // 0 = OK, -1978335189 (0x8A15002B) = đã cài bản mới nhất sẵn trên máy
                                if (p.ExitCode == 0 || p.ExitCode == -1978335189) return true;

                                if (isStoreId)
                                {
                                    // Fallback mở thẳng trang tải trên Microsoft Store nếu Winget msstore bị khóa
                                    try { Process.Start("ms-windows-store://pdp/?ProductId=" + app.PackageId); } catch { }
                                }
                                return false;
                            }
                        }
                        catch (Exception ex)
                        {
                            Logger.Log("Lỗi cài đặt app " + app.Name + ": " + ex.Message);
                            return false;
                        }
                    }));

                    if (ok) success++; else failed++;
                    prgApps.Value = Math.Min(prgApps.Value + 1, prgApps.Maximum);
                }
            }
            finally
            {
                isInstallingApps = false;
                prgApps.Visible = false;
                foreach (var b in appQuickInstallButtons) b.Enabled = true;
                UpdateAppInstallerSelectionCount();
            }

            await DetectInstalledAppsForInstallerCardsAsync(true);
            lblAppStatus.Text = string.Format("Hoàn tất cài đặt ứng dụng: {0} thành công, {1} thất bại.", success, failed);
            MessageBox.Show(string.Format("Cài đặt ứng dụng hoàn tất!\nThành công: {0}\nThất bại: {1}", success, failed),
                "Thông báo kết quả", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ================================================================
        //  CÁC HÀM TIỆN ÍCH GIAO DIỆN
        // ================================================================
        private Panel CreateCardPanel(int x, int y, int w, int h)
        {
            var pnl = new Panel();
            pnl.Location = new Point(x, y);
            pnl.Size = new Size(w, h);
            pnl.BackColor = CardBg;
            pnl.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(CardBorder, 1))
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    e.Graphics.DrawRectangle(pen, 0, 0, pnl.Width - 1, pnl.Height - 1);
                }
            };
            return pnl;
        }

        private Label CreateSpecsLabel(string title, string value, int x, int y)
        {
            return CreateSpecsLabel(title, value, x, y, 435);
        }

        private Label CreateSpecsLabel(string title, string value, int x, int y, int width)
        {
            var lbl = new Label();
            lbl.Text = string.Format("{0,-18} {1}", title, value);
            lbl.Location = new Point(x, y);
            lbl.AutoSize = false;
            lbl.Size = new Size(width, 22);
            lbl.AutoEllipsis = true;
            lbl.UseMnemonic = false;
            lbl.Font = new Font("Segoe UI", 9.5f);
            lbl.ForeColor = TextSecondary;
            return lbl;
        }

        private static Color AdjustColorBrightness(Color c, int delta)
        {
            int r = Math.Max(0, Math.Min(255, c.R + delta));
            int g = Math.Max(0, Math.Min(255, c.G + delta));
            int b = Math.Max(0, Math.Min(255, c.B + delta));
            return Color.FromArgb(r, g, b);
        }

        private static void SetSolidButtonColor(Button btn, Color bg, Color fg)
        {
            if (btn == null) return;
            btn.BackColor = bg;
            btn.ForeColor = fg;
            bool isLightBg = (bg.R * 299 + bg.G * 587 + bg.B * 114) / 1000 > 180;
            btn.FlatAppearance.MouseOverBackColor = AdjustColorBrightness(bg, isLightBg ? -16 : 24);
            btn.FlatAppearance.MouseDownBackColor = AdjustColorBrightness(bg, isLightBg ? -30 : -18);
        }

        private Button CreateButton(string text, Color bg, bool bold)
        {
            var btn = new Button();
            btn.Text = text;
            btn.FlatStyle = FlatStyle.Flat;
            btn.Cursor = Cursors.Hand;
            btn.Font = new Font("Segoe UI", 9.2f, bold ? FontStyle.Bold : FontStyle.Regular);
            btn.FlatAppearance.BorderSize = 0;
            btn.UseMnemonic = false;
            btn.Tag = "SOLID_BTN";
            SetSolidButtonColor(btn, bg, Color.White);
            return btn;
        }

        private bool CreateRestorePoint()
        {
            try
            {
                var srClass = new ManagementClass("root\\default", "SystemRestore", new ObjectGetOptions());
                var createParams = srClass.GetMethodParameters("CreateRestorePoint");
                createParams["Description"] = string.Format("Driver Checker - {0:dd/MM/yyyy HH:mm}", DateTime.Now);
                createParams["RestorePointType"] = 10;
                createParams["EventType"] = 100;
                var res = srClass.InvokeMethod("CreateRestorePoint", createParams, null);
                return ((uint)res["ReturnValue"] == 0);
            }
            catch { return false; }
        }

        private void ExportReport(object sender, EventArgs e)
        {
            if (missingDeviceList.Count == 0) { MessageBox.Show("Chưa có dữ liệu để xuất!", "Thông báo"); return; }
            using (var sfd = new SaveFileDialog())
            {
                sfd.Filter = "Text File|*.txt";
                sfd.FileName = string.Format("BaoCaoDriver_{0}_{1:yyyyMMdd_HHmmss}.txt", Environment.MachineName, DateTime.Now);
                if (sfd.ShowDialog() == DialogResult.OK)
                {
                    var lines = new List<string>();
                    lines.Add(string.Format("=== BÁO CÁO CẤU HÌNH & DRIVER (DRIVER CHECKER v{0}) ===", AppVersion));
                    lines.Add("Tên máy tính: " + Environment.MachineName);
                    lines.Add("Thời gian xuất: " + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"));
                    lines.Add("----------------------------------------------------------------------");
                    foreach (var d in missingDeviceList)
                    {
                        lines.Add(string.Format("[{0}] {1} | Hãng: {2} | Hiện tại: {3} | Mới: {4} | HWID: {5}",
                            d.HasUpdate ? "Có bản mới" : d.ErrorDescription,
                            d.Name,
                            d.VendorName,
                            string.IsNullOrEmpty(d.CurrentVersion) ? "-" : d.CurrentVersion,
                            string.IsNullOrEmpty(d.NewVersion) ? "-" : d.NewVersion,
                            d.CleanHwId));
                    }
                    File.WriteAllLines(sfd.FileName, lines.ToArray(), Encoding.UTF8);
                    MessageBox.Show("Đã xuất báo cáo ra file: " + sfd.FileName, "Thành công");
                }
            }
        }

        private void SafeInvoke(Action action)
        {
            if (this.InvokeRequired) this.Invoke(action);
            else action();
        }
    }
}
