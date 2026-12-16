using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using SetupWizard.Models;
using SetupWizard.Services;
using SetupWizard.UI.Controls;
using SetupWizard.UI.Pages;

namespace SetupWizard.UI
{
    public class MainWizardForm : XtraForm
    {
        private const int WM_SETICON = 0x0080;
        private const int ICON_SMALL = 0;
        private const int ICON_BIG = 1;
        private const int GCLP_HICON = -14;
        private const int GCLP_HICONSM = -34;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "SetClassLongPtr")]
        private static extern IntPtr SetClassLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetClassLong")]
        private static extern uint SetClassLong32(IntPtr hWnd, int nIndex, uint dwNewLong);

        private static void SetClassIcon(IntPtr hWnd, int nIndex, IntPtr hIcon)
        {
            if (IntPtr.Size == 8)
                SetClassLongPtr64(hWnd, nIndex, hIcon);
            else
                SetClassLong32(hWnd, nIndex, (uint)hIcon.ToInt32());
        }

        private sealed class WizardStepPage
        {
            public string Key { get; set; }
            public string Title { get; set; }
            public string Description { get; set; }
            public Control Content { get; set; }
            public bool AllowBack { get; set; } = true;
            public bool AllowNext { get; set; } = true;
            public bool AllowCancel { get; set; } = true;
            public string NextButtonText { get; set; } = "Next";
            public bool IsCompletion { get; set; }
        }

        private readonly InstallState _state;
        private readonly SetupLogger _logger;
        private readonly List<WizardStepPage> _pages = new List<WizardStepPage>();
        private WizardStepPage _currentPage;
        private Icon _appIcon;

        private WizardStepHeaderBar _stepBar;
        private Panel _contentShell;
        private Panel _titlePanel;
        private LabelControl _lblPageTitle;
        private LabelControl _lblPageDesc;
        private Panel _pageHost;
        private Panel _footerPanel;
        private LabelControl _lblFooterVersion;
        private RoundedActionButton _btnBack;
        private RoundedActionButton _btnNext;
        private RoundedActionButton _btnCancel;

        private WizardStepPage _pageMaintenance;
        private WizardStepPage _pageSystemScan;
        private WizardStepPage _pagePreFlight;
        private WizardStepPage _pagePrereqs;
        private WizardStepPage _pageDrive;
        private WizardStepPage _pageDatabase;
        private WizardStepPage _pageIis;
        private WizardStepPage _pageDlp;
        private WizardStepPage _pageReview;
        private WizardStepPage _pageProgress;
        private WizardStepPage _pageCompletion;

        private MaintenancePageControl _maintenanceCtrl;
        private SystemScanPageControl _systemScanCtrl;
        private PreFlightPageControl _preFlightCtrl;
        private PrerequisitesPageControl _prereqsCtrl;
        private DriveSelectionPageControl _driveCtrl;
        private DatabaseConfigPageControl _databaseCtrl;
        private IisBindingPageControl _iisCtrl;
        private DlpSettingsPageControl _dlpCtrl;
        private ReviewSummaryPageControl _reviewCtrl;
        private InstallProgressPageControl _progressCtrl;
        private CompletionPageControl _completionCtrl;

        public MainWizardForm(SetupLogger logger = null, bool launchUninstall = false)
        {
            _logger = logger ?? new SetupLogger(AppDomain.CurrentDomain.BaseDirectory);
            _state = new InstallState
            {
                BaseDirectory = AppDomain.CurrentDomain.BaseDirectory,
                Config = InstallerConfig.Load(AppDomain.CurrentDomain.BaseDirectory),
                Logger = _logger,
                LogFilePath = _logger.CurrentLogPath
            };
            _state.ApplyDefaultsFromConfig();
            _logger.Info($"Loaded configuration for {_state.Config.ProductName} v{_state.Config.ProductVersion}.");

            var detected = InstallationDetector.Detect(_state.Config);
            if (detected.IsInstalled)
            {
                _state.ApplyDetectedInstallation(detected);
                _state.Mode = launchUninstall ? InstallMode.Uninstall : InstallMode.Update;
                _logger.Info($"Existing installation detected ({detected.DetectedComponents.Count} component(s)): {string.Join("; ", detected.DetectedComponents)}");
            }
            else
            {
                _state.Mode = InstallMode.FreshInstall;
                _logger.Info("No existing installation detected. Starting fresh install.");
            }

            InitializeWizard();

            FormClosed += (s, e) =>
            {
                _systemScanCtrl?.CancelIfRunning();
                if (_logger != null && !_logger.IsFinalized)
                {
                    _logger.Info("Setup wizard closed before installation completed.");
                    _state.LogFilePath = _logger.Finalize(SetupOutcome.Cancelled);
                }
            };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                const int CS_DROPSHADOW = 0x00020000;
                var cp = base.CreateParams;
                cp.ClassStyle |= CS_DROPSHADOW;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyTaskbarIcon();
        }

        private void ApplyTaskbarIcon()
        {
            try
            {
                var ico = _appIcon ?? Icon;
                if (ico != null && IsHandleCreated)
                {
                    SetClassIcon(Handle, GCLP_HICON, ico.Handle);
                    SetClassIcon(Handle, GCLP_HICONSM, ico.Handle);
                    SendMessage(Handle, WM_SETICON, (IntPtr)ICON_BIG, ico.Handle);
                    SendMessage(Handle, WM_SETICON, (IntPtr)ICON_SMALL, ico.Handle);
                }
            }
            catch
            {
                // Non-fatal
            }
        }

        private void InitializeWizard()
        {
            Text = $"{_state.Config.ProductName} Setup ({_state.Config.ProductVersion})";
            FormBorderStyle = FormBorderStyle.None;
            ShowIcon = true;
            ShowInTaskbar = true;
            Padding = new Padding(1);
            BackColor = Color.FromArgb(139, 92, 246);
            Size = new Size(980, 680);
            MinimumSize = new Size(900, 600);
            StartPosition = FormStartPosition.CenterScreen;
            LoadBrandIcon();

            // 1. Top Sirar Branded Step Header Bar (with Minimize/Close & Drag)
            _stepBar = new WizardStepHeaderBar();
            _stepBar.SetBranding(
                LoadEmbeddedImage("SetupWizard.Assets.sirar_logo.png"),
                _state.Config.ProductName,
                _state.Config.ProductVersion);
            _stepBar.MinimizeRequested += (s, e) => WindowState = FormWindowState.Minimized;
            _stepBar.CloseRequested += (s, e) => HandleCancelRequest();

            // 2. Clean White Content Shell (Page Title + Active Page Host)
            _contentShell = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };

            _titlePanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 64,
                BackColor = Color.White,
                Padding = new Padding(22, 12, 22, 6)
            };
            _titlePanel.Paint += (s, e) =>
            {
                using (var pen = new Pen(Color.FromArgb(241, 245, 249), 1f))
                {
                    e.Graphics.DrawLine(pen, 22, _titlePanel.Height - 1, _titlePanel.Width - 22, _titlePanel.Height - 1);
                }
            };

            _lblPageTitle = new LabelControl
            {
                Dock = DockStyle.Top,
                Height = 26,
                AutoSizeMode = LabelAutoSizeMode.None,
                Appearance =
                {
                    Font = new Font("Segoe UI Semibold", 13.5f, FontStyle.Bold),
                    ForeColor = Color.FromArgb(79, 0, 140),
                    TextOptions = { HotkeyPrefix = DevExpress.Utils.HKeyPrefix.None }
                }
            };

            _lblPageDesc = new LabelControl
            {
                Dock = DockStyle.Top,
                Height = 20,
                AutoSizeMode = LabelAutoSizeMode.None,
                Appearance =
                {
                    Font = new Font("Segoe UI", 9.2f),
                    ForeColor = Color.FromArgb(100, 116, 139),
                    TextOptions = { HotkeyPrefix = DevExpress.Utils.HKeyPrefix.None }
                }
            };

            _titlePanel.Controls.Add(_lblPageDesc);
            _titlePanel.Controls.Add(_lblPageTitle);

            _pageHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                Padding = new Padding(10, 4, 10, 6)
            };

            _contentShell.Controls.Add(_pageHost);
            _contentShell.Controls.Add(_titlePanel);

            // 3. Custom Sirar-Branded Footer Navigation Bar
            _footerPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 62,
                BackColor = Color.FromArgb(250, 248, 255),
                Padding = new Padding(20, 12, 20, 12)
            };
            _footerPanel.Paint += (s, e) =>
            {
                using (var pen = new Pen(Color.FromArgb(221, 214, 254), 1f))
                {
                    e.Graphics.DrawLine(pen, 0, 0, _footerPanel.Width, 0);
                }
            };

            _lblFooterVersion = new LabelControl
            {
                Dock = DockStyle.Left,
                AutoSizeMode = LabelAutoSizeMode.Horizontal,
                Text = $"{_state.Config.ProductName}  •  Version {_state.Config.ProductVersion}",
                Padding = new Padding(4, 9, 0, 0),
                Appearance =
                {
                    Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold),
                    ForeColor = Color.FromArgb(107, 33, 168),
                    TextOptions = { HotkeyPrefix = DevExpress.Utils.HKeyPrefix.None }
                }
            };

            _btnCancel = CreateSecondaryButton("Cancel", 108);
            _btnCancel.Click += (s, e) => HandleCancelRequest();

            _btnBack = CreateSecondaryButton("Back", 108);
            _btnBack.Click += async (s, e) => await NavigateBackAsync();

            _btnNext = CreatePrimaryButton("Next", 122);
            _btnNext.Click += async (s, e) => await NavigateNextAsync();

            var rightFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.Transparent,
                Padding = new Padding(0)
            };
            _btnBack.Margin = new Padding(0, 0, 10, 0);
            _btnNext.Margin = new Padding(0, 0, 12, 0);
            _btnCancel.Margin = new Padding(0);

            rightFlow.Controls.Add(_btnBack);
            rightFlow.Controls.Add(_btnNext);
            rightFlow.Controls.Add(_btnCancel);
            _footerPanel.Controls.Add(rightFlow);
            _footerPanel.Controls.Add(_lblFooterVersion);

            // 4. Build Wizard Pages
            BuildPages();
            ConfigureStepBar(uninstallMode: false);

            Controls.Add(_contentShell);
            Controls.Add(_footerPanel);
            Controls.Add(_stepBar);

            Shown += async (s, e) =>
            {
                ApplyTaskbarIcon();
                if (_pages.Count > 0)
                {
                    await ShowPageAsync(_pages[0]);
                }
            };
        }

        private static RoundedActionButton CreatePrimaryButton(string text, int width)
        {
            return new RoundedActionButton
            {
                Text = text,
                Width = width,
                Height = 36,
                IsPrimary = true,
                CornerRadius = 10f
            };
        }

        private static RoundedActionButton CreateSecondaryButton(string text, int width)
        {
            return new RoundedActionButton
            {
                Text = text,
                Width = width,
                Height = 36,
                IsPrimary = false,
                CornerRadius = 10f
            };
        }

        private void BuildPages()
        {
            _pages.Clear();

            // 0. Maintenance Slide (shown only if existing installation is detected)
            if (_state.ExistingInstallation != null && _state.ExistingInstallation.IsInstalled)
            {
                _maintenanceCtrl = new MaintenancePageControl();
                _pageMaintenance = new WizardStepPage
                {
                    Key = "Maintenance",
                    Title = "Existing Installation Detected",
                    Description = $"Choose whether to update/repair selected components or uninstall {_state.Config.ProductName}.",
                    Content = _maintenanceCtrl,
                    AllowBack = false
                };
                _maintenanceCtrl.ReadinessChanged += (s, ready) => SetPageAllowNext(_pageMaintenance, ready);
                _maintenanceCtrl.LoadState(_state);
                _pageMaintenance.AllowNext = _maintenanceCtrl.IsReady;
                _pages.Add(_pageMaintenance);
            }

            // 1. Initial System Scan
            _systemScanCtrl = new SystemScanPageControl();
            _pageSystemScan = new WizardStepPage
            {
                Key = "SystemScan",
                Title = "Step 1 of 8 — System Environment & Prerequisite Scan",
                Description = "Analyzing Windows OS features, IIS modules, .NET runtimes, certificates, and offline packages.",
                Content = _systemScanCtrl,
                AllowBack = _pageMaintenance != null,
                AllowNext = false
            };
            _systemScanCtrl.ReadinessChanged += (s, ready) => SetPageAllowNext(_pageSystemScan, ready);
            _pages.Add(_pageSystemScan);

            // 2. Pre-flight & Connectivity
            _preFlightCtrl = new PreFlightPageControl();
            _pagePreFlight = new WizardStepPage
            {
                Key = "PreFlight",
                Title = "Step 2 of 8 — Pre-flight & Connectivity Check",
                Description = "Checking administrator rights, network/host connectivity, ports 443 & 440, and offline packages.",
                Content = _preFlightCtrl,
                AllowNext = false
            };
            _preFlightCtrl.ChecksCompleted += (s, e) => SetPageAllowNext(_pagePreFlight, _state.PreFlightPassed);
            _pages.Add(_pagePreFlight);

            // 3. System Prerequisites
            _prereqsCtrl = new PrerequisitesPageControl();
            _pagePrereqs = new WizardStepPage
            {
                Key = "Prereqs",
                Title = "Step 3 of 8 — System Prerequisites",
                Description = "Scanning IIS, .NET Framework 4.8, URL Rewrite 2.1, and the ASP.NET Core Hosting Bundle.",
                Content = _prereqsCtrl,
                AllowNext = false
            };
            _prereqsCtrl.ReadinessChanged += (s, ready) => SetPageAllowNext(_pagePrereqs, ready);
            _pages.Add(_pagePrereqs);

            // 4. Target Drive Selection
            _driveCtrl = new DriveSelectionPageControl();
            _pageDrive = new WizardStepPage
            {
                Key = "Drive",
                Title = "Step 4 of 8 — Select Installation Drive",
                Description = "Choose the target drive and folder where both .NET applications and support folders will be placed.",
                Content = _driveCtrl,
                AllowNext = false
            };
            _driveCtrl.ReadinessChanged += (s, ready) => SetPageAllowNext(_pageDrive, ready);
            _pages.Add(_pageDrive);

            // 5. Database Configuration
            _databaseCtrl = new DatabaseConfigPageControl();
            _pageDatabase = new WizardStepPage
            {
                Key = "Database",
                Title = "Step 5 of 8 — Database Configuration",
                Description = "Enter SQL Server details and test connectivity to patch web.config, appsettings.json, and service configs.",
                Content = _databaseCtrl,
                AllowNext = false
            };
            _databaseCtrl.ReadinessChanged += (s, ready) => SetPageAllowNext(_pageDatabase, ready);
            _pages.Add(_pageDatabase);

            // 6. IIS HTTPS Bindings, SSL, FQDN & Machine Key
            _iisCtrl = new IisBindingPageControl();
            _pageIis = new WizardStepPage
            {
                Key = "IisSsl",
                Title = "Step 6 of 8 — IIS HTTPS Bindings, FQDN, SSL & Machine Key",
                Description = "Configure the HTTPS site names and ports, API/BE FQDNs, two-server IP, SSL certificate, and Web Farm machine key.",
                Content = _iisCtrl,
                AllowNext = false
            };
            _iisCtrl.ReadinessChanged += (s, ready) => SetPageAllowNext(_pageIis, ready);
            _pages.Add(_pageIis);

            // 6b. DLP server settings (only when installer.config.json has a "Dlp" section)
            _pageDlp = null;
            if (_state.Config.Dlp != null)
            {
                _dlpCtrl = new DlpSettingsPageControl();
                _pageDlp = new WizardStepPage
                {
                    Key = "Dlp",
                    Title = "Step 7 of 9 — DLP Server Settings",
                    Description = "Choose on-prem or SaaS, the first administrator, the agent endpoint, and the data protection certificate.",
                    Content = _dlpCtrl,
                    AllowNext = false
                };
                _dlpCtrl.ReadinessChanged += (s, ready) => SetPageAllowNext(_pageDlp, ready);
                _pages.Add(_pageDlp);
            }

            // 7. Review & Confirm
            _reviewCtrl = new ReviewSummaryPageControl();
            _pageReview = new WizardStepPage
            {
                Key = "Review",
                Title = "Step 7 of 8 — Review & Confirm",
                Description = "Verify all selected paths, database settings, IIS bindings, and security options before starting.",
                Content = _reviewCtrl,
                AllowNext = true,
                NextButtonText = _state.Mode == InstallMode.Update ? "Update" : "Install"
            };
            _pages.Add(_pageReview);

            // 8. Installation Progress
            _progressCtrl = new InstallProgressPageControl();
            _pageProgress = new WizardStepPage
            {
                Key = "Progress",
                Title = "Step 8 of 8 — Installing & Configuring",
                Description = "Installing prerequisites, deploying applications, updating configs, and configuring IIS.",
                Content = _progressCtrl,
                AllowBack = false,
                AllowNext = false
            };
            _progressCtrl.InstallationFinished += (s, success) =>
            {
                if (InvokeRequired)
                    BeginInvoke(new Action(async () => await OnInstallationFinishedAsync()));
                else
                    _ = OnInstallationFinishedAsync();
            };
            _pages.Add(_pageProgress);

            // 9. Completion
            _completionCtrl = new CompletionPageControl();
            _pageCompletion = new WizardStepPage
            {
                Key = "Complete",
                Title = "Setup Complete",
                Description = "Review the deployment summary, quick launch links, and setup logs below.",
                Content = _completionCtrl,
                AllowBack = false,
                AllowNext = true,
                AllowCancel = false,
                NextButtonText = "Finish",
                IsCompletion = true
            };
            _pages.Add(_pageCompletion);

            // Number the steps from the pages actually shown.
            var numbered = _pages.Where(pg => pg.Title.StartsWith("Step ", StringComparison.Ordinal)).ToList();
            for (int i = 0; i < numbered.Count; i++)
                numbered[i].Title = RenumberTitle(numbered[i].Title, i + 1, numbered.Count);
        }

        private static string RenumberTitle(string title, int step, int total) =>
            System.Text.RegularExpressions.Regex.Replace(title, @"^Step \d+ of \d+", $"Step {step} of {total}");

        private void SetPageAllowNext(WizardStepPage page, bool allow)
        {
            if (page == null) return;
            page.AllowNext = allow;
            if (_currentPage == page)
            {
                UpdateNavigationButtons();
            }
        }

        private void UpdateNavigationButtons()
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(UpdateNavigationButtons));
                return;
            }
            if (_currentPage == null) return;

            int idx = _pages.IndexOf(_currentPage);
            _btnBack.Visible = !_currentPage.IsCompletion && _currentPage != _pageProgress;
            _btnBack.Enabled = _currentPage.AllowBack && idx > 0;

            _btnNext.Text = _currentPage.NextButtonText;
            _btnNext.Enabled = _currentPage.AllowNext;

            _btnCancel.Visible = _currentPage.AllowCancel;
            _btnCancel.Enabled = _currentPage.AllowCancel;
        }

        private async Task ShowPageAsync(WizardStepPage page)
        {
            if (page == null) return;
            _currentPage = page;

            _lblPageTitle.Text = page.Title;
            _lblPageDesc.Text = page.Description;

            _pageHost.SuspendLayout();
            _pageHost.Controls.Clear();
            page.Content.Dock = DockStyle.Fill;
            _pageHost.Controls.Add(page.Content);
            _pageHost.ResumeLayout();

            _stepBar.SetActiveStep(page.Key);
            UpdateNavigationButtons();

            _logger?.Info($"Navigated to page: {page.Title}");

            try
            {
                if (page == _pageSystemScan)
                {
                    await _systemScanCtrl.StartScanAsync(_state);
                }
                else if (page == _pagePreFlight)
                {
                    SetPageAllowNext(_pagePreFlight, false);
                    await _preFlightCtrl.RunChecksAsync(_state);
                }
                else if (page == _pagePrereqs)
                {
                    await _prereqsCtrl.ScanAsync(_state);
                }
                else if (page == _pageDrive)
                {
                    _driveCtrl.LoadState(_state);
                }
                else if (page == _pageDatabase)
                {
                    _databaseCtrl.LoadState(_state);
                }
                else if (page == _pageIis)
                {
                    _iisCtrl.LoadState(_state);
                }
                else if (_pageDlp != null && page == _pageDlp)
                {
                    _dlpCtrl.LoadState(_state);
                }
                else if (page == _pageReview)
                {
                    _pageReview.NextButtonText = _state.Mode == InstallMode.Update ? "Update" : "Install";
                    _reviewCtrl.LoadSummary(_state);
                    UpdateNavigationButtons();
                }
                else if (page == _pageProgress)
                {
                    SetPageAllowNext(_pageProgress, false);
                    await _progressCtrl.ExecuteInstallationAsync(_state);
                }
                else if (page == _pageCompletion)
                {
                    _completionCtrl.LoadSummary(_state);
                }
            }
            catch (Exception ex)
            {
                _logger?.Error($"Unhandled error on page '{page.Title}'.", ex);
                XtraMessageBox.Show(
                    $"An error occurred on '{page.Title}':\n\n{ex.Message}\n\nDetails were written to:\n{_state.LogFilePath}",
                    "Setup Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private async Task NavigateNextAsync()
        {
            if (_currentPage == null) return;

            if (_currentPage.IsCompletion)
            {
                Close();
                return;
            }

            if (_currentPage == _pageMaintenance)
            {
                _maintenanceCtrl.SaveToState(_state);
                _logger?.Info($"User selected maintenance mode: {_state.Mode} (RemoveDataFolders={_state.RemoveDataFoldersOnUninstall})");

                if (_state.Mode == InstallMode.Uninstall)
                {
                    var confirm = XtraMessageBox.Show(
                        $"Are you sure you want to uninstall {_state.Config.ProductName}?\n\nThis will stop and remove the Windows Services, IIS Websites, Application Pools, and deployed application files.",
                        "Confirm Uninstall",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning);

                    if (confirm != DialogResult.Yes)
                        return;

                    _pageProgress.Title = "Uninstalling Application";
                    _pageProgress.Description = "Removing Windows Services, IIS websites, application pools, and deployed files.";
                    ConfigureStepBar(uninstallMode: true);
                    await ShowPageAsync(_pageProgress);
                    return;
                }
                else
                {
                    ConfigureStepBar(uninstallMode: false);
                    _pageProgress.Title = _pageProgress.Title.Split('—')[0] + "— Updating & Configuring";
                    _pageProgress.Description = "Updating prerequisites, redeploying applications, patching configs, and reconfiguring IIS.";
                }
            }
            else if (_currentPage == _pagePreFlight && !_state.PreFlightPassed)
            {
                XtraMessageBox.Show("Please resolve blocking pre-flight failures before continuing.", "Pre-flight Check", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            else if (_currentPage == _pageDrive && !_driveCtrl.ValidatePage(out string driveErr))
            {
                XtraMessageBox.Show(driveErr, "Drive Selection", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            else if (_currentPage == _pageDatabase && !_databaseCtrl.ValidatePage(out string dbErr))
            {
                XtraMessageBox.Show(dbErr, "Database Configuration", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            else if (_currentPage == _pageIis && !_iisCtrl.ValidatePage(out string iisErr))
            {
                XtraMessageBox.Show(iisErr, "IIS & SSL Configuration", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            else if (_pageDlp != null && _currentPage == _pageDlp && !_dlpCtrl.ValidatePage(out string dlpErr))
            {
                XtraMessageBox.Show(dlpErr, "DLP Server Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int idx = _pages.IndexOf(_currentPage);
            if (idx >= 0 && idx + 1 < _pages.Count)
            {
                await ShowPageAsync(_pages[idx + 1]);
            }
        }

        private async Task NavigateBackAsync()
        {
            if (_currentPage == null || !_currentPage.AllowBack) return;
            int idx = _pages.IndexOf(_currentPage);
            if (idx > 0)
            {
                await ShowPageAsync(_pages[idx - 1]);
            }
        }

        private async Task OnInstallationFinishedAsync()
        {
            await ShowPageAsync(_pageCompletion);
        }

        private void HandleCancelRequest()
        {
            if (_systemScanCtrl != null && _systemScanCtrl.IsRunning)
            {
                _systemScanCtrl.CancelIfRunning();
            }

            if (_progressCtrl != null && _progressCtrl.IsRunning)
            {
                var confirm = XtraMessageBox.Show(
                    "Installation is currently in progress. Are you sure you want to cancel?",
                    "Cancel Setup",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);

                if (confirm != DialogResult.Yes)
                    return;

                _progressCtrl.CancelIfRunning();
                return;
            }

            Close();
        }

        private void LoadBrandIcon()
        {
            try
            {
                using (var stream = typeof(MainWizardForm).Assembly.GetManifestResourceStream("SetupWizard.Assets.sirarLogo.ico"))
                {
                    if (stream != null)
                    {
                        using (var ms = new System.IO.MemoryStream())
                        {
                            stream.CopyTo(ms);
                            ms.Position = 0;
                            using (var tempIcon = new Icon(ms, new Size(48, 48)))
                            {
                                _appIcon = (Icon)tempIcon.Clone();
                            }
                        }
                    }
                }

                if (_appIcon == null)
                {
                    _appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                }

                if (_appIcon != null)
                {
                    Icon = _appIcon;
                    IconOptions.Icon = _appIcon;
                    IconOptions.ShowIcon = true;
                }
            }
            catch
            {
                // Ignore icon load errors
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _appIcon?.Dispose();
                _appIcon = null;
            }
            base.Dispose(disposing);
        }

        private static Image LoadEmbeddedImage(string resourceName)
        {
            try
            {
                using (var stream = typeof(MainWizardForm).Assembly.GetManifestResourceStream(resourceName))
                {
                    if (stream != null)
                    {
                        return Image.FromStream(stream);
                    }
                }
            }
            catch
            {
                // Ignore image load errors
            }
            return null;
        }

        private void ConfigureStepBar(bool uninstallMode)
        {
            var steps = new List<WizardStepDescriptor>();
            if (_pageMaintenance != null)
            {
                steps.Add(new WizardStepDescriptor { Key = "Maintenance", Title = "Mode", Icon = WizardStepIconKind.Maintenance });
            }

            if (uninstallMode)
            {
                steps.Add(new WizardStepDescriptor { Key = "Progress", Title = "Uninstall", Icon = WizardStepIconKind.Installing });
                steps.Add(new WizardStepDescriptor { Key = "Complete", Title = "Complete", Icon = WizardStepIconKind.Complete });
            }
            else
            {
                steps.Add(new WizardStepDescriptor { Key = "SystemScan", Title = "Scan", Icon = WizardStepIconKind.SystemScan });
                steps.Add(new WizardStepDescriptor { Key = "PreFlight", Title = "Pre-flight", Icon = WizardStepIconKind.PreFlight });
                steps.Add(new WizardStepDescriptor { Key = "Prereqs", Title = "Prereqs", Icon = WizardStepIconKind.Prerequisites });
                steps.Add(new WizardStepDescriptor { Key = "Drive", Title = "Drive", Icon = WizardStepIconKind.Drive });
                steps.Add(new WizardStepDescriptor { Key = "Database", Title = "Database", Icon = WizardStepIconKind.Database });
                steps.Add(new WizardStepDescriptor { Key = "IisSsl", Title = "IIS & SSL", Icon = WizardStepIconKind.IisSsl });
                if (_pageDlp != null)
                    steps.Add(new WizardStepDescriptor { Key = "Dlp", Title = "DLP", Icon = WizardStepIconKind.Review });
                steps.Add(new WizardStepDescriptor { Key = "Review", Title = "Review", Icon = WizardStepIconKind.Review });
                steps.Add(new WizardStepDescriptor { Key = "Progress", Title = "Install", Icon = WizardStepIconKind.Installing });
                steps.Add(new WizardStepDescriptor { Key = "Complete", Title = "Complete", Icon = WizardStepIconKind.Complete });
            }

            _stepBar.SetSteps(steps);
        }
    }
}
