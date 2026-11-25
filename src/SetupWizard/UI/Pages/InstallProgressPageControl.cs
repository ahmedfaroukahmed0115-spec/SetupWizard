using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using SetupWizard.Models;
using SetupWizard.Services;

namespace SetupWizard.UI.Pages
{
    public class InstallStepException : Exception
    {
        public int StepNumber { get; }
        public string StepName { get; }
        public string TroubleshootingHint { get; }

        public InstallStepException(int stepNumber, string stepName, string troubleshootingHint, Exception innerException)
            : base($"Step {stepNumber}/7 ({stepName}) failed: {innerException?.Message}", innerException)
        {
            StepNumber = stepNumber;
            StepName = stepName;
            TroubleshootingHint = troubleshootingHint;
        }
    }

    public class InstallProgressPageControl : XtraUserControl
    {
        private readonly PrerequisiteManager _prereqManager = new PrerequisiteManager();
        private readonly DeploymentService _deploymentService = new DeploymentService();
        private readonly ConfigUpdater _configUpdater = new ConfigUpdater();
        private readonly SqlScriptRunner _sqlScriptRunner = new SqlScriptRunner();
        private readonly IisConfigurator _iisConfigurator = new IisConfigurator();
        private readonly WindowsServiceManager _serviceManager = new WindowsServiceManager();

        private LabelControl _lblCurrentStep;
        private ProgressBarControl _progressBar;
        private MemoEdit _txtLog;
        private readonly StringBuilder _logBuffer = new StringBuilder();
        private SetupLogger _activeLogger;
        private CancellationTokenSource _cts;

        public bool IsRunning { get; private set; }
        public event EventHandler<bool> InstallationFinished;

        public InstallProgressPageControl()
        {
            InitializeUi();
        }

        private void InitializeUi()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(12);

            _lblCurrentStep = new LabelControl
            {
                Dock = DockStyle.Top,
                Height = 28,
                AutoSizeMode = LabelAutoSizeMode.None,
                Text = "Ready to install...",
                Appearance = { Font = new Font("Segoe UI", 10f, FontStyle.Bold) }
            };

            _progressBar = new ProgressBarControl
            {
                Dock = DockStyle.Top,
                Height = 24
            };
            _progressBar.Properties.ShowTitle = true;

            _txtLog = new MemoEdit
            {
                Dock = DockStyle.Fill
            };
            _txtLog.Properties.ReadOnly = true;
            _txtLog.Properties.ScrollBars = ScrollBars.Both;
            _txtLog.Properties.WordWrap = false;
            _txtLog.Properties.Appearance.Font = new Font("Consolas", 9f);

            var spacer = new Panel { Dock = DockStyle.Top, Height = 10 };

            Controls.Add(_txtLog);
            Controls.Add(spacer);
            Controls.Add(_progressBar);
            Controls.Add(_lblCurrentStep);
        }

        public void CancelIfRunning()
        {
            _cts?.Cancel();
        }

