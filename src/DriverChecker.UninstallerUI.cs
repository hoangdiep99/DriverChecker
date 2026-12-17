using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DriverChecker
{
    public partial class MainForm : Form
    {
        private Panel[] uninstSubPanels;
        private Button[] uninstSubBtns;
        private int currentUninstSubTab = 0;

        private int appSortCol = -1;
        private bool appSortAsc = true;
        private int remSortCol = -1;
        private bool remSortAsc = true;
        private static readonly string[] AppColBaseNames = { "", "Tên phần mềm", "Nguồn", "Rủi ro PUP/Crack", "Phiên bản", "Dung lượng", "Vị trí cài đặt / Bản khuôn" };
        private static readonly string[] RemColBaseNames = { "", "Loại", "Độ tin cậy", "Dung lượng", "Đường dẫn / Khóa Registry & Chi tiết" };

        // State & caches
        private MftSessionCache mftSessionCache;
        private List<InstalledAppEntry> installedAppsList = new List<InstalledAppEntry>();
        private List<RemnantItem> currentRemnantsList = new List<RemnantItem>();
        private UninstallSessionSummary lastUninstallSummary = new UninstallSessionSummary();
        private string currentAppFilterMode = "ALL";
        private string currentRemnantFilterMode = "ALL";
        private InstallMonitorSession activeMonitorSession = null;
        private Timer monitorPollTimer;
        private Timer watchdogUiTimer;

        // Sub-tab 1 controls (Apps)
        private TextBox txtUninstSearch;
        private Label lblMftStatusBadge;
        private Button btnUninstAll, btnUninstMainboard, btnUninstPup, btnUninstWin32, btnUninstAppx, btnUninstSteam, btnUninstPortable, btnUninstGhost;
        private ListView lvInstalledApps;
        private Label lblUninstStatus;

        // Sub-tab 2 controls (Remnants & Hijack)
        private Button btnRemAll, btnRemHigh, btnRemMed;
        private ListView lvRemnants;
        private Label lblRemnantSummary;

        // Sub-tab 3 controls (Monitor & Templates)
        private TextBox txtMonInstallerPath, txtMonAppName, txtMonLog;
        private CheckBox chkMonPreferEtw;
        private Button btnStartMonitor, btnStopMonitor;
        private ListView lvTemplates;

        // Sub-tab 4 controls (Quarantine, 4-Layer Shield, Safe Mode / WinPE)
        private ListView lvQuarantine, lvShieldRules;
        private TextBox txtShieldExe, txtShieldPath;
        private CheckBox chkWatchdogStartup, chkWpbtBlock;
        private Label lblWinPeBadge;

        private void BuildDeepUninstallerPage(Panel page)
        {
            page.Padding = new Padding(0);

            // 1. HEADER + SUB-TAB BAR
            Panel topHeader = new Panel();
            topHeader.Dock = DockStyle.Top;
            topHeader.Height = 96;
            topHeader.Padding = new Padding(22, 12, 22, 8);
            topHeader.BackColor = CardBg;

            Label lblTitle = new Label();
            lblTitle.Text = "Gỡ phần mềm & Diệt rác tận gốc (Crapware Buster)";
            lblTitle.Font = new Font("Segoe UI", 14.5f, FontStyle.Bold);
            lblTitle.ForeColor = TextPrimary;
            lblTitle.Location = new Point(22, 10);
            lblTitle.AutoSize = true;
            lblTitle.UseMnemonic = false;

            Label lblSub = new Label();
            lblSub.Text = "Quét $MFT đa nguồn • Kill Service/Driver nhân • Giám sát ETW/Snapshot • Kho cách ly & Lá chắn 4 lớp";
            lblSub.Font = new Font("Segoe UI", 8.8f);
            lblSub.ForeColor = TextSecondary;
            lblSub.Location = new Point(22, 36);
            lblSub.AutoSize = true;
            lblSub.UseMnemonic = false;

            lblMftStatusBadge = new Label();
            lblMftStatusBadge.Text = "$MFT Cache: Chưa quét";
            lblMftStatusBadge.Font = new Font("Segoe UI", 8.3f, FontStyle.Bold);
            lblMftStatusBadge.ForeColor = Color.FromArgb(56, 189, 248);
            lblMftStatusBadge.Location = new Point(660, 12);
            lblMftStatusBadge.Size = new Size(300, 20);
            lblMftStatusBadge.TextAlign = ContentAlignment.MiddleRight;
            lblMftStatusBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            lblMftStatusBadge.UseMnemonic = false;

            lblWinPeBadge = new Label();
            lblWinPeBadge.Text = SafeModeWinPeHelper.IsWinPeEnvironment()
                ? "Môi trường: WinPE Cứu hộ"
                : (UninstallerUtil.IsAdministrator() ? "Quyền: Administrator (Full)" : "Quyền: Chuẩn (Giới hạn)");
            lblWinPeBadge.Font = new Font("Segoe UI", 8.2f);
            lblWinPeBadge.ForeColor = TextSecondary;
            lblWinPeBadge.Location = new Point(660, 34);
            lblWinPeBadge.Size = new Size(300, 18);
            lblWinPeBadge.TextAlign = ContentAlignment.MiddleRight;
            lblWinPeBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            lblWinPeBadge.UseMnemonic = false;

            string[] subTitles = new string[]
            {
                "1. Ứng dụng & Gỡ tận gốc",
                "2. Preview Tàn dư & Hijack",
                "3. Giám sát Cài đặt & Khuôn",
                "4. Cách ly, Lá chắn 4 lớp & Safe Mode"
            };
            uninstSubBtns = new Button[4];
            int sx = 22;
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                Button b = new Button();
                b.Text = subTitles[i];
                b.Location = new Point(sx, 60);
                b.Size = new Size(i == 3 ? 255 : (i == 2 ? 225 : 210), 30);
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = CardBorder;
                b.Font = new Font("Segoe UI", 8.8f, i == 0 ? FontStyle.Bold : FontStyle.Regular);
                b.Cursor = Cursors.Hand;
                b.UseMnemonic = false;
                b.Click += delegate(object s, EventArgs e) { SwitchUninstSubTab(idx); };
                uninstSubBtns[i] = b;
                topHeader.Controls.Add(b);
                sx += b.Width + 8;
            }

            topHeader.Controls.Add(lblTitle);
            topHeader.Controls.Add(lblSub);
            topHeader.Controls.Add(lblMftStatusBadge);
            topHeader.Controls.Add(lblWinPeBadge);

            // 2. CONTAINER FOR SUB-PANELS
            Panel bodyWrap = new Panel();
            bodyWrap.Dock = DockStyle.Fill;
            bodyWrap.Tag = "PAGE_BG";
            bodyWrap.BackColor = BgColor;

            uninstSubPanels = new Panel[4];
            for (int i = 0; i < 4; i++)
            {
                uninstSubPanels[i] = new Panel();
                uninstSubPanels[i].Dock = DockStyle.Fill;
                uninstSubPanels[i].Visible = (i == 0);
                uninstSubPanels[i].Tag = "PAGE_BG";
                uninstSubPanels[i].BackColor = BgColor;
                bodyWrap.Controls.Add(uninstSubPanels[i]);
            }

            BuildUninstSubTabApps(uninstSubPanels[0]);
            BuildUninstSubTabRemnants(uninstSubPanels[1]);
            BuildUninstSubTabMonitor(uninstSubPanels[2]);
            BuildUninstSubTabShieldQuarantine(uninstSubPanels[3]);

            page.Controls.Add(bodyWrap);
            page.Controls.Add(topHeader);

            SwitchUninstSubTab(0);

            watchdogUiTimer = new Timer();
            watchdogUiTimer.Interval = 5000;
            watchdogUiTimer.Tick += delegate(object s, EventArgs e)
            {
                try { FourLayerShieldManager.RunWatchdogSweepOnce(); } catch { }
            };
            watchdogUiTimer.Start();
        }

        private void SwitchUninstSubTab(int idx)
        {
            currentUninstSubTab = idx;
            for (int i = 0; i < 4; i++)
            {
                if (uninstSubPanels[i] != null) uninstSubPanels[i].Visible = (i == idx);
                if (uninstSubBtns[i] != null)
                {
                    bool active = (i == idx);
                    uninstSubBtns[i].BackColor = active ? PrimaryColor : CardBg;
                    uninstSubBtns[i].ForeColor = active ? Color.White : TextPrimary;
                    uninstSubBtns[i].Font = new Font("Segoe UI", 8.8f, active ? FontStyle.Bold : FontStyle.Regular);
                }
            }
            if (idx == 2) RefreshTemplatesListView();
            else if (idx == 3) { RefreshQuarantineListView(); RefreshShieldRulesListView(); }
        }

        private void BuildUninstSubTabApps(Panel host)
        {
            Panel topTools = new Panel();
            topTools.Dock = DockStyle.Top;
            topTools.Height = 82;
            topTools.Padding = new Padding(18, 8, 18, 6);
            topTools.Tag = "PAGE_BG";

            Label lblSearch = new Label();
            lblSearch.Text = "Tìm app:";
            lblSearch.Location = new Point(18, 14);
            lblSearch.AutoSize = true;

            txtUninstSearch = new TextBox();
            txtUninstSearch.Location = new Point(78, 11);
            txtUninstSearch.Size = new Size(195, 26);
            txtUninstSearch.Font = new Font("Segoe UI", 9.5f);
            txtUninstSearch.TextChanged += delegate(object s, EventArgs e) { RenderInstalledAppsList(); };

            Button btnScanApps = new Button();
            btnScanApps.Text = "Quét lại ($MFT + Đa nguồn)";
            btnScanApps.Location = new Point(280, 9);
            btnScanApps.Size = new Size(180, 30);
            btnScanApps.FlatStyle = FlatStyle.Flat;
            btnScanApps.FlatAppearance.BorderSize = 0;
            btnScanApps.BackColor = PrimaryColor;
            btnScanApps.ForeColor = Color.White;
            btnScanApps.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            btnScanApps.Tag = "SOLID_BTN";
            btnScanApps.Cursor = Cursors.Hand;
            btnScanApps.UseMnemonic = false;
            btnScanApps.Click += async delegate(object s, EventArgs e) { await ScanInstalledAppsAsync(true); };

            Button btnScanOrphans = new Button();
            btnScanOrphans.Text = "Quét Tàn dư mồ côi";
            btnScanOrphans.Location = new Point(466, 9);
            btnScanOrphans.Size = new Size(140, 30);
            btnScanOrphans.FlatStyle = FlatStyle.Flat;
            btnScanOrphans.FlatAppearance.BorderColor = CardBorder;
            btnScanOrphans.Font = new Font("Segoe UI", 8.6f);
            btnScanOrphans.Cursor = Cursors.Hand;
            btnScanOrphans.UseMnemonic = false;
            btnScanOrphans.Click += async delegate(object s, EventArgs e) { await ScanOrphanRemnantsAsync(); };

            Button btnScanHijack = new Button();
            btnScanHijack.Text = "Quét Hijack / WMI";
            btnScanHijack.Location = new Point(612, 9);
            btnScanHijack.Size = new Size(158, 30);
            btnScanHijack.FlatStyle = FlatStyle.Flat;
            btnScanHijack.FlatAppearance.BorderColor = CardBorder;
            btnScanHijack.Font = new Font("Segoe UI", 8.6f);
            btnScanHijack.Cursor = Cursors.Hand;
            btnScanHijack.UseMnemonic = false;
            btnScanHijack.Click += async delegate(object s, EventArgs e) { await ScanHijacksOnlyAsync(); };

            Button btnCleanMainboard = new Button();
            btnCleanMainboard.Text = "Gỡ sạch App Main";
            btnCleanMainboard.Location = new Point(776, 9);
            btnCleanMainboard.Size = new Size(155, 30);
            btnCleanMainboard.FlatStyle = FlatStyle.Flat;
            btnCleanMainboard.FlatAppearance.BorderSize = 0;
            btnCleanMainboard.BackColor = Color.FromArgb(217, 119, 6);
            btnCleanMainboard.ForeColor = Color.White;
            btnCleanMainboard.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            btnCleanMainboard.Tag = "SOLID_BTN";
            btnCleanMainboard.Cursor = Cursors.Hand;
            btnCleanMainboard.UseMnemonic = false;
            btnCleanMainboard.Click += async delegate(object s, EventArgs e) { await CleanMainboardBloatwareAsync(); };

            // Row 2: Filter Pills
            int px = 18;
            btnUninstAll = CreateFilterPillBtn("Tất cả", px, 47, 92, "ALL"); px += 96;
            btnUninstMainboard = CreateFilterPillBtn("App Mainboard", px, 47, 134, "MAINBOARD"); px += 138;
            btnUninstPup = CreateFilterPillBtn("PUP/Crack", px, 47, 108, "PUP"); px += 112;
            btnUninstWin32 = CreateFilterPillBtn("Win32", px, 47, 88, "WIN32"); px += 92;
            btnUninstAppx = CreateFilterPillBtn("Store/AppX", px, 47, 122, "APPX"); px += 126;
            btnUninstSteam = CreateFilterPillBtn("Steam/Scoop", px, 47, 126, "STEAM"); px += 130;
            btnUninstPortable = CreateFilterPillBtn("Portable", px, 47, 92, "PORTABLE"); px += 96;
            btnUninstGhost = CreateFilterPillBtn("Bóng ma", px, 47, 96, "GHOST");

            topTools.Controls.AddRange(new Control[]
            {
                lblSearch, txtUninstSearch, btnScanApps, btnScanOrphans, btnScanHijack, btnCleanMainboard,
                btnUninstAll, btnUninstMainboard, btnUninstPup, btnUninstWin32, btnUninstAppx, btnUninstSteam, btnUninstPortable, btnUninstGhost
            });

            lvInstalledApps = new ListView();
            lvInstalledApps.Dock = DockStyle.Fill;
            lvInstalledApps.View = View.Details;
            lvInstalledApps.FullRowSelect = true;
            lvInstalledApps.GridLines = true;
            lvInstalledApps.CheckBoxes = true;
            lvInstalledApps.Font = new Font("Segoe UI", 9f);
            lvInstalledApps.Columns.Add("", 30);
            lvInstalledApps.Columns.Add("Tên phần mềm", 215);
            lvInstalledApps.Columns.Add("Nguồn", 100);
            lvInstalledApps.Columns.Add("Rủi ro PUP/Crack", 130);
            lvInstalledApps.Columns.Add("Phiên bản", 82);
            lvInstalledApps.Columns.Add("Dung lượng", 78);
            lvInstalledApps.Columns.Add("Vị trí cài đặt / Bản khuôn", 285);
            lvInstalledApps.ColumnClick += OnInstalledAppsColumnClick;

            Panel btmBar = new Panel();
            btmBar.Dock = DockStyle.Bottom;
            btmBar.Height = 82;
            btmBar.Padding = new Padding(18, 6, 18, 8);
            btmBar.Tag = "BTM_BAR";
            btmBar.BackColor = BottomBarBg;

            lblUninstStatus = new Label();
            lblUninstStatus.Text = "Bấm \"Quét lại ($MFT + Đa nguồn)\" hoặc mở tab để tự động quét phần mềm trên máy.";
            lblUninstStatus.Location = new Point(18, 6);
            lblUninstStatus.Size = new Size(920, 22);
            lblUninstStatus.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            lblUninstStatus.UseMnemonic = false;

            Button btnNormalUninst = new Button();
            btnNormalUninst.Text = "Gỡ chuẩn + Quét tàn dư";
            btnNormalUninst.Location = new Point(18, 34);
            btnNormalUninst.Size = new Size(175, 36);
            btnNormalUninst.FlatStyle = FlatStyle.Flat;
            btnNormalUninst.FlatAppearance.BorderSize = 0;
            btnNormalUninst.BackColor = PrimaryColor;
            btnNormalUninst.ForeColor = Color.White;
            btnNormalUninst.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnNormalUninst.Tag = "SOLID_BTN";
            btnNormalUninst.Cursor = Cursors.Hand;
            btnNormalUninst.UseMnemonic = false;
            btnNormalUninst.Click += async delegate(object s, EventArgs e) { await RunUninstallWorkflowAsync(false); };

            Button btnBuster = new Button();
            btnBuster.Text = "Cưỡng bức diệt (Buster)";
            btnBuster.Location = new Point(201, 34);
            btnBuster.Size = new Size(195, 36);
            btnBuster.FlatStyle = FlatStyle.Flat;
            btnBuster.FlatAppearance.BorderSize = 0;
            btnBuster.BackColor = Color.FromArgb(220, 38, 38);
            btnBuster.ForeColor = Color.White;
            btnBuster.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnBuster.Tag = "SOLID_BTN";
            btnBuster.Cursor = Cursors.Hand;
            btnBuster.UseMnemonic = false;
            btnBuster.Click += async delegate(object s, EventArgs e) { await RunUninstallWorkflowAsync(true); };

            Button btnPreviewOnly = new Button();
            btnPreviewOnly.Text = "Chỉ quét Preview tàn dư";
            btnPreviewOnly.Location = new Point(404, 34);
            btnPreviewOnly.Size = new Size(165, 36);
            btnPreviewOnly.FlatStyle = FlatStyle.Flat;
            btnPreviewOnly.FlatAppearance.BorderColor = CardBorder;
            btnPreviewOnly.Font = new Font("Segoe UI", 8.8f);
            btnPreviewOnly.Cursor = Cursors.Hand;
            btnPreviewOnly.UseMnemonic = false;
            btnPreviewOnly.Click += async delegate(object s, EventArgs e) { await PreviewRemnantsOfSelectedAsync(); };

            Button btnLock4 = new Button();
            btnLock4.Text = "Khóa 4 lớp (Shield)";
            btnLock4.Location = new Point(577, 34);
            btnLock4.Size = new Size(128, 36);
            btnLock4.FlatStyle = FlatStyle.Flat;
            btnLock4.FlatAppearance.BorderColor = CardBorder;
            btnLock4.BackColor = Color.FromArgb(217, 119, 6);
            btnLock4.ForeColor = Color.White;
            btnLock4.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            btnLock4.Tag = "SOLID_BTN";
            btnLock4.Cursor = Cursors.Hand;
            btnLock4.UseMnemonic = false;
            btnLock4.Click += delegate(object s, EventArgs e) { BlockSelectedAppWith4LayerShield(); };

            Button btnSafeMode = new Button();
            btnSafeMode.Text = "Safe Mode Diệt & Quay lại";
            btnSafeMode.Location = new Point(713, 34);
            btnSafeMode.Size = new Size(210, 36);
            btnSafeMode.FlatStyle = FlatStyle.Flat;
            btnSafeMode.FlatAppearance.BorderColor = CardBorder;
            btnSafeMode.Font = new Font("Segoe UI", 8.8f);
            btnSafeMode.Cursor = Cursors.Hand;
            btnSafeMode.UseMnemonic = false;
            btnSafeMode.Click += delegate(object s, EventArgs e) { QueueSelectedAppToSafeMode(); };

            btmBar.Controls.AddRange(new Control[] { lblUninstStatus, btnNormalUninst, btnBuster, btnPreviewOnly, btnLock4, btnSafeMode });
            host.Controls.Add(lvInstalledApps);
            host.Controls.Add(topTools);
            host.Controls.Add(btmBar);
        }

        private Button CreateFilterPillBtn(string text, int x, int y, int w, string mode)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, 27);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = CardBorder;
            b.Font = new Font("Segoe UI", 8.1f, FontStyle.Bold);
            b.Padding = new Padding(0);
            b.Margin = new Padding(0);
            b.Cursor = Cursors.Hand;
            b.UseMnemonic = false;
            b.Tag = "PILL_" + mode;
            b.Click += delegate(object s, EventArgs e)
            {
                currentAppFilterMode = mode;
                UpdateAppFilterPillStyles();
                RenderInstalledAppsList();
            };
            return b;
        }

        private void BuildUninstSubTabRemnants(Panel host)
        {
            Panel topTools = new Panel();
            topTools.Dock = DockStyle.Top;
            topTools.Height = 46;
            topTools.Padding = new Padding(18, 8, 18, 6);
            topTools.Tag = "PAGE_BG";

            btnRemAll = CreateRemFilterBtn("Tất cả", 18, 9, 100, "ALL");
            btnRemHigh = CreateRemFilterBtn("Tin cậy cao (>=85%)", 124, 9, 155, "HIGH");
            btnRemMed = CreateRemFilterBtn("Trung bình+ (>=55%)", 285, 9, 165, "MED");

            Button btnCheckAllRem = new Button();
            btnCheckAllRem.Text = "Chọn / Bỏ hết";
            btnCheckAllRem.Location = new Point(458, 9);
            btnCheckAllRem.Size = new Size(105, 28);
            btnCheckAllRem.FlatStyle = FlatStyle.Flat;
            btnCheckAllRem.FlatAppearance.BorderColor = CardBorder;
            btnCheckAllRem.Font = new Font("Segoe UI", 8.3f);
            btnCheckAllRem.Click += delegate(object s, EventArgs e)
            {
                bool anyUnchecked = currentRemnantsList.Any(x => !x.Checked);
                foreach (var r in currentRemnantsList) r.Checked = anyUnchecked;
                RenderRemnantsList();
            };

            Button btnOpenLoc = new Button();
            btnOpenLoc.Text = "Mở vị trí / Regedit";
            btnOpenLoc.Location = new Point(570, 9);
            btnOpenLoc.Size = new Size(165, 28);
            btnOpenLoc.FlatStyle = FlatStyle.Flat;
            btnOpenLoc.FlatAppearance.BorderColor = CardBorder;
            btnOpenLoc.Font = new Font("Segoe UI", 8.5f);
            btnOpenLoc.UseMnemonic = false;
            btnOpenLoc.Click += delegate(object s, EventArgs e) { OpenSelectedRemnantLocation(); };

            Button btnCheckLocks = new Button();
            btnCheckLocks.Text = "Check khóa File";
            btnCheckLocks.Location = new Point(742, 9);
            btnCheckLocks.Size = new Size(140, 28);
            btnCheckLocks.FlatStyle = FlatStyle.Flat;
            btnCheckLocks.FlatAppearance.BorderColor = CardBorder;
            btnCheckLocks.Font = new Font("Segoe UI", 8.5f);
            btnCheckLocks.UseMnemonic = false;
            btnCheckLocks.Click += delegate(object s, EventArgs e) { CheckFileLocksForRemnants(); };

            topTools.Controls.AddRange(new Control[] { btnRemAll, btnRemHigh, btnRemMed, btnCheckAllRem, btnOpenLoc, btnCheckLocks });

            lvRemnants = new ListView();
            lvRemnants.Dock = DockStyle.Fill;
            lvRemnants.View = View.Details;
            lvRemnants.FullRowSelect = true;
            lvRemnants.GridLines = true;
            lvRemnants.CheckBoxes = true;
            lvRemnants.Font = new Font("Segoe UI", 9f);
            lvRemnants.Columns.Add("", 30);
            lvRemnants.Columns.Add("Loại", 115);
            lvRemnants.Columns.Add("Độ tin cậy", 120);
            lvRemnants.Columns.Add("Dung lượng", 85);
            lvRemnants.Columns.Add("Đường dẫn / Khóa Registry & Chi tiết", 600);
            lvRemnants.ColumnClick += OnRemnantsColumnClick;
            lvRemnants.ItemChecked += delegate(object s, ItemCheckedEventArgs e)
            {
                var r = e.Item.Tag as RemnantItem;
                if (r != null) r.Checked = e.Item.Checked;
            };

            Panel btmBar = new Panel();
            btmBar.Dock = DockStyle.Bottom;
            btmBar.Height = 76;
            btmBar.Tag = "BTM_BAR";
            btmBar.BackColor = BottomBarBg;

            lblRemnantSummary = new Label();
            lblRemnantSummary.Text = "Chưa có dữ liệu tàn dư. Chọn ứng dụng ở Tab 1 rồi bấm Gỡ / Quét Preview.";
            lblRemnantSummary.Location = new Point(18, 6);
            lblRemnantSummary.Size = new Size(920, 20);
            lblRemnantSummary.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            lblRemnantSummary.UseMnemonic = false;

            Button btnQuarantine = new Button();
            btnQuarantine.Text = "Đưa vào Kho cách ly (Khôi phục 1-Click)";
            btnQuarantine.Location = new Point(18, 32);
            btnQuarantine.Size = new Size(340, 35);
            btnQuarantine.FlatStyle = FlatStyle.Flat;
            btnQuarantine.FlatAppearance.BorderSize = 0;
            btnQuarantine.BackColor = Color.FromArgb(22, 163, 74);
            btnQuarantine.ForeColor = Color.White;
            btnQuarantine.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnQuarantine.Tag = "SOLID_BTN";
            btnQuarantine.Cursor = Cursors.Hand;
            btnQuarantine.UseMnemonic = false;
            btnQuarantine.Click += async delegate(object s, EventArgs e) { await ExecuteRemnantCleanupAsync(false); };

            Button btnPermDelete = new Button();
            btnPermDelete.Text = "Xóa sạch vĩnh viễn";
            btnPermDelete.Location = new Point(366, 32);
            btnPermDelete.Size = new Size(175, 35);
            btnPermDelete.FlatStyle = FlatStyle.Flat;
            btnPermDelete.FlatAppearance.BorderSize = 0;
            btnPermDelete.BackColor = Color.FromArgb(220, 38, 38);
            btnPermDelete.ForeColor = Color.White;
            btnPermDelete.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnPermDelete.Tag = "SOLID_BTN";
            btnPermDelete.Cursor = Cursors.Hand;
            btnPermDelete.UseMnemonic = false;
            btnPermDelete.Click += async delegate(object s, EventArgs e) { await ExecuteRemnantCleanupAsync(true); };

            Button btnExportUninstallReport = new Button();
            btnExportUninstallReport.Text = "Xuất Báo cáo (.HTML/.TXT)";
            btnExportUninstallReport.Location = new Point(550, 32);
            btnExportUninstallReport.Size = new Size(210, 35);
            btnExportUninstallReport.FlatStyle = FlatStyle.Flat;
            btnExportUninstallReport.FlatAppearance.BorderSize = 0;
            btnExportUninstallReport.BackColor = PrimaryColor;
            btnExportUninstallReport.ForeColor = Color.White;
            btnExportUninstallReport.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnExportUninstallReport.Tag = "SOLID_BTN";
            btnExportUninstallReport.Cursor = Cursors.Hand;
            btnExportUninstallReport.UseMnemonic = false;
            btnExportUninstallReport.Click += delegate(object s, EventArgs e) { ExportUninstallReportDialog(); };

            btmBar.Controls.AddRange(new Control[] { lblRemnantSummary, btnQuarantine, btnPermDelete, btnExportUninstallReport });
            host.Controls.Add(lvRemnants);
            host.Controls.Add(topTools);
            host.Controls.Add(btmBar);
        }

        private Button CreateRemFilterBtn(string text, int x, int y, int w, string mode)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, 28);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = CardBorder;
            b.Font = new Font("Segoe UI", 8.1f, FontStyle.Bold);
            b.Padding = new Padding(0);
            b.Margin = new Padding(0);
            b.UseMnemonic = false;
            b.Click += delegate(object s, EventArgs e)
            {
                currentRemnantFilterMode = mode;
                RenderRemnantsList();
            };
            return b;
        }

        private void BuildUninstSubTabMonitor(Panel host)
        {
            Panel topCard = new Panel();
            topCard.Dock = DockStyle.Top;
            topCard.Height = 235;
            topCard.Padding = new Padding(18, 12, 18, 10);
            topCard.BackColor = CardBg;

            Label lblMonTitle = new Label();
            lblMonTitle.Text = "Giám sát cài đặt Thời gian thực (Kernel ETW / Job Object + Snapshot Diff)";
            lblMonTitle.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            lblMonTitle.Location = new Point(18, 10);
            lblMonTitle.AutoSize = true;

            Label lblPath = new Label();
            lblPath.Text = "File cài đặt (.exe/.msi):";
            lblPath.Location = new Point(18, 42);
            lblPath.AutoSize = true;

            txtMonInstallerPath = new TextBox();
            txtMonInstallerPath.Location = new Point(165, 39);
            txtMonInstallerPath.Size = new Size(420, 25);

            Button btnBrowse = new Button();
            btnBrowse.Text = "Chọn file...";
            btnBrowse.Location = new Point(592, 38);
            btnBrowse.Size = new Size(88, 27);
            btnBrowse.FlatStyle = FlatStyle.Flat;
            btnBrowse.FlatAppearance.BorderColor = CardBorder;
            btnBrowse.Click += delegate(object s, EventArgs e)
            {
                using (var ofd = new OpenFileDialog())
                {
                    ofd.Filter = "Installer (*.exe;*.msi)|*.exe;*.msi|All (*.*)|*.*";
                    if (ofd.ShowDialog() == DialogResult.OK)
                    {
                        txtMonInstallerPath.Text = ofd.FileName;
                        if (string.IsNullOrEmpty(txtMonAppName.Text))
                            txtMonAppName.Text = Path.GetFileNameWithoutExtension(ofd.FileName);
                    }
                }
            };

            Label lblAppN = new Label();
            lblAppN.Text = "Tên Bản khuôn:";
            lblAppN.Location = new Point(692, 42);
            lblAppN.AutoSize = true;

            txtMonAppName = new TextBox();
            txtMonAppName.Location = new Point(790, 39);
            txtMonAppName.Size = new Size(155, 25);

            chkMonPreferEtw = new CheckBox();
            chkMonPreferEtw.Text = "Ưu tiên Kernel ETW Realtime (khi chạy Admin) + Job Object + Snapshot Diff";
            chkMonPreferEtw.Checked = true;
            chkMonPreferEtw.Location = new Point(18, 72);
            chkMonPreferEtw.AutoSize = true;

            btnStartMonitor = new Button();
            btnStartMonitor.Text = "▶ Chạy & Bắt đầu Giám sát";
            btnStartMonitor.Location = new Point(495, 68);
            btnStartMonitor.Size = new Size(215, 32);
            btnStartMonitor.FlatStyle = FlatStyle.Flat;
            btnStartMonitor.FlatAppearance.BorderSize = 0;
            btnStartMonitor.BackColor = PrimaryColor;
            btnStartMonitor.ForeColor = Color.White;
            btnStartMonitor.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnStartMonitor.Tag = "SOLID_BTN";
            btnStartMonitor.Click += delegate(object s, EventArgs e) { StartInstallMonitoring(); };

            btnStopMonitor = new Button();
            btnStopMonitor.Text = "⏹ Dừng & Lưu Bản khuôn";
            btnStopMonitor.Location = new Point(718, 68);
            btnStopMonitor.Size = new Size(227, 32);
            btnStopMonitor.FlatStyle = FlatStyle.Flat;
            btnStopMonitor.FlatAppearance.BorderSize = 0;
            btnStopMonitor.BackColor = Color.FromArgb(22, 163, 74);
            btnStopMonitor.ForeColor = Color.White;
            btnStopMonitor.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnStopMonitor.Tag = "SOLID_BTN";
            btnStopMonitor.Enabled = false;
            btnStopMonitor.Click += delegate(object s, EventArgs e) { StopInstallMonitoring(); };

            txtMonLog = new TextBox();
            txtMonLog.Multiline = true;
            txtMonLog.ReadOnly = true;
            txtMonLog.ScrollBars = ScrollBars.Vertical;
            txtMonLog.Location = new Point(18, 108);
            txtMonLog.Size = new Size(927, 115);
            txtMonLog.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            txtMonLog.Font = new Font("Consolas", 8.5f);
            txtMonLog.Text = "Sẵn sàng giám sát bộ cài để tự động học Bản khuôn gỡ nhanh 1-Click.";

            topCard.Controls.AddRange(new Control[]
            {
                lblMonTitle, lblPath, txtMonInstallerPath, btnBrowse, lblAppN, txtMonAppName,
                chkMonPreferEtw, btnStartMonitor, btnStopMonitor, txtMonLog
            });

            Panel tplPanel = new Panel();
            tplPanel.Dock = DockStyle.Fill;
            tplPanel.Padding = new Padding(18, 8, 18, 12);
            tplPanel.Tag = "PAGE_BG";

            Panel tplHeader = new Panel();
            tplHeader.Dock = DockStyle.Top;
            tplHeader.Height = 38;
            tplHeader.Tag = "PAGE_BG";

            Label lblTpl = new Label();
            lblTpl.Text = "Kho Bản khuôn Gỡ nhanh (Tự học + Mẫu app rác cài sẵn):";
            lblTpl.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            lblTpl.Location = new Point(0, 8);
            lblTpl.AutoSize = true;

            Button btnApplyTpl = new Button();
            btnApplyTpl.Text = "Quét & Gỡ theo Bản khuôn đang chọn";
            btnApplyTpl.Location = new Point(540, 4);
            btnApplyTpl.Size = new Size(270, 30);
            btnApplyTpl.FlatStyle = FlatStyle.Flat;
            btnApplyTpl.FlatAppearance.BorderSize = 0;
            btnApplyTpl.BackColor = Color.FromArgb(220, 38, 38);
            btnApplyTpl.ForeColor = Color.White;
            btnApplyTpl.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            btnApplyTpl.Tag = "SOLID_BTN";
            btnApplyTpl.Click += delegate(object s, EventArgs e) { ApplySelectedTemplateToPreview(); };

            Button btnReloadTpl = new Button();
            btnReloadTpl.Text = "Làm mới";
            btnReloadTpl.Location = new Point(820, 4);
            btnReloadTpl.Size = new Size(100, 30);
            btnReloadTpl.FlatStyle = FlatStyle.Flat;
            btnReloadTpl.FlatAppearance.BorderColor = CardBorder;
            btnReloadTpl.Click += delegate(object s, EventArgs e) { RefreshTemplatesListView(); };

            tplHeader.Controls.AddRange(new Control[] { lblTpl, btnApplyTpl, btnReloadTpl });

            lvTemplates = new ListView();
            lvTemplates.Dock = DockStyle.Fill;
            lvTemplates.View = View.Details;
            lvTemplates.FullRowSelect = true;
            lvTemplates.GridLines = true;
            lvTemplates.Columns.Add("Tên mẫu / Ứng dụng", 210);
            lvTemplates.Columns.Add("Hãng", 140);
            lvTemplates.Columns.Add("Nguồn tạo", 240);
            lvTemplates.Columns.Add("Dấu vết (Thư mục / Reg / Svc)", 200);
            lvTemplates.Columns.Add("Ngày tạo", 130);

            tplPanel.Controls.Add(lvTemplates);
            tplPanel.Controls.Add(tplHeader);

            host.Controls.Add(tplPanel);
            host.Controls.Add(topCard);
        }

        private void BuildUninstSubTabShieldQuarantine(Panel host)
        {
            // Top half: Quarantine
            Panel qCard = new Panel();
            qCard.Dock = DockStyle.Top;
            qCard.Height = 235;
            qCard.Padding = new Padding(18, 8, 18, 8);
            qCard.BackColor = CardBg;

            Panel qHeader = new Panel();
            qHeader.Dock = DockStyle.Top;
            qHeader.Height = 36;
            qHeader.BackColor = CardBg;

            Label lblQ = new Label();
            lblQ.Text = "Kho Cách ly (Quarantine) — Đường lùi an toàn, khôi phục 1-Click:";
            lblQ.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            lblQ.Location = new Point(0, 8);
            lblQ.AutoSize = true;

            Button btnRestore = new Button();
            btnRestore.Text = "Khôi phục 1-Click";
            btnRestore.Location = new Point(525, 3);
            btnRestore.Size = new Size(155, 29);
            btnRestore.FlatStyle = FlatStyle.Flat;
            btnRestore.FlatAppearance.BorderSize = 0;
            btnRestore.BackColor = Color.FromArgb(22, 163, 74);
            btnRestore.ForeColor = Color.White;
            btnRestore.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            btnRestore.Tag = "SOLID_BTN";
            btnRestore.Click += delegate(object s, EventArgs e) { RestoreSelectedQuarantineBatch(); };

            Button btnDelBatch = new Button();
            btnDelBatch.Text = "Xóa hẳn lô";
            btnDelBatch.Location = new Point(688, 3);
            btnDelBatch.Size = new Size(115, 29);
            btnDelBatch.FlatStyle = FlatStyle.Flat;
            btnDelBatch.FlatAppearance.BorderColor = CardBorder;
            btnDelBatch.Click += delegate(object s, EventArgs e) { DeleteSelectedQuarantineBatch(); };

            Button btnOpenQ = new Button();
            btnOpenQ.Text = "Mở thư mục";
            btnOpenQ.Location = new Point(810, 3);
            btnOpenQ.Size = new Size(110, 29);
            btnOpenQ.FlatStyle = FlatStyle.Flat;
            btnOpenQ.FlatAppearance.BorderColor = CardBorder;
            btnOpenQ.Click += delegate(object s, EventArgs e) { Process.Start("explorer.exe", UninstallerUtil.QuarantineRoot); };

            qHeader.Controls.AddRange(new Control[] { lblQ, btnRestore, btnDelBatch, btnOpenQ });

            lvQuarantine = new ListView();
            lvQuarantine.Dock = DockStyle.Fill;
            lvQuarantine.View = View.Details;
            lvQuarantine.FullRowSelect = true;
            lvQuarantine.GridLines = true;
            lvQuarantine.Columns.Add("Thời gian", 145);
            lvQuarantine.Columns.Add("Ứng dụng", 210);
            lvQuarantine.Columns.Add("Số mục", 80);
            lvQuarantine.Columns.Add("Dung lượng", 95);
            lvQuarantine.Columns.Add("Lý do / Ghi chú", 380);

            qCard.Controls.Add(lvQuarantine);
            qCard.Controls.Add(qHeader);

            // Bottom half: 4-Layer Shield & Safe Mode / WinPE
            Panel sCard = new Panel();
            sCard.Dock = DockStyle.Fill;
            sCard.Padding = new Padding(18, 10, 18, 10);
            sCard.Tag = "PAGE_BG";

            Panel sTools = new Panel();
            sTools.Dock = DockStyle.Top;
            sTools.Height = 122;
            sTools.Tag = "PAGE_BG";

            Label lblS = new Label();
            lblS.Text = "Lá chắn Chống tái nhiễm 4 lớp (IFEO + SRP Path + NTFS Deny + Watchdog) & Cứu hộ:";
            lblS.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            lblS.Location = new Point(0, 4);
            lblS.AutoSize = true;

            Label lblExe = new Label();
            lblExe.Text = "Tên .EXE:";
            lblExe.Location = new Point(0, 34);
            lblExe.AutoSize = true;

            txtShieldExe = new TextBox();
            txtShieldExe.Location = new Point(68, 31);
            txtShieldExe.Size = new Size(165, 25);

            Label lblPth = new Label();
            lblPth.Text = "Đường dẫn chặn:";
            lblPth.Location = new Point(242, 34);
            lblPth.AutoSize = true;

            txtShieldPath = new TextBox();
            txtShieldPath.Location = new Point(352, 31);
            txtShieldPath.Size = new Size(340, 25);

            Button btnAddShield = new Button();
            btnAddShield.Text = "Kích hoạt 4 lớp";
            btnAddShield.Location = new Point(702, 29);
            btnAddShield.Size = new Size(135, 29);
            btnAddShield.FlatStyle = FlatStyle.Flat;
            btnAddShield.FlatAppearance.BorderSize = 0;
            btnAddShield.BackColor = Color.FromArgb(217, 119, 6);
            btnAddShield.ForeColor = Color.White;
            btnAddShield.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            btnAddShield.Tag = "SOLID_BTN";
            btnAddShield.Click += delegate(object s, EventArgs e)
            {
                if (string.IsNullOrEmpty(txtShieldExe.Text.Trim()) && string.IsNullOrEmpty(txtShieldPath.Text.Trim()))
                {
                    MessageBox.Show("Nhập tên file .EXE (vd: kmspico.exe) hoặc đường dẫn thư mục cần khóa!", "Thông báo");
                    return;
                }
                FourLayerShieldManager.ApplyFourLayerBlock(txtShieldExe.Text.Trim(), txtShieldPath.Text.Trim(), "Khóa thủ công bởi Kỹ thuật viên");
                txtShieldExe.Text = "";
                txtShieldPath.Text = "";
                RefreshShieldRulesListView();
            };

            Button btnRmShield = new Button();
            btnRmShield.Text = "Gỡ khóa";
            btnRmShield.Location = new Point(845, 29);
            btnRmShield.Size = new Size(85, 29);
            btnRmShield.FlatStyle = FlatStyle.Flat;
            btnRmShield.FlatAppearance.BorderColor = CardBorder;
            btnRmShield.Click += delegate(object s, EventArgs e) { RemoveSelectedShieldRule(); };

            chkWatchdogStartup = new CheckBox();
            chkWatchdogStartup.Text = "Watchdog tự chạy cùng Windows";
            chkWatchdogStartup.Location = new Point(0, 66);
            chkWatchdogStartup.AutoSize = true;
            chkWatchdogStartup.CheckedChanged += delegate(object s, EventArgs e)
            {
                FourLayerShieldManager.SetWatchdogStartupTask(chkWatchdogStartup.Checked);
            };

            Button btnWinPeHive = new Button();
            btnWinPeHive.Text = SafeModeWinPeHelper.IsOfflineHiveMounted() ? "Gỡ Offline Hive WinPE" : "Nạp Offline Hive (WinPE)";
            btnWinPeHive.Location = new Point(260, 63);
            btnWinPeHive.Size = new Size(205, 28);
            btnWinPeHive.FlatStyle = FlatStyle.Flat;
            btnWinPeHive.FlatAppearance.BorderColor = CardBorder;
            btnWinPeHive.Click += async delegate(object s, EventArgs e)
            {
                if (SafeModeWinPeHelper.IsOfflineHiveMounted())
                {
                    SafeModeWinPeHelper.UnloadOfflineWindowsHives();
                    btnWinPeHive.Text = "Nạp Offline Hive (WinPE)";
                    MessageBox.Show("Đã gỡ an toàn Registry Offline.", "WinPE");
                }
                else
                {
                    string msg;
                    bool ok = SafeModeWinPeHelper.MountOfflineWindowsHives("", out msg);
                    MessageBox.Show(msg, ok ? "WinPE Offline Ready" : "Thông báo");
                    if (ok)
                    {
                        btnWinPeHive.Text = "Gỡ Offline Hive WinPE";
                        await ScanInstalledAppsAsync(false);
                    }
                }
            };

            Button btnRestoreNormalBoot = new Button();
            btnRestoreNormalBoot.Text = "Hủy cờ Safe Mode (Khôi phục Boot thường)";
            btnRestoreNormalBoot.Location = new Point(475, 63);
            btnRestoreNormalBoot.Size = new Size(290, 28);
            btnRestoreNormalBoot.FlatStyle = FlatStyle.Flat;
            btnRestoreNormalBoot.FlatAppearance.BorderColor = CardBorder;
            btnRestoreNormalBoot.Click += delegate(object s, EventArgs e)
            {
                SafeModeWinPeHelper.RestoreNormalBootFlag();
                MessageBox.Show("Đã đảm bảo cấu hình bcdedit ở chế độ Windows bình thường.", "Safe Mode Guard");
            };

            chkWpbtBlock = new CheckBox();
            chkWpbtBlock.Text = "Chặn BIOS / Hãng Mainboard tự cài lại phần mềm khi khởi động (WPBT DisableWpbtExecution=1)";
            chkWpbtBlock.Location = new Point(0, 94);
            chkWpbtBlock.AutoSize = true;
            chkWpbtBlock.Checked = SafeModeWinPeHelper.IsWpbtBlocked();
            chkWpbtBlock.CheckedChanged += delegate(object s, EventArgs e)
            {
                SafeModeWinPeHelper.SetWpbtBlock(chkWpbtBlock.Checked);
            };

            sTools.Controls.AddRange(new Control[]
            {
                lblS, lblExe, txtShieldExe, lblPth, txtShieldPath, btnAddShield, btnRmShield,
                chkWatchdogStartup, btnWinPeHive, btnRestoreNormalBoot, chkWpbtBlock
            });

            lvShieldRules = new ListView();
            lvShieldRules.Dock = DockStyle.Fill;
            lvShieldRules.View = View.Details;
            lvShieldRules.FullRowSelect = true;
            lvShieldRules.GridLines = true;
            lvShieldRules.Columns.Add("File thực thi (.EXE)", 175);
            lvShieldRules.Columns.Add("Đường dẫn chặn", 320);
            lvShieldRules.Columns.Add("4 Lớp Bảo vệ", 260);
            lvShieldRules.Columns.Add("Số lần chặn", 85);
            lvShieldRules.Columns.Add("Ngày tạo", 110);

            sCard.Controls.Add(lvShieldRules);
            sCard.Controls.Add(sTools);

            host.Controls.Add(sCard);
            host.Controls.Add(qCard);
        }

        // ======================== LOGIC HANDLERS ========================

        private async Task ScanInstalledAppsAsync(bool forceRefreshMft)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            SafeInvoke(delegate()
            {
                lblUninstStatus.Text = "Đang tải nhanh danh sách phần mềm (Win32, Store, Steam, Scoop, Bóng ma)...";
                lblMftStatusBadge.Text = "$MFT Cache: Đang chuẩn bị...";
            });

            // Phase 1 (< 0.3s): Hiện danh sách ứng dụng ngay lập tức không chờ $MFT
            HashSet<string> knownPaths = null;
            var fastApps = await Task.Run(new Func<List<InstalledAppEntry>>(delegate()
            {
                return MultiSourceAppScanner.ScanFastInitialApps(out knownPaths);
            }));

            installedAppsList = fastApps;
            SafeInvoke(delegate()
            {
                UpdateAppFilterPillStyles();
                RenderInstalledAppsList();
                int pupCnt = fastApps.Count(a => a.RiskScore >= 25);
                int ghostCnt = fastApps.Count(a => a.SourceType == "Registry Ghost");
                lblUninstStatus.Text = string.Format("Đã tải {0} phần mềm trong {1} ms ({2} PUP/Crack, {3} Bóng ma). Đang lập chỉ mục $MFT & xác thực nền...",
                    fastApps.Count, sw.ElapsedMilliseconds, pupCnt, ghostCnt);
                lblMftStatusBadge.Text = "$MFT Cache: Đang lập chỉ mục thư mục...";
            });

            // Phase 2 (Nền): Lập chỉ mục thư mục NTFS $MFT + tìm Portable mở rộng + kiểm tra chữ ký số cho app nghi ngờ
            MftSessionCache cacheOut = null;
            var enrichedCopy = new List<InstalledAppEntry>(fastApps);
            bool anyChanged = await Task.Run(new Func<bool>(delegate()
            {
                cacheOut = MftFastScanner.GetOrBuildCache(forceRefreshMft);
                return MultiSourceAppScanner.EnrichWithMftAndAuthenticode(enrichedCopy, knownPaths, cacheOut);
            }));

            mftSessionCache = cacheOut;
            if (anyChanged)
            {
                installedAppsList = MultiSourceAppScanner.SortAppsList(enrichedCopy);
            }

            sw.Stop();
            SafeInvoke(delegate()
            {
                if (mftSessionCache != null) lblMftStatusBadge.Text = mftSessionCache.SummaryText;
                if (anyChanged)
                {
                    UpdateAppFilterPillStyles();
                    RenderInstalledAppsList();
                }
                int pupCnt = installedAppsList.Count(a => a.RiskScore >= 25);
                int ghostCnt = installedAppsList.Count(a => a.SourceType == "Registry Ghost");
                lblUninstStatus.Text = string.Format("Hoàn tất ({0} ms): {1} phần mềm ({2} nghi ngờ PUP/Crack, {3} gói Bóng ma). Tích chọn để gỡ hoặc quét tàn dư.",
                    sw.ElapsedMilliseconds, installedAppsList.Count, pupCnt, ghostCnt);
            });
        }

        private void UpdateAppFilterPillStyles()
        {
            if (btnUninstAll == null) return;
            var map = new Dictionary<string, Tuple<Button, string, int>>();
            map["ALL"] = Tuple.Create(btnUninstAll, "Tất cả", installedAppsList.Count);
            map["MAINBOARD"] = Tuple.Create(btnUninstMainboard, "App Mainboard", installedAppsList.Count(a => a.IsMainboardBloatware));
            map["PUP"] = Tuple.Create(btnUninstPup, "PUP/Crack", installedAppsList.Count(a => a.RiskScore >= 25));
            map["WIN32"] = Tuple.Create(btnUninstWin32, "Win32", installedAppsList.Count(a => a.SourceType == "Win32" || a.SourceType == "WinPE Offline"));
            map["APPX"] = Tuple.Create(btnUninstAppx, "Store/AppX", installedAppsList.Count(a => a.SourceType == "Store/AppX"));
            map["STEAM"] = Tuple.Create(btnUninstSteam, "Steam/Scoop", installedAppsList.Count(a => a.SourceType == "Steam" || a.SourceType == "Scoop"));
            map["PORTABLE"] = Tuple.Create(btnUninstPortable, "Portable", installedAppsList.Count(a => a.SourceType == "Portable"));
            map["GHOST"] = Tuple.Create(btnUninstGhost, "Bóng ma", installedAppsList.Count(a => a.SourceType == "Registry Ghost"));

            foreach (var kv in map)
            {
                Button b = kv.Value.Item1;
                b.Text = string.Format("{0} ({1})", kv.Value.Item2, kv.Value.Item3);
                bool active = (currentAppFilterMode == kv.Key);
                b.BackColor = active
                    ? (kv.Key == "PUP" ? Color.FromArgb(220, 38, 38) : (kv.Key == "MAINBOARD" ? Color.FromArgb(217, 119, 6) : PrimaryColor))
                    : (isDarkMode ? Color.FromArgb(30, 41, 59) : Color.FromArgb(241, 245, 249));
                b.ForeColor = active ? Color.White : TextPrimary;
            }
        }

        private void RenderInstalledAppsList()
        {
            if (lvInstalledApps == null) return;
            lvInstalledApps.BeginUpdate();
            lvInstalledApps.Items.Clear();
            string kw = (txtUninstSearch != null ? txtUninstSearch.Text.Trim() : "").ToLower();

            foreach (var app in installedAppsList)
            {
                if (currentAppFilterMode == "MAINBOARD" && !app.IsMainboardBloatware) continue;
                if (currentAppFilterMode == "PUP" && app.RiskScore < 25) continue;
                if (currentAppFilterMode == "WIN32" && app.SourceType != "Win32" && app.SourceType != "WinPE Offline") continue;
                if (currentAppFilterMode == "APPX" && app.SourceType != "Store/AppX") continue;
                if (currentAppFilterMode == "STEAM" && app.SourceType != "Steam" && app.SourceType != "Scoop") continue;
                if (currentAppFilterMode == "PORTABLE" && app.SourceType != "Portable") continue;
                if (currentAppFilterMode == "GHOST" && app.SourceType != "Registry Ghost") continue;

                if (!string.IsNullOrEmpty(kw))
                {
                    bool hit = (app.Name ?? "").ToLower().Contains(kw) ||
                               (app.Publisher ?? "").ToLower().Contains(kw) ||
                               (app.InstallLocation ?? "").ToLower().Contains(kw);
                    if (!hit) continue;
                }

                var lvi = new ListViewItem("");
                lvi.SubItems.Add(app.Name);
                lvi.SubItems.Add(app.SourceType);
                lvi.SubItems.Add(app.RiskScore > 0 ? (app.RiskLevel + " (" + app.RiskScore + ")") : "An toàn");
                lvi.SubItems.Add(string.IsNullOrEmpty(app.Version) ? "-" : app.Version);
                lvi.SubItems.Add(app.EstimatedSizeKB > 0 ? UninstallerUtil.FormatBytes(app.EstimatedSizeKB * 1024L) : "-");
                string locDisp = app.HasUninstallTemplate ? ("[Có Bản khuôn] " + app.InstallLocation) : app.InstallLocation;
                if (!string.IsNullOrEmpty(app.RiskReason)) locDisp += " | " + app.RiskReason;
                lvi.SubItems.Add(locDisp);
                lvi.Tag = app;

                if (app.RiskScore >= 60) lvi.ForeColor = isDarkMode ? Color.FromArgb(248, 113, 113) : Color.FromArgb(220, 38, 38);
                else if (app.RiskScore >= 25 || app.SourceType == "Registry Ghost") lvi.ForeColor = isDarkMode ? Color.FromArgb(251, 191, 36) : Color.FromArgb(180, 83, 9);
                else lvi.ForeColor = TextPrimary;

                lvInstalledApps.Items.Add(lvi);
            }
            if (appSortCol >= 0)
            {
                lvInstalledApps.ListViewItemSorter = new InstalledAppComparer(appSortCol, appSortAsc);
                lvInstalledApps.Sort();
            }
            else
            {
                lvInstalledApps.ListViewItemSorter = null;
            }
            lvInstalledApps.EndUpdate();
        }

        private void OnInstalledAppsColumnClick(object sender, ColumnClickEventArgs e)
        {
            if (e.Column < 0 || e.Column >= AppColBaseNames.Length) return;
            if (appSortCol == e.Column) appSortAsc = !appSortAsc;
            else { appSortCol = e.Column; appSortAsc = true; }

            UpdateColumnSortArrows(lvInstalledApps, AppColBaseNames, appSortCol, appSortAsc);
            lvInstalledApps.ListViewItemSorter = new InstalledAppComparer(appSortCol, appSortAsc);
            lvInstalledApps.Sort();
        }

        private void OnRemnantsColumnClick(object sender, ColumnClickEventArgs e)
        {
            if (e.Column < 0 || e.Column >= RemColBaseNames.Length) return;
            if (remSortCol == e.Column) remSortAsc = !remSortAsc;
            else { remSortCol = e.Column; remSortAsc = true; }

            UpdateColumnSortArrows(lvRemnants, RemColBaseNames, remSortCol, remSortAsc);
            lvRemnants.ListViewItemSorter = new RemnantItemComparer(remSortCol, remSortAsc);
            lvRemnants.Sort();
        }

        private static void UpdateColumnSortArrows(ListView lv, string[] baseNames, int sortCol, bool asc)
        {
            if (lv == null) return;
            for (int i = 0; i < baseNames.Length && i < lv.Columns.Count; i++)
            {
                if (i == 0) { lv.Columns[i].Text = ""; continue; }
                lv.Columns[i].Text = (i == sortCol) ? (baseNames[i] + (asc ? " ▲" : " ▼")) : baseNames[i];
            }
        }

        private sealed class InstalledAppComparer : System.Collections.IComparer
        {
            private readonly int _col;
            private readonly bool _asc;
            public InstalledAppComparer(int col, bool asc) { _col = col; _asc = asc; }

            public int Compare(object x, object y)
            {
                var lx = x as ListViewItem;
                var ly = y as ListViewItem;
                var ax = lx != null ? lx.Tag as InstalledAppEntry : null;
                var ay = ly != null ? ly.Tag as InstalledAppEntry : null;
                if (ax == null || ay == null) return 0;

                int cmp = 0;
                if (_col == 0) cmp = lx.Checked.CompareTo(ly.Checked);
                else if (_col == 1) cmp = string.Compare(ax.Name ?? "", ay.Name ?? "", StringComparison.CurrentCultureIgnoreCase);
                else if (_col == 2) cmp = string.Compare(ax.SourceType ?? "", ay.SourceType ?? "", StringComparison.CurrentCultureIgnoreCase);
                else if (_col == 3) cmp = ax.RiskScore.CompareTo(ay.RiskScore);
                else if (_col == 4) cmp = string.Compare(ax.Version ?? "", ay.Version ?? "", StringComparison.OrdinalIgnoreCase);
                else if (_col == 5) cmp = ax.EstimatedSizeKB.CompareTo(ay.EstimatedSizeKB);
                else if (_col == 6) cmp = string.Compare(ax.InstallLocation ?? "", ay.InstallLocation ?? "", StringComparison.CurrentCultureIgnoreCase);

                if (cmp == 0) cmp = string.Compare(ax.Name ?? "", ay.Name ?? "", StringComparison.CurrentCultureIgnoreCase);
                return _asc ? cmp : -cmp;
            }
        }

        private sealed class RemnantItemComparer : System.Collections.IComparer
        {
            private readonly int _col;
            private readonly bool _asc;
            public RemnantItemComparer(int col, bool asc) { _col = col; _asc = asc; }

            public int Compare(object x, object y)
            {
                var lx = x as ListViewItem;
                var ly = y as ListViewItem;
                var rx = lx != null ? lx.Tag as RemnantItem : null;
                var ry = ly != null ? ly.Tag as RemnantItem : null;
                if (rx == null || ry == null) return 0;

                int cmp = 0;
                if (_col == 0) cmp = lx.Checked.CompareTo(ly.Checked);
                else if (_col == 1) cmp = string.Compare(rx.Kind ?? "", ry.Kind ?? "", StringComparison.CurrentCultureIgnoreCase);
                else if (_col == 2) cmp = rx.ConfidenceScore.CompareTo(ry.ConfidenceScore);
                else if (_col == 3) cmp = rx.SizeBytes.CompareTo(ry.SizeBytes);
                else if (_col == 4) cmp = string.Compare(rx.Path ?? "", ry.Path ?? "", StringComparison.CurrentCultureIgnoreCase);

                if (cmp == 0) cmp = string.Compare(rx.Path ?? "", ry.Path ?? "", StringComparison.CurrentCultureIgnoreCase);
                return _asc ? cmp : -cmp;
            }
        }

        private List<InstalledAppEntry> GetSelectedAppsForAction()
        {
            var res = new List<InstalledAppEntry>();
            foreach (ListViewItem lvi in lvInstalledApps.Items)
            {
                if (lvi.Checked && lvi.Tag is InstalledAppEntry) res.Add((InstalledAppEntry)lvi.Tag);
            }
            if (res.Count == 0 && lvInstalledApps.SelectedItems.Count > 0 && lvInstalledApps.SelectedItems[0].Tag is InstalledAppEntry)
            {
                res.Add((InstalledAppEntry)lvInstalledApps.SelectedItems[0].Tag);
            }
            return res;
        }

        private async Task PreviewRemnantsOfSelectedAsync()
        {
            var targets = GetSelectedAppsForAction();
            if (targets.Count == 0)
            {
                MessageBox.Show("Hãy chọn hoặc tích ít nhất 1 phần mềm!", "Thông báo");
                return;
            }
            lblUninstStatus.Text = "Đang quét tàn dư File, Registry, Service, Task cho " + targets[0].Name + "...";
            var found = await Task.Run(new Func<List<RemnantItem>>(delegate()
            {
                var all = new List<RemnantItem>();
                foreach (var app in targets) all.AddRange(InstallMonitorEngine.ScanRemnantsForApp(app, mftSessionCache));
                return all;
            }));

            currentRemnantsList = found;
            lastUninstallSummary = new UninstallSessionSummary
            {
                TargetAppName = string.Join(", ", targets.Select(a => a.Name).ToArray()),
                ModeUsed = "Preview Tàn dư"
            };
            RenderRemnantsList();
            SwitchUninstSubTab(1);
        }

        private async Task RunUninstallWorkflowAsync(bool forceBusterMode)
        {
            var targets = GetSelectedAppsForAction();
            if (targets.Count == 0)
            {
                MessageBox.Show("Vui lòng tích chọn ít nhất 1 phần mềm cần gỡ!", "Thông báo");
                return;
            }

            string names = string.Join(", ", targets.Select(a => a.Name).ToArray());
            string ask = forceBusterMode
                ? string.Format("Chế độ CƯỠNG BỨC DIỆT (Crapware Buster) cho:\n{0}\n\nHệ thống sẽ diệt tiến trình, gỡ Service/Driver nhân, xóa Task, mở khóa ACL và quét toàn bộ tàn dư.\nTiếp tục?", names)
                : string.Format("Chạy trình gỡ chuẩn của hãng cho {0}, sau đó tự động quét sạch tàn dư còn sót?", names);

            if (MessageBox.Show(ask, "Xác nhận gỡ bỏ", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            var summary = new UninstallSessionSummary
            {
                TargetAppName = names,
                ModeUsed = forceBusterMode ? "Crapware Buster (Cưỡng bức)" : "Gỡ chuẩn + Quét tàn dư",
                StartedAt = DateTime.Now
            };

            lblUninstStatus.Text = "Đang xử lý gỡ bỏ: " + names + "...";

            var remnants = await Task.Run(new Func<List<RemnantItem>>(delegate()
            {
                var allRem = new List<RemnantItem>();
                foreach (var app in targets)
                {
                    if (forceBusterMode)
                    {
                        summary.ProcessesKilled += CrapwareBuster.KillProcessesRelatedToApp(app, null);
                        if (!string.IsNullOrEmpty(app.InstallLocation) && Directory.Exists(app.InstallLocation))
                            CrapwareBuster.ForceTakeOwnershipAndGrantAcl(app.InstallLocation);
                    }

                    if (!forceBusterMode)
                    {
                        RunNativeUninstallerIfPossible(app);
                    }
                    else if (app.SourceType == "Store/AppX" && !string.IsNullOrEmpty(app.PackageFullName))
                    {
                        int c;
                        UninstallerUtil.RunProcessCapture("powershell.exe", "-NoProfile -Command \"Remove-AppxPackage -Package '" + app.PackageFullName + "'\"", 15000, out c);
                    }

                    allRem.AddRange(InstallMonitorEngine.ScanRemnantsForApp(app, mftSessionCache));
                }

                // Quét kèm Hijack nếu ở chế độ Crapware Buster
                if (forceBusterMode)
                {
                    allRem.AddRange(HijackAndPersistenceCleaner.ScanHijacksAndPersistence());
                }
                return allRem;
            }));

            lastUninstallSummary = summary;
            currentRemnantsList = remnants;
            RenderRemnantsList();
            SwitchUninstSubTab(1);
            lblUninstStatus.Text = string.Format("Đã chuyển {0} mục tàn dư sang Tab 2 Preview. Kiểm tra và bấm Cách ly / Xóa!", remnants.Count);
        }

        private void RunNativeUninstallerIfPossible(InstalledAppEntry app)
        {
            if (app == null) return;
            try
            {
                if (app.SourceType == "Store/AppX" && !string.IsNullOrEmpty(app.PackageFullName))
                {
                    int c;
                    UninstallerUtil.RunProcessCapture("powershell.exe", "-NoProfile -Command \"Remove-AppxPackage -Package '" + app.PackageFullName + "'\"", 15000, out c);
                }
                else if (app.SourceType == "Scoop")
                {
                    int c;
                    UninstallerUtil.RunProcessCapture("cmd.exe", "/c scoop uninstall " + app.Name, 15000, out c);
                }
                else if (!string.IsNullOrEmpty(app.QuietUninstallString) || !string.IsNullOrEmpty(app.UninstallString))
                {
                    string cmd = !string.IsNullOrEmpty(app.QuietUninstallString) ? app.QuietUninstallString : app.UninstallString;
                    var psi = new ProcessStartInfo("cmd.exe", "/c " + cmd);
                    psi.UseShellExecute = true;
                    using (var p = Process.Start(psi))
                    {
                        if (p != null) p.WaitForExit(45000);
                    }
                }
            }
            catch { }
        }

        private async Task CleanMainboardBloatwareAsync()
        {
            if (installedAppsList.Count == 0) await ScanInstalledAppsAsync(false);

            var mbApps = installedAppsList.Where(a => a.IsMainboardBloatware).ToList();
            if (mbApps.Count == 0)
            {
                currentAppFilterMode = "MAINBOARD";
                UpdateAppFilterPillStyles();
                RenderInstalledAppsList();

                if (!SafeModeWinPeHelper.IsWpbtBlocked())
                {
                    if (MessageBox.Show("Không phát hiện phần mềm rác từ hãng Mainboard (ASUS Armoury Crate / Gigabyte GCC / MSI Center / ASRock...) nào đang cài.\n\nBạn có muốn bật lá chắn chặn BIOS/Main tự động cài lại app qua WPBT (DisableWpbtExecution=1) không?",
                        "App hãng Mainboard", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    {
                        SafeModeWinPeHelper.SetWpbtBlock(true);
                        if (chkWpbtBlock != null) chkWpbtBlock.Checked = true;
                        MessageBox.Show("Đã bật chặn BIOS WPBT tự cài lại phần mềm hãng Mainboard!", "Thành công");
                    }
                }
                else
                {
                    MessageBox.Show("Máy sạch 100% App rác hãng Mainboard và đã bật sẵn chặn cài lại qua BIOS (WPBT).", "App hãng Mainboard");
                }
                return;
            }

            string names = string.Join("\n- ", mbApps.Select(a => a.Name).ToArray());
            if (MessageBox.Show(string.Format("Phát hiện {0} app / service hãng Mainboard:\n- {1}\n\nTiến hành Cưỡng bức diệt tiến trình, xóa Service/Driver RGB & quét tàn dư (kèm tùy chọn chặn BIOS tự cài lại WPBT)?", mbApps.Count, names),
                "Gỡ sạch App hãng Mainboard", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;

            var summary = new UninstallSessionSummary
            {
                TargetAppName = "App hãng Mainboard (" + string.Join(", ", mbApps.Select(a => a.Name).Take(3).ToArray()) + ")",
                ModeUsed = "Mainboard Bloatware Buster",
                StartedAt = DateTime.Now
            };

            lblUninstStatus.Text = "Đang diệt tiến trình, Service/Driver hãng Mainboard & quét tàn dư...";

            var remnants = await Task.Run(new Func<List<RemnantItem>>(delegate()
            {
                var allRem = new List<RemnantItem>();
                foreach (var app in mbApps)
                {
                    summary.ProcessesKilled += CrapwareBuster.KillProcessesRelatedToApp(app, null);
                    if (!string.IsNullOrEmpty(app.InstallLocation) && Directory.Exists(app.InstallLocation))
                        CrapwareBuster.ForceTakeOwnershipAndGrantAcl(app.InstallLocation);
                    allRem.AddRange(InstallMonitorEngine.ScanRemnantsForApp(app, mftSessionCache));
                }
                return allRem;
            }));

            // Bật chặn WPBT luôn để Mainboard không tự cài lại ở lần khởi động sau
            SafeModeWinPeHelper.SetWpbtBlock(true);
            SafeInvoke(delegate() { if (chkWpbtBlock != null) chkWpbtBlock.Checked = true; });

            lastUninstallSummary = summary;
            currentRemnantsList = remnants;
            RenderRemnantsList();
            SwitchUninstSubTab(1);
            lblUninstStatus.Text = string.Format("Đã quét {0} dấu vết App Mainboard & bật chặn BIOS WPBT. Kiểm tra Preview rồi bấm Cách ly / Xóa!", remnants.Count);
        }

        private async Task ScanOrphanRemnantsAsync()
        {
            if (installedAppsList.Count == 0) await ScanInstalledAppsAsync(false);
            lblUninstStatus.Text = "Đang quét thư mục tàn dư mồ côi...";
            var orphans = await Task.Run(new Func<List<RemnantItem>>(delegate()
            {
                return InstallMonitorEngine.ScanOrphanRemnants(installedAppsList);
            }));

            currentRemnantsList = orphans;
            lastUninstallSummary = new UninstallSessionSummary
            {
                TargetAppName = "Quét Tàn dư Mồ côi toàn hệ thống",
                ModeUsed = "Orphan Scanner"
            };
            RenderRemnantsList();
            SwitchUninstSubTab(1);
        }

        private async Task ScanHijacksOnlyAsync()
        {
            lblUninstStatus.Text = "Đang quét Shortcut Hijack, Browser Policy, Hosts, Proxy, WMI Persistence & Defender Tamper...";
            var hijacks = await Task.Run(new Func<List<RemnantItem>>(delegate()
            {
                return HijackAndPersistenceCleaner.ScanHijacksAndPersistence();
            }));

            currentRemnantsList = hijacks;
            lastUninstallSummary = new UninstallSessionSummary
            {
                TargetAppName = "Quét Hijack Trình duyệt, WMI & Hosts/Proxy",
                ModeUsed = "Hijack & Persistence Scanner"
            };
            RenderRemnantsList();
            SwitchUninstSubTab(1);
        }

        private void RenderRemnantsList()
        {
            if (lvRemnants == null) return;
            lvRemnants.BeginUpdate();
            lvRemnants.Items.Clear();

            int shown = 0;
            long totalBytes = 0;
            foreach (var r in currentRemnantsList)
            {
                if (currentRemnantFilterMode == "HIGH" && r.ConfidenceScore < 85) continue;
                if (currentRemnantFilterMode == "MED" && r.ConfidenceScore < 55) continue;

                var lvi = new ListViewItem("");
                lvi.SubItems.Add(r.Kind);
                lvi.SubItems.Add(r.ConfidenceLabel);
                lvi.SubItems.Add(r.SizeBytes > 0 ? UninstallerUtil.FormatBytes(r.SizeBytes) : "-");
                lvi.SubItems.Add(r.Path + (string.IsNullOrEmpty(r.Detail) ? "" : ("  [" + r.Detail + "]")));
                lvi.Checked = r.Checked;
                lvi.Tag = r;

                if (r.IsLocked || r.Kind == "Driver" || r.Kind == "WmiPersistence")
                    lvi.ForeColor = isDarkMode ? Color.FromArgb(248, 113, 113) : Color.FromArgb(220, 38, 38);
                else if (r.ConfidenceScore >= 85)
                    lvi.ForeColor = isDarkMode ? Color.FromArgb(56, 189, 248) : Color.FromArgb(2, 132, 199);
                else
                    lvi.ForeColor = TextPrimary;

                lvRemnants.Items.Add(lvi);
                shown++;
                if (r.Checked) totalBytes += r.SizeBytes;
            }
            if (remSortCol >= 0)
            {
                lvRemnants.ListViewItemSorter = new RemnantItemComparer(remSortCol, remSortAsc);
                lvRemnants.Sort();
            }
            else
            {
                lvRemnants.ListViewItemSorter = null;
            }
            lvRemnants.EndUpdate();

            if (uninstSubBtns != null && uninstSubBtns.Length > 1)
                uninstSubBtns[1].Text = string.Format("2. Preview Tàn dư ({0})", currentRemnantsList.Count);
            lblRemnantSummary.Text = string.Format("Đang hiển thị {0}/{1} mục tàn dư | Dự kiến giải phóng: {2}", shown, currentRemnantsList.Count, UninstallerUtil.FormatBytes(totalBytes));
        }

        private async Task ExecuteRemnantCleanupAsync(bool permanentDelete)
        {
            var selected = currentRemnantsList.Where(r => r.Checked).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Chưa tích chọn mục tàn dư nào để xử lý!", "Thông báo");
                return;
            }

            if (permanentDelete)
            {
                if (MessageBox.Show(string.Format("Xóa VĨNH VIỄN {0} mục đã chọn (không thể hoàn tác)?", selected.Count),
                    "Xác nhận xóa vĩnh viễn", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }

            lblRemnantSummary.Text = "Đang xử lý dọn dẹp tàn dư...";
            int okCnt = 0, failCnt = 0;
            long freed = 0;
            List<RemnantItem> stubborn = null;

            await Task.Run(new Action(delegate()
            {
                QuarantineManager.QuarantineItems(
                    string.IsNullOrEmpty(lastUninstallSummary.TargetAppName) ? "Cleanup" : lastUninstallSummary.TargetAppName,
                    lastUninstallSummary.ModeUsed,
                    selected,
                    permanentDelete,
                    out okCnt,
                    out failCnt,
                    out freed,
                    out stubborn);
            }));

            lastUninstallSummary.FinishedAt = DateTime.Now;
            if (permanentDelete) lastUninstallSummary.RemnantsDeleted += okCnt;
            else lastUninstallSummary.RemnantsQuarantined += okCnt;
            lastUninstallSummary.ServicesRemoved += selected.Count(x => (x.Kind == "Service" || x.Kind == "Driver") && (stubborn == null || !stubborn.Contains(x)));
            lastUninstallSummary.TasksRemoved += selected.Count(x => x.Kind == "ScheduledTask" && (stubborn == null || !stubborn.Contains(x)));
            lastUninstallSummary.HijacksCleaned += selected.Count(x => (x.Kind == "ShortcutHijack" || x.Kind == "BrowserPolicy" || x.Kind == "HostsProxy" || x.Kind == "WmiPersistence") && (stubborn == null || !stubborn.Contains(x)));
            lastUninstallSummary.BytesFreed += freed;
            lastUninstallSummary.PostCheckStatus = HijackAndPersistenceCleaner.RunPostUninstallIntegrityCheck();

            if (stubborn != null && stubborn.Count > 0)
            {
                currentRemnantsList = stubborn;
                RenderRemnantsList();
                if (MessageBox.Show(string.Format("Đã dọn {0} mục ({1}). Còn {2} mục đang bị hệ thống/Driver khóa cứng.\nBạn có muốn khởi động lại vào Safe Mode để diệt sạch và tự quay lại Windows bình thường không?",
                    okCnt, UninstallerUtil.FormatBytes(freed), stubborn.Count),
                    "Phát hiện mục bị khóa cứng", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    var paths = stubborn.Where(x => x.Kind == "File" || x.Kind == "Folder").Select(x => x.Path).ToList();
                    var regs = stubborn.Where(x => x.Kind == "RegistryKey").Select(x => x.Path).ToList();
                    var svcs = stubborn.Where(x => x.Kind == "Service" || x.Kind == "Driver").Select(x => x.Path).ToList();
                    string msg;
                    if (!SafeModeWinPeHelper.QueueForSafeModeAndReboot(lastUninstallSummary.TargetAppName, paths, regs, svcs, out msg))
                        MessageBox.Show(msg, "Lỗi Safe Mode");
                }
            }
            else
            {
                currentRemnantsList = currentRemnantsList.Where(r => !r.Checked).ToList();
                RenderRemnantsList();
                RefreshQuarantineListView();
                MessageBox.Show(string.Format("Hoàn tất! Đã xử lý {0} mục, giải phóng {1}.\nHậu kiểm: {2}",
                    okCnt, UninstallerUtil.FormatBytes(freed), lastUninstallSummary.PostCheckStatus),
                    "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void OpenSelectedRemnantLocation()
        {
            if (lvRemnants.SelectedItems.Count == 0) return;
            var r = lvRemnants.SelectedItems[0].Tag as RemnantItem;
            if (r == null) return;

            try
            {
                if (r.Kind == "RegistryKey" || r.Kind == "RegistryValue")
                {
                    string keyOnly = r.Path.Contains("|") ? r.Path.Substring(0, r.Path.IndexOf('|')) : r.Path;
                    string fullKey = keyOnly.Replace("HKLM\\", "HKEY_LOCAL_MACHINE\\").Replace("HKCU\\", "HKEY_CURRENT_USER\\");
                    Registry.SetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Applets\Regedit", "LastKey", "Computer\\" + fullKey);
                    foreach (var p in Process.GetProcessesByName("regedit")) { try { p.Kill(); } catch { } }
                    Process.Start("regedit.exe");
                }
                else if (r.Kind == "Service" || r.Kind == "Driver")
                {
                    Registry.SetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Applets\Regedit", "LastKey",
                        @"Computer\HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + r.Path);
                    foreach (var p in Process.GetProcessesByName("regedit")) { try { p.Kill(); } catch { } }
                    Process.Start("regedit.exe");
                }
                else if (File.Exists(r.Path) || Directory.Exists(r.Path))
                {
                    Process.Start("explorer.exe", "/select,\"" + r.Path + "\"");
                }
            }
            catch (Exception ex) { MessageBox.Show("Không thể mở vị trí: " + ex.Message, "Thông báo"); }
        }

        private void CheckFileLocksForRemnants()
        {
            int lockedCnt = 0;
            foreach (var r in currentRemnantsList)
            {
                if (r.Kind == "File" || r.Kind == "Folder")
                {
                    List<int> pids;
                    var procs = RestartManagerHelper.FindLockingProcesses(r.Path, out pids);
                    if (procs.Count > 0)
                    {
                        r.IsLocked = true;
                        r.LockingProcesses = string.Join(", ", procs.ToArray());
                        if (!r.Detail.Contains("Đang bị khóa")) r.Detail += " [Đang bị khóa: " + r.LockingProcesses + "]";
                        lockedCnt++;
                    }
                }
            }
            RenderRemnantsList();
            MessageBox.Show(lockedCnt > 0
                ? string.Format("Phát hiện {0} mục đang có tiến trình giữ khóa (được tô đỏ).", lockedCnt)
                : "Không phát hiện file nào đang bị khóa cứng.", "Kiểm tra Handle Lock");
        }

        private void BlockSelectedAppWith4LayerShield()
        {
            var targets = GetSelectedAppsForAction();
            if (targets.Count == 0) { MessageBox.Show("Chọn ít nhất 1 app để kích hoạt Lá chắn 4 lớp!", "Thông báo"); return; }
            foreach (var app in targets)
            {
                string exe = string.IsNullOrEmpty(app.ExecutablePath) ? "" : Path.GetFileName(app.ExecutablePath);
                FourLayerShieldManager.ApplyFourLayerBlock(exe, app.InstallLocation, app.Name);
            }
            RefreshShieldRulesListView();
            SwitchUninstSubTab(3);
            MessageBox.Show("Đã kích hoạt Lá chắn 4 lớp (IFEO + SRP + NTFS Deny + Watchdog) cho " + targets.Count + " ứng dụng!", "Lá chắn 4 lớp");
        }

        private void QueueSelectedAppToSafeMode()
        {
            var targets = GetSelectedAppsForAction();
            if (targets.Count == 0) { MessageBox.Show("Chọn ít nhất 1 ứng dụng cứng đầu để xử lý qua Safe Mode!", "Thông báo"); return; }
            if (MessageBox.Show("Máy tính sẽ khởi động lại vào Safe Mode, tự động diệt Service/Driver/File khóa rồi tự quay lại Windows bình thường.\nBạn muốn thực hiện ngay?",
                "Xác nhận Safe Mode Auto-Clean", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            var paths = new List<string>();
            var regs = new List<string>();
            var svcs = new List<string>();
            foreach (var app in targets)
            {
                foreach (var r in InstallMonitorEngine.ScanRemnantsForApp(app, mftSessionCache))
                {
                    if (r.Kind == "File" || r.Kind == "Folder") paths.Add(r.Path);
                    else if (r.Kind == "RegistryKey") regs.Add(r.Path);
                    else if (r.Kind == "Service" || r.Kind == "Driver") svcs.Add(r.Path);
                }
            }
            string msg;
            if (!SafeModeWinPeHelper.QueueForSafeModeAndReboot(targets[0].Name, paths, regs, svcs, out msg))
                MessageBox.Show(msg, "Lỗi");
        }

        private void StartInstallMonitoring()
        {
            string installer = txtMonInstallerPath.Text.Trim();
            if (string.IsNullOrEmpty(installer) || !File.Exists(installer))
            {
                MessageBox.Show("Vui lòng chọn file bộ cài (.exe / .msi) hợp lệ!", "Thông báo");
                return;
            }
            txtMonLog.Clear();
            activeMonitorSession = new InstallMonitorSession();
            bool ok = activeMonitorSession.StartInstaller(installer, chkMonPreferEtw.Checked, delegate(string line)
            {
                SafeInvoke(delegate()
                {
                    if (txtMonLog.TextLength < 25000) txtMonLog.AppendText(line + "\r\n");
                });
            });
            if (!ok)
            {
                MessageBox.Show("Không thể khởi chạy bộ cài!", "Lỗi");
                return;
            }
            btnStartMonitor.Enabled = false;
            btnStopMonitor.Enabled = true;

            if (monitorPollTimer == null)
            {
                monitorPollTimer = new Timer();
                monitorPollTimer.Interval = 1500;
                monitorPollTimer.Tick += delegate(object s, EventArgs e)
                {
                    if (activeMonitorSession != null && activeMonitorSession.IsRunning)
                        activeMonitorSession.RefreshTrackedChildProcesses();
                };
            }
            monitorPollTimer.Start();
        }

        private void StopInstallMonitoring()
        {
            if (monitorPollTimer != null) monitorPollTimer.Stop();
            if (activeMonitorSession == null) return;

            List<RemnantItem> captured;
            var tpl = activeMonitorSession.StopAndBuildTemplate(txtMonAppName.Text.Trim(), out captured);
            activeMonitorSession = null;

            btnStartMonitor.Enabled = true;
            btnStopMonitor.Enabled = false;
            RefreshTemplatesListView();
            txtMonLog.AppendText(string.Format("\r\n[XONG] Đã lưu Bản khuôn \"{0}\" ({1} dấu vết).\r\n", tpl.AppNamePattern, captured.Count));

            if (captured.Count > 0)
            {
                currentRemnantsList = captured;
                lastUninstallSummary = new UninstallSessionSummary { TargetAppName = tpl.AppNamePattern, ModeUsed = tpl.Source };
                RenderRemnantsList();
            }
        }

        private void RefreshTemplatesListView()
        {
            if (lvTemplates == null) return;
            lvTemplates.BeginUpdate();
            lvTemplates.Items.Clear();
            foreach (var t in InstallMonitorEngine.LoadAllTemplates())
            {
                var lvi = new ListViewItem(t.AppNamePattern);
                lvi.SubItems.Add(string.IsNullOrEmpty(t.PublisherPattern) ? "-" : t.PublisherPattern);
                lvi.SubItems.Add(t.Source);
                lvi.SubItems.Add(string.Format("{0} thư mục | {1} reg | {2} svc", t.FolderPatterns.Count, t.RegistryKeys.Count, t.ServiceNames.Count));
                lvi.SubItems.Add(t.CreatedAt);
                lvi.Tag = t;
                lvTemplates.Items.Add(lvi);
            }
            lvTemplates.EndUpdate();
        }

        private void ApplySelectedTemplateToPreview()
        {
            if (lvTemplates.SelectedItems.Count == 0) { MessageBox.Show("Chọn 1 Bản khuôn ở danh sách!", "Thông báo"); return; }
            var tpl = lvTemplates.SelectedItems[0].Tag as UninstallTemplate;
            if (tpl == null) return;
            var fakeApp = new InstalledAppEntry { Name = tpl.AppNamePattern, Publisher = tpl.PublisherPattern };
            currentRemnantsList = InstallMonitorEngine.ScanRemnantsForApp(fakeApp, mftSessionCache);
            lastUninstallSummary = new UninstallSessionSummary { TargetAppName = tpl.AppNamePattern, ModeUsed = "Bản khuôn gỡ nhanh 1-Click" };
            RenderRemnantsList();
            SwitchUninstSubTab(1);
        }

        private void RefreshQuarantineListView()
        {
            if (lvQuarantine == null) return;
            lvQuarantine.BeginUpdate();
            lvQuarantine.Items.Clear();
            foreach (var b in QuarantineManager.LoadAllBatches())
            {
                var lvi = new ListViewItem(b.Timestamp);
                lvi.SubItems.Add(b.AppName);
                lvi.SubItems.Add(b.Items.Count.ToString());
                lvi.SubItems.Add(UninstallerUtil.FormatBytes(b.TotalSizeBytes));
                lvi.SubItems.Add(b.Reason);
                lvi.Tag = b;
                lvQuarantine.Items.Add(lvi);
            }
            lvQuarantine.EndUpdate();
        }

        private void RestoreSelectedQuarantineBatch()
        {
            if (lvQuarantine.SelectedItems.Count == 0) return;
            var b = lvQuarantine.SelectedItems[0].Tag as QuarantineBatch;
            if (b == null) return;
            int cnt;
            bool ok = QuarantineManager.RestoreBatch(b, out cnt);
            RefreshQuarantineListView();
            MessageBox.Show(ok ? ("Đã khôi phục thành công " + cnt + " mục!") : "Không thể khôi phục hoàn toàn lô này.", "Khôi phục Cách ly");
        }

        private void DeleteSelectedQuarantineBatch()
        {
            if (lvQuarantine.SelectedItems.Count == 0) return;
            var b = lvQuarantine.SelectedItems[0].Tag as QuarantineBatch;
            if (b == null) return;
            if (MessageBox.Show("Xóa vĩnh viễn lô cách ly của \"" + b.AppName + "\"?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            QuarantineManager.DeleteBatchPermanently(b);
            RefreshQuarantineListView();
        }

        private void RefreshShieldRulesListView()
        {
            if (lvShieldRules == null) return;
            lvShieldRules.BeginUpdate();
            lvShieldRules.Items.Clear();
            foreach (var r in FourLayerShieldManager.LoadRules())
            {
                var lvi = new ListViewItem(string.IsNullOrEmpty(r.ExeName) ? "-" : r.ExeName);
                lvi.SubItems.Add(string.IsNullOrEmpty(r.TargetPath) ? "-" : r.TargetPath);
                lvi.SubItems.Add(string.Format("IFEO:{0} | SRP:{1} | NTFS:{2} | WD:{3}",
                    r.LayerIfeo ? "ON" : "OFF", r.LayerSrp ? "ON" : "OFF", r.LayerNtfs ? "ON" : "OFF", r.LayerWatchdog ? "ON" : "OFF"));
                lvi.SubItems.Add(r.BlockedHits.ToString());
                lvi.SubItems.Add(r.CreatedAt);
                lvi.Tag = r;
                lvShieldRules.Items.Add(lvi);
            }
            lvShieldRules.EndUpdate();
        }

        private void RemoveSelectedShieldRule()
        {
            if (lvShieldRules.SelectedItems.Count == 0) return;
            var r = lvShieldRules.SelectedItems[0].Tag as ShieldRule;
            if (r == null) return;
            FourLayerShieldManager.RemoveFourLayerBlock(r.RuleId);
            RefreshShieldRulesListView();
        }

        private void ExportUninstallReportDialog()
        {
            using (var sfd = new SaveFileDialog())
            {
                sfd.Filter = "HTML Report|*.html";
                sfd.FileName = string.Format("BienBanGoApp_{0}_{1:yyyyMMdd_HHmmss}.html", Environment.MachineName, DateTime.Now);
                if (sfd.ShowDialog() == DialogResult.OK)
                {
                    string baseNoExt = Path.Combine(Path.GetDirectoryName(sfd.FileName), Path.GetFileNameWithoutExtension(sfd.FileName));
                    string htmlPath, txtPath;
                    lastUninstallSummary.PostCheckStatus = HijackAndPersistenceCleaner.RunPostUninstallIntegrityCheck();
                    UninstallReportGenerator.ExportHtmlAndTxt(baseNoExt, lastUninstallSummary, currentRemnantsList, FourLayerShieldManager.LoadRules(), out htmlPath, out txtPath);
                    if (MessageBox.Show("Đã xuất song song 2 báo cáo:\n- " + htmlPath + "\n- " + txtPath + "\n\nMở ngay báo cáo HTML?",
                        "Xuất Báo cáo nghiệm thu", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    {
                        Process.Start(htmlPath);
                    }
                }
            }
        }
    }
}
