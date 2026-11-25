using System;
using System.Drawing;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using DevExpress.XtraWizard;
using SetupWizard.Models;
using SetupWizard.Services;
using SetupWizard.UI.Pages;

namespace SetupWizard.UI
{
    public class MainWizardForm : XtraForm
    {
        private readonly InstallState _state;
        private readonly SetupLogger _logger;
        private WizardControl _wizard;

        private WizardPage _pageMaintenance;
        private WizardPage _pagePreFlight;
        private WizardPage _pagePrereqs;
        private WizardPage _pageDrive;
        private WizardPage _pageDatabase;
        private WizardPage _pageIis;
        private WizardPage _pageProgress;
        private CompletionWizardPage _pageCompletion;

        private MaintenancePageControl _maintenanceCtrl;
        private PreFlightPageControl _preFlightCtrl;
        private PrerequisitesPageControl _prereqsCtrl;
        private DriveSelectionPageControl _driveCtrl;
        private DatabaseConfigPageControl _databaseCtrl;
        private IisBindingPageControl _iisCtrl;
        private InstallProgressPageControl _progressCtrl;
        private CompletionPageControl _completionCtrl;

        public MainWizardForm(SetupLogger logger = null)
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
                _state.Mode = InstallMode.Update;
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
                if (_logger != null && !_logger.IsFinalized)
                {
                    _logger.Info("Setup wizard closed before installation completed.");
                    _state.LogFilePath = _logger.Finalize(SetupOutcome.Cancelled);
                }
            };
        }

        private void InitializeWizard()
        {
            Text = $"{_state.Config.ProductName} Setup ({_state.Config.ProductVersion})";
            Size = new Size(880, 620);
            MinimumSize = new Size(800, 560);
            StartPosition = FormStartPosition.CenterScreen;

            _wizard = new WizardControl
            {
                Dock = DockStyle.Fill,
                WizardStyle = WizardStyle.WizardAero,
                Text = $"{_state.Config.ProductName} Installer"
            };

            // 0. Maintenance Slide (shown only if existing installation is detected)
            if (_state.ExistingInstallation != null && _state.ExistingInstallation.IsInstalled)
            {
                _pageMaintenance = new WizardPage
                {
                    Text = "Existing Installation Detected",
                    DescriptionText = $"Choose whether to update/repair or uninstall {_state.Config.ProductName}."
                };
                _maintenanceCtrl = new MaintenancePageControl();
                _maintenanceCtrl.LoadState(_state);
                _pageMaintenance.Controls.Add(_maintenanceCtrl);
            }

            // 1. Pre-flight & Connectivity Slide
            _pagePreFlight = new WizardPage
            {
                Text = "Step 1 of 6 — Pre-flight & Connectivity Check",
                DescriptionText = "Checking administrator rights, network/host connectivity, ports 443 & 440, and offline packages."
            };
            _preFlightCtrl = new PreFlightPageControl();
            _preFlightCtrl.ChecksCompleted += (s, e) =>
            {
                _pagePreFlight.AllowNext = _state.PreFlightPassed;
            };
            _pagePreFlight.Controls.Add(_preFlightCtrl);

            // 2. Prerequisites Slide
            _pagePrereqs = new WizardPage
            {
                Text = "Step 2 of 6 — System Prerequisites",
                DescriptionText = "Scanning IIS + ASP.NET 4.8, .NET Framework 4.8, URL Rewrite 2.1, and .NET 8 Hosting Bundle."
            };
            _prereqsCtrl = new PrerequisitesPageControl();
            _pagePrereqs.Controls.Add(_prereqsCtrl);

            // 3. Drive Selection Slide
            _pageDrive = new WizardPage
            {
                Text = "Step 3 of 6 — Select Installation Drive",
                DescriptionText = "Choose the target drive and folder where both .NET applications will be placed."
            };
            _driveCtrl = new DriveSelectionPageControl();
            _pageDrive.Controls.Add(_driveCtrl);

            // 4. Database Configuration Slide
            _pageDatabase = new WizardPage
            {
                Text = "Step 4 of 6 — Database Configuration",
                DescriptionText = "Enter SQL Server details to patch web.config (.NET 4.8) and appsettings.json (.NET Core 8)."
            };
            _databaseCtrl = new DatabaseConfigPageControl();
            _pageDatabase.Controls.Add(_databaseCtrl);

            // 5. IIS & HTTPS Bindings Slide
            _pageIis = new WizardPage
            {
                Text = "Step 5 of 6 — IIS HTTPS Bindings & SSL Certificate",
                DescriptionText = "Bind .NET Framework 4.8 to HTTPS port 443 and .NET Core 8 to HTTPS port 440."
            };
            _iisCtrl = new IisBindingPageControl();
            _pageIis.Controls.Add(_iisCtrl);

            // 6. Installation Progress Slide
            _pageProgress = new WizardPage
            {
                Text = "Step 6 of 6 — Installing & Configuring",
                DescriptionText = "Installing prerequisites, deploying applications, updating configs, and configuring IIS.",
                AllowBack = false,
                AllowNext = false
            };
            _progressCtrl = new InstallProgressPageControl();
            _progressCtrl.InstallationFinished += (s, success) =>
            {
                if (InvokeRequired)
                {
                    BeginInvoke(new Action(() => OnInstallationFinished()));
                }
                else
                {
                    OnInstallationFinished();
                }
            };
            _pageProgress.Controls.Add(_progressCtrl);

            // 7. Completion Slide
            _pageCompletion = new CompletionWizardPage
            {
                Text = "Setup Complete",
                ProceedText = string.Empty,
                FinishText = string.Empty,
                AllowBack = false,
                AllowCancel = false
            };
            _completionCtrl = new CompletionPageControl();
            _pageCompletion.Controls.Add(_completionCtrl);

            if (_pageMaintenance != null)
            {
                _wizard.Pages.Add(_pageMaintenance);
            }

            _wizard.Pages.AddRange(new BaseWizardPage[]
            {
                _pagePreFlight,
                _pagePrereqs,
                _pageDrive,
                _pageDatabase,
                _pageIis,
                _pageProgress,
                _pageCompletion
            });

            _wizard.SelectedPageChanging += OnSelectedPageChanging;
            _wizard.SelectedPageChanged += OnSelectedPageChanged;
            _wizard.CancelClick += OnCancelClick;
            _wizard.FinishClick += (s, e) => Close();

            Controls.Add(_wizard);

            Shown += async (s, e) =>
            {
                if (_pageMaintenance == null)
                {
                    _pagePreFlight.AllowNext = false;
                    await _preFlightCtrl.RunChecksAsync(_state);
                }
            };
        }

        private void OnSelectedPageChanging(object sender, WizardPageChangingEventArgs e)
        {
            if (e.Direction != Direction.Forward)
                return;

            if (_pageMaintenance != null && e.PrevPage == _pageMaintenance)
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
                    {
                        e.Cancel = true;
                        return;
                    }

                    _pageProgress.Text = "Uninstalling Application";
                    _pageProgress.DescriptionText = "Removing Windows Services, IIS websites, application pools, and deployed files.";
                    e.Page = _pageProgress;
                    return;
                }
                else
                {
                    _pageProgress.Text = "Step 6 of 6 — Updating & Configuring";
                    _pageProgress.DescriptionText = "Updating prerequisites, redeploying applications, patching configs, and reconfiguring IIS.";
                }
            }

            if (e.PrevPage == _pagePreFlight && !_state.PreFlightPassed)
            {
                XtraMessageBox.Show(
                    "Please resolve blocking pre-flight failures before continuing.",
                    "Pre-flight Check",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                e.Cancel = true;
                return;
            }

            if (e.PrevPage == _pageDrive && !_driveCtrl.ValidatePage(out string driveErr))
            {
                XtraMessageBox.Show(driveErr, "Drive Selection", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                e.Cancel = true;
                return;
            }

            if (e.PrevPage == _pageDatabase && !_databaseCtrl.ValidatePage(out string dbErr))
            {
                XtraMessageBox.Show(dbErr, "Database Configuration", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                e.Cancel = true;
                return;
            }

            if (e.PrevPage == _pageIis && !_iisCtrl.ValidatePage(out string iisErr))
            {
                XtraMessageBox.Show(iisErr, "IIS & SSL Configuration", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                e.Cancel = true;
            }
        }

        private async void OnSelectedPageChanged(object sender, WizardPageChangedEventArgs e)
        {
            string pageTitle = e.Page?.Text ?? "Unknown Page";
            _logger?.Info($"Navigated to page: {pageTitle}");
            try
            {
                if (e.Page == _pagePreFlight)
                {
                    _pagePreFlight.AllowNext = false;
                    await _preFlightCtrl.RunChecksAsync(_state);
                }
                else if (e.Page == _pagePrereqs)
                {
                    await _prereqsCtrl.ScanAsync(_state);
                }
                else if (e.Page == _pageDrive)
                {
                    _driveCtrl.LoadState(_state);
                }
                else if (e.Page == _pageDatabase)
                {
                    _databaseCtrl.LoadState(_state);
                }
                else if (e.Page == _pageIis)
                {
                    _iisCtrl.LoadState(_state);
                }
                else if (e.Page == _pageProgress)
                {
                    _pageProgress.AllowBack = false;
                    _pageProgress.AllowNext = false;
                    await _progressCtrl.ExecuteInstallationAsync(_state);
                }
                else if (e.Page == _pageCompletion)
                {
                    _completionCtrl.LoadSummary(_state);
                }
            }
            catch (Exception ex)
            {
                _logger?.Error($"Unhandled error on page '{pageTitle}'.", ex);
                XtraMessageBox.Show(
                    $"An error occurred on '{pageTitle}':\n\n{ex.Message}\n\nDetails were written to:\n{_state.LogFilePath}",
                    "Setup Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void OnInstallationFinished()
        {
            _pageProgress.AllowNext = true;
            _wizard.SelectedPage = _pageCompletion;
        }

        private void OnCancelClick(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_progressCtrl.IsRunning)
            {
                var confirm = XtraMessageBox.Show(
                    "Installation is currently in progress. Are you sure you want to cancel?",
                    "Cancel Setup",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);

                if (confirm != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
                _progressCtrl.CancelIfRunning();
            }
        }
    }
}