        public async Task ExecuteInstallationAsync(InstallState state)
        {
            if (state.Mode == InstallMode.Uninstall)
            {
                await ExecuteUninstallAsync(state);
                return;
            }

            if (IsRunning) return;

            IsRunning = true;
            _cts = new CancellationTokenSource();
            _logBuffer.Clear();
            _txtLog.Text = string.Empty;
            state.SummaryNotes.Clear();
            state.InstallationSucceeded = false;

            if (state.Logger == null || state.Logger.IsFinalized)
            {
                state.Logger = new SetupLogger(state.BaseDirectory);
            }
            _activeLogger = state.Logger;
            state.LogFilePath = _activeLogger.CurrentLogPath;
            state.SecondaryLogFilePath = string.Empty;

            string serviceUser = state.HasCustomServiceAccount ? state.ServiceAccountUsername : null;
            string servicePass = state.HasCustomServiceAccount ? state.ServiceAccountPassword : null;

            SetupOutcome outcome = SetupOutcome.Failed;
            Exception fatalException = null;

            try
            {
                AppendLog($"Setup log file: {state.LogFilePath}");
                AppendLog($"IIS WWW Root:   {state.IisWwwRootPath}");
                AppendLog($"Target Root:    {state.RootInstallPath}");
                AppendLog($"Database:       {state.DbServer},{state.DbPort} / {state.DbName} (WindowsAuth={state.DbUseWindowsAuth})");

                // Step 1: Prerequisites (0% -> 25%)
                await RunStepAsync(
                    stepNumber: 1,
                    stepName: "Prerequisites Installation",
                    statusText: "Step 1/7: Installing missing prerequisites (IIS, .NET 4.8, URL Rewrite, .NET 8 Hosting)...",
                    hint: "Verify offline installers exist in the Prerequisites folder and that SetupWizard is running as Administrator.",
                    startPercent: 8,
                    endPercent: 25,
                    state: state,
                    action: async () =>
                    {
                        await _prereqManager.InstallMissingPrerequisitesAsync(state, AppendLog, _cts.Token);
                    });

                // Step 2: Create Logs & Upgrade folders + Deploy Web Apps & Windows Services payloads (25% -> 48%)
                await RunStepAsync(
                    stepNumber: 2,
                    stepName: "Support Folders & Payload Deployment",
                    statusText: "Step 2/7: Creating Logs & Upgrade folders and deploying web apps & services...",
                    hint: "Check free disk space, write permissions on the selected drive, and verify all payload files exist in Payloads\\.",
                    startPercent: 30,
                    endPercent: 48,
                    state: state,
                    action: async () =>
                    {
                        if (state.Mode == InstallMode.Update)
                        {
                            AppendLog("Update mode: stopping existing IIS sites, app pools, and Windows Services before deploying updated files...");
                            await _iisConfigurator.StopSitesAndAppPoolsAsync(state, AppendLog, _cts.Token);
                            foreach (var svc in state.Config.WindowsServices)
                            {
                                await _serviceManager.StopServiceIfExistsAsync(svc.ServiceName, AppendLog);
                            }
                        }

                        await _deploymentService.EnsureSupportFoldersAsync(
                            state.LogsFolderPath,
                            state.UpgradeFolderPath,
                            serviceUser,
                            AppendLog,
                            _cts.Token);

                        string payloadsDir = Path.Combine(state.BaseDirectory, state.Config.PayloadsFolderName);

                        await _deploymentService.DeployPayloadAsync(
                            payloadsDir,
                            state.Config.AtharAdminPortal.PayloadName,
                            state.AtharAdminPortalTargetPath,
                            AppendLog,
                            _cts.Token);

                        await _deploymentService.DeployPayloadAsync(
                            payloadsDir,
                            state.Config.AtharAPI.PayloadName,
                            state.AtharAPITargetPath,
                            AppendLog,
                            _cts.Token);

                        await _deploymentService.GrantIisPermissionsAsync(state.AtharAdminPortalTargetPath, AppendLog, _cts.Token, serviceUser);
                        await _deploymentService.GrantIisPermissionsAsync(state.AtharAPITargetPath, AppendLog, _cts.Token, serviceUser);

                        foreach (var svc in state.Config.WindowsServices)
                        {
                            if (ConnectivityChecker.HasPayload(payloadsDir, svc.PayloadName))
                            {
                                string svcTarget = state.GetServiceTargetPath(svc);
                                await _deploymentService.DeployPayloadAsync(payloadsDir, svc.PayloadName, svcTarget, AppendLog, _cts.Token);
                                await _deploymentService.GrantIisPermissionsAsync(svcTarget, AppendLog, _cts.Token, serviceUser);
                            }
                            else
                            {
                                AppendLog($"[WARN] Windows Service payload '{svc.PayloadName}' not found in {payloadsDir}. Skipping file copy.");
                            }
                        }
                    });

                // Step 3: Patch web.config, appsettings.json, and .NET 4.8 service *.exe.config files (48% -> 60%)
                await RunStepAsync(
                    stepNumber: 3,
                    stepName: "Configuration Files & Token Replacement",
                    statusText: "Step 3/7: Replacing tokens & updating web.config, appsettings.json, and service configs...",
                    hint: "Verify web.config, appsettings.json, and service *.exe.config are valid XML/JSON and not locked by another process.",
                    startPercent: 52,
                    endPercent: 60,
                    state: state,
                    action: () =>
                    {
                        string connStr = SqlConnectionTester.BuildConnectionString(
                            state.DbServer,
                            state.DbPort,
                            state.DbName,
                            state.DbUseWindowsAuth,
                            state.DbUsername,
                            state.DbPassword,
                            state.DbTrustServerCertificate);

                        var tokens = ConfigUpdater.BuildTokenMap(state);

                        string portalWebConfig = Path.Combine(state.AtharAdminPortalTargetPath, "web.config");
                        _configUpdater.UpdateConfigFileHybrid(
                            portalWebConfig,
                            isJson: false,
                            connStr,
                            state.Config.AtharAdminPortal.ConnectionStringNames,
                            tokens,
                            AppendLog);

                        _configUpdater.EnsureStaticMachineKey(portalWebConfig, AppendLog);

                        _configUpdater.UpdateConfigFileHybrid(
                            Path.Combine(state.AtharAPITargetPath, "appsettings.json"),
                            isJson: true,
                            connStr,
                            state.Config.AtharAPI.ConnectionStringNames,
                            tokens,
                            AppendLog);

                        foreach (var svc in state.Config.WindowsServices)
                        {
                            string svcDir = state.GetServiceTargetPath(svc);
                            if (!Directory.Exists(svcDir))
                                continue;

                            // .NET Framework 4.8 Windows Services use <ExecutableName>.config
                            string primaryConfig = Path.Combine(svcDir, svc.ExecutableName + ".config");
                            if (File.Exists(primaryConfig))
                            {
                                _configUpdater.UpdateConfigFileHybrid(primaryConfig, isJson: false, connStr, svc.ConnectionStringNames, tokens, AppendLog);
                            }
                            else
                            {
                                foreach (string exeConfig in Directory.GetFiles(svcDir, "*.exe.config"))
                                {
                                    _configUpdater.UpdateConfigFileHybrid(exeConfig, isJson: false, connStr, svc.ConnectionStringNames, tokens, AppendLog);
                                }
                            }

                            // Also support appsettings.json if present
                            string svcJson = Path.Combine(svcDir, "appsettings.json");
                            if (File.Exists(svcJson))
                            {
                                _configUpdater.UpdateConfigFileHybrid(svcJson, isJson: true, connStr, svc.ConnectionStringNames, tokens, AppendLog);
                            }
                        }

                        return Task.CompletedTask;
                    });

                // Step 4: Execute SQL Scripts against Database (60% -> 72%)
                await RunStepAsync(
                    stepNumber: 4,
                    stepName: "Database SQL Scripts Execution",
                    statusText: "Step 4/7: Executing database SQL script(s)...",
                    hint: "Verify SQL Server is reachable, credentials have DDL permissions, and Payloads\\Database\\*.sql scripts are valid.",
                    startPercent: 64,
                    endPercent: 72,
                    state: state,
                    action: async () =>
                    {
                        await _sqlScriptRunner.RunDatabaseScriptsAsync(state, AppendLog, _cts.Token);
                    });

                // Step 5: Grant Service Account Logon Right (if Windows Auth) & Configure IIS HTTPS Sites (72% -> 86%)
                await RunStepAsync(
                    stepNumber: 5,
                    stepName: "IIS Folders, HTTPS Sites & SSL Certificate",
                    statusText: "Step 5/7: Configuring IIS folders, HTTPS Websites (Port 443 & Port 440), and App Pool identities...",
                    hint: "Verify IIS WebAdministration module is installed, ports 443/440 are not blocked, and the SSL certificate is valid.",
                    startPercent: 76,
                    endPercent: 86,
                    state: state,
                    action: async () =>
                    {
                        if (state.HasCustomServiceAccount)
                        {
                            await _serviceManager.GrantLogOnAsServiceRightAsync(serviceUser, AppendLog, _cts.Token);
                        }
                        await _iisConfigurator.ConfigureIisSitesAsync(state, AppendLog, _cts.Token);
                    });

                // Step 6: Install 2 Windows Services (86% -> 96%)
                await RunStepAsync(
                    stepNumber: 6,
                    stepName: "Windows Services Installation",
                    statusText: "Step 6/7: Installing Windows Services...",
                    hint: "Verify service executables exist in target folders and Service Account credentials (if Windows Auth) are valid.",
                    startPercent: 90,
                    endPercent: 96,
                    state: state,
                    action: async () =>
                    {
                        foreach (var svc in state.Config.WindowsServices)
                        {
                            string svcDir = state.GetServiceTargetPath(svc);
                            await _serviceManager.InstallOrUpdateServiceAsync(
                                svc,
                                svcDir,
                                serviceUser,
                                servicePass,
                                AppendLog,
                                _cts.Token);
                        }
                    });

                // Step 7: Finalize
                await RunStepAsync(
                    stepNumber: 7,
                    stepName: "Finalization",
                    statusText: "Step 7/7: Finalizing installation...",
                    hint: "Review the setup log for any finalization issues.",
                    startPercent: 98,
                    endPercent: 100,
                    state: state,
                    action: () =>
                    {
                        state.InstallationSucceeded = true;
                        state.SummaryNotes.Add($"IIS WWW Root Folder:    {state.IisWwwRootPath}");
                        state.SummaryNotes.Add($".NET Framework 4.8 App: {state.AtharAdminPortalTargetPath} (https://localhost:{state.Config.AtharAdminPortal.Port})");
                        state.SummaryNotes.Add($"Virtual Directory:      https://localhost:{state.Config.AtharAdminPortal.Port}/ffimages -> {state.LogsFolderPath}");
                        state.SummaryNotes.Add($"Machine Key:            Static AES/HMACSHA256 configured in AtharAdminPortal\\web.config");
                        state.SummaryNotes.Add($".NET Core 8 App:        {state.AtharAPITargetPath} (https://localhost:{state.Config.AtharAPI.Port})");
                        state.SummaryNotes.Add($"Logs Folder:            {state.LogsFolderPath}");
                        state.SummaryNotes.Add($"Upgrade Files Folder:   {state.UpgradeFolderPath}");
                        state.SummaryNotes.Add($"Windows Services:       {string.Join(", ", state.Config.WindowsServices.ConvertAll(s => s.ServiceName))}");
                        state.SummaryNotes.Add($"Database Configured:    {state.DbServer},{state.DbPort} / {state.DbName} (Scripts Executed: {state.RunDatabaseScripts})");
                        if (state.HasCustomServiceAccount)
                        {
                            state.SummaryNotes.Add($"Service Account Identity: {state.ServiceAccountUsername} (applied to IIS App Pools & Windows Services)");
                        }
                        state.SummaryNotes.Add($"SSL Cert Thumbprint:    {state.ResolvedCertThumbprint}");

                        InstallationDetector.SaveReceipt(state, AppendLog);
                        AppendLog("=== INSTALLATION COMPLETED SUCCESSFULLY ===");
                        return Task.CompletedTask;
                    });

                outcome = SetupOutcome.Success;
            }
            catch (OperationCanceledException)
            {
                outcome = SetupOutcome.Cancelled;
                AppendLog("=== INSTALLATION CANCELLED BY USER ===");
                SetStep("Installation cancelled.", 0);
                state.SummaryNotes.Add("Installation was cancelled by the user.");
            }
            catch (InstallStepException stepEx)
            {
                outcome = SetupOutcome.Failed;
                fatalException = stepEx;
                SetStep($"Step {stepEx.StepNumber}/7 ({stepEx.StepName}) failed: {stepEx.InnerException?.Message ?? stepEx.Message}", 0);
            }
            catch (Exception ex)
            {
                outcome = SetupOutcome.Failed;
                fatalException = ex;
                _activeLogger?.Error("Unexpected fatal error during installation.", ex);
                AppendLog($"[FATAL ERROR] {ex}");
                SetStep($"Installation failed: {ex.Message}", 0);
                state.SummaryNotes.Add($"Unexpected Error: {ex.Message}");
            }
            finally
            {
                try
                {
                    if (_activeLogger != null)
                    {
                        state.LogFilePath = _activeLogger.Finalize(
                            outcome,
                            secondaryDirectory: state.LogsFolderPath,
                            summaryLines: state.SummaryNotes,
                            fatalException: fatalException);
                        state.SecondaryLogFilePath = _activeLogger.SecondaryLogPath ?? string.Empty;
                    }
                }
                catch
                {
                    // Ignore log file finalization error
                }

                _activeLogger = null;
                IsRunning = false;
                InstallationFinished?.Invoke(this, state.InstallationSucceeded);
            }
        }

        public async Task ExecuteUninstallAsync(InstallState state)
        {
            if (IsRunning) return;

            IsRunning = true;
            _cts = new CancellationTokenSource();
            _logBuffer.Clear();
            _txtLog.Text = string.Empty;
            state.SummaryNotes.Clear();
            state.InstallationSucceeded = false;

            if (state.Logger == null || state.Logger.IsFinalized)
            {
                state.Logger = new SetupLogger(state.BaseDirectory);
            }
            _activeLogger = state.Logger;
            state.LogFilePath = _activeLogger.CurrentLogPath;
            state.SecondaryLogFilePath = string.Empty;

            SetupOutcome outcome = SetupOutcome.Failed;
            Exception fatalException = null;

            try
            {
                AppendLog($"Uninstall log file: {state.LogFilePath}");
                AppendLog($"Product:            {state.Config.ProductName}");
                AppendLog($"Remove Data Folders:{state.RemoveDataFoldersOnUninstall}");

                // Step 1/4: Stop & Remove Windows Services
                await RunStepAsync(
                    stepNumber: 1,
                    stepName: "Stop & Remove Windows Services",
                    statusText: "Step 1/4: Stopping and removing Windows Services...",
                    hint: "Ensure SetupWizard is running as Administrator and no process is holding a lock on the services.",
                    startPercent: 10,
                    endPercent: 30,
                    state: state,
                    action: async () =>
                    {
                        foreach (var svc in state.Config.WindowsServices)
                        {
                            await _serviceManager.StopAndRemoveServiceAsync(svc.ServiceName, AppendLog, _cts.Token);
                        }
                    },
                    totalSteps: 4);

                // Step 2/4: Remove IIS Websites, App Pools, SSL Bindings & Firewall Rules
                await RunStepAsync(
                    stepNumber: 2,
                    stepName: "Remove IIS Websites & App Pools",
                    statusText: "Step 2/4: Removing IIS websites, application pools, and firewall rules...",
                    hint: "Verify IIS WebAdministration module is available and Administrator rights are granted.",
                    startPercent: 35,
                    endPercent: 60,
                    state: state,
                    action: async () =>
                    {
                        await _iisConfigurator.RemoveIisSitesAndAppPoolsAsync(state, AppendLog, _cts.Token);
                    },
                    totalSteps: 4);

                // Step 3/4: Delete Deployed Application & Service Folders
                await RunStepAsync(
                    stepNumber: 3,
                    stepName: "Remove Deployed Files",
                    statusText: "Step 3/4: Removing deployed web application and service folders...",
                    hint: "Close any open Explorer windows, editors, or terminals referencing the installation folders.",
                    startPercent: 65,
                    endPercent: 85,
                    state: state,
                    action: () =>
                    {
                        var dirsToRemove = new System.Collections.Generic.List<string>
                        {
                            state.ExistingInstallation?.AtharAdminPortalPath ?? state.AtharAdminPortalTargetPath,
                            state.ExistingInstallation?.AtharAPIPath ?? state.AtharAPITargetPath
                        };

                        foreach (var svc in state.Config.WindowsServices)
                        {
                            dirsToRemove.Add(state.GetServiceTargetPath(svc));
                        }

                        if (state.RemoveDataFoldersOnUninstall)
                        {
                            dirsToRemove.Add(state.ExistingInstallation?.LogsFolderPath ?? state.LogsFolderPath);
                            dirsToRemove.Add(state.ExistingInstallation?.UpgradeFolderPath ?? state.UpgradeFolderPath);
                        }

                        foreach (string dir in dirsToRemove)
                        {
                            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                                continue;

                            try
                            {
                                Directory.Delete(dir, recursive: true);
                                AppendLog($"Removed folder: {dir}");
                            }
                            catch (Exception delEx)
                            {
                                AppendLog($"[WARN] Could not fully remove '{dir}': {delEx.Message}");
                            }
                        }

                        return Task.CompletedTask;
                    },
                    totalSteps: 4);

                // Step 4/4: Remove Installation Receipt & Finalize
                await RunStepAsync(
                    stepNumber: 4,
                    stepName: "Clean Up & Finalize Uninstall",
                    statusText: "Step 4/4: Cleaning up installation metadata...",
                    hint: "Review the uninstall log for any remaining cleanup items.",
                    startPercent: 90,
                    endPercent: 100,
                    state: state,
                    action: () =>
                    {
                        InstallationDetector.RemoveReceipt(state.Config.ProductName, AppendLog);
                        state.InstallationSucceeded = true;
                        state.SummaryNotes.Add($"Uninstalled {state.Config.ProductName}.");
                        state.SummaryNotes.Add($"Removed IIS Websites: {state.AtharAdminPortalSiteName}, {state.AtharAPISiteName}");
                        state.SummaryNotes.Add($"Removed Windows Services: {string.Join(", ", state.Config.WindowsServices.ConvertAll(s => s.ServiceName))}");
                        state.SummaryNotes.Add(state.RemoveDataFoldersOnUninstall
                            ? "Logs & UpgradeFiles folders: Removed"
                            : $"Logs & UpgradeFiles folders: Preserved ({state.LogsFolderPath})");
                        AppendLog("=== UNINSTALL COMPLETED SUCCESSFULLY ===");
                        return Task.CompletedTask;
                    },
                    totalSteps: 4);

                outcome = SetupOutcome.Success;
            }
            catch (OperationCanceledException)
            {
                outcome = SetupOutcome.Cancelled;
                AppendLog("=== UNINSTALL CANCELLED BY USER ===");
                SetStep("Uninstall cancelled.", 0);
                state.SummaryNotes.Add("Uninstall was cancelled by the user.");
            }
            catch (InstallStepException stepEx)
            {
                outcome = SetupOutcome.Failed;
                fatalException = stepEx;
                SetStep($"Uninstall Step {stepEx.StepNumber}/4 ({stepEx.StepName}) failed: {stepEx.InnerException?.Message ?? stepEx.Message}", 0);
            }
            catch (Exception ex)
            {
                outcome = SetupOutcome.Failed;
                fatalException = ex;
                _activeLogger?.Error("Unexpected fatal error during uninstall.", ex);
                AppendLog($"[FATAL ERROR] {ex}");
                SetStep($"Uninstall failed: {ex.Message}", 0);
                state.SummaryNotes.Add($"Unexpected Error: {ex.Message}");
            }
            finally
            {
                try
                {
                    if (_activeLogger != null)
                    {
                        state.LogFilePath = _activeLogger.Finalize(
                            outcome,
                            summaryLines: state.SummaryNotes,
                            fatalException: fatalException);
                    }
                }
                catch
                {
                    // Ignore log finalization error
                }

                _activeLogger = null;
                IsRunning = false;
                InstallationFinished?.Invoke(this, state.InstallationSucceeded);
            }
        }

        private async Task RunStepAsync(
            int stepNumber,
            string stepName,
            string statusText,
            string hint,
            int startPercent,
            int endPercent,
            InstallState state,
            Func<Task> action,
            int totalSteps = 7)
        {
            _cts.Token.ThrowIfCancellationRequested();
            SetStep(statusText, startPercent);
            AppendLog($"--- [START] Step {stepNumber}/{totalSteps}: {stepName} ---");

            try
            {
                await action();
                SetProgress(endPercent);
                AppendLog($"--- [OK] Step {stepNumber}/{totalSteps}: {stepName} completed ---");
            }
            catch (OperationCanceledException)
            {
                AppendLog($"--- [CANCELLED] Step {stepNumber}/{totalSteps}: {stepName} ---");
                throw;
            }
            catch (Exception ex)
            {
                _activeLogger?.Error($"Step {stepNumber}/{totalSteps} ({stepName}) failed.", ex);
                AppendLog($"[ERROR] Step {stepNumber}/{totalSteps} ({stepName}) FAILED: {ex.Message}");
                AppendLog($"[HINT]  {hint}");

                state.SummaryNotes.Add($"Failed Step : Step {stepNumber}/{totalSteps} — {stepName}");
                state.SummaryNotes.Add($"Reason      : {ex.Message}");
                state.SummaryNotes.Add($"Next Action : {hint}");

                throw new InstallStepException(stepNumber, stepName, hint, ex);
            }
        }

        private void SetStep(string text, int percent)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SetStep(text, percent)));
                return;
            }
            _lblCurrentStep.Text = text;
            _progressBar.EditValue = percent;
            AppendLog($">>> {text}");
        }

        private void SetProgress(int percent)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SetProgress(percent)));
                return;
            }
            _progressBar.EditValue = percent;
        }

        private void AppendLog(string message)
        {
            string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
            lock (_logBuffer)
            {
                _logBuffer.AppendLine(line);
            }

            // Stream directly to disk so logs are preserved even on crash/failure
            _activeLogger?.Info(message);

            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => AppendToMemo(line)));
            }
            else
            {
                AppendToMemo(line);
            }
        }

        private void AppendToMemo(string line)
        {
            if (_txtLog == null || _txtLog.IsDisposed)
                return;

            try
            {
                if (_txtLog.MaskBox != null)
                {
                    _txtLog.MaskBox.AppendText(line + Environment.NewLine);
                    _txtLog.SelectionStart = _txtLog.Text.Length;
                    _txtLog.ScrollToCaret();
                }
                else
                {
                    _txtLog.Text = string.IsNullOrEmpty(_txtLog.Text)
                        ? line + Environment.NewLine
                        : _txtLog.Text + line + Environment.NewLine;
                }
            }
            catch
            {
                // UI log display errors must never abort installation
            }
        }
    }
}
