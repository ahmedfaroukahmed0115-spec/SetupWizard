using System;
using System.Drawing;
using System.IO;
using System.Linq;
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
        private readonly DlpConfigurator _dlpConfigurator = new DlpConfigurator();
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
                Appearance =
                {
                    Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                    TextOptions = { HotkeyPrefix = DevExpress.Utils.HKeyPrefix.None }
                }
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
            var rollback = new RollbackManager();

            try
            {
                AppendLog($"Setup log file: {state.LogFilePath}");
                AppendLog($"IIS WWW Root:   {state.IisWwwRootPath}");
                AppendLog($"Target Root:    {state.RootInstallPath}");
                AppendLog($"Database:       {state.DbServer},{state.DbPort} / {state.DbName} (WindowsAuth={state.DbUseWindowsAuth})");

                bool runDlpStep = state.Config.Dlp != null && (state.Mode != InstallMode.Update || state.AnyWebAppToDeploy);
                int total = runDlpStep ? 8 : 7;

                // Step 1: Prerequisites (0% -> 25%)
                await RunStepAsync(
                    stepNumber: 1,
                    stepName: "Prerequisites Installation",
                    statusText: $"Step 1/{total}: Installing missing prerequisites (IIS, .NET Framework, URL Rewrite, ASP.NET Core Hosting)...",
                    hint: "Verify offline installers exist in the Prerequisites folder and that SetupWizard is running as Administrator.",
                    startPercent: 8,
                    endPercent: 25,
                    state: state,
                    totalSteps: total,
                    action: async () =>
                    {
                        await _prereqManager.InstallMissingPrerequisitesAsync(state, AppendLog, _cts.Token);
                    });

                // Step 2: Create Logs & Upgrade folders + Deploy Web Apps & Windows Services payloads (25% -> 48%)
                await RunStepAsync(
                    stepNumber: 2,
                    stepName: "Support Folders & Payload Deployment",
                    statusText: $"Step 2/{total}: Creating Logs & Upgrade folders and deploying web apps & services...",
                    hint: "Check free disk space, write permissions on the selected drive, and verify all payload files exist in Payloads\\.",
                    startPercent: 30,
                    endPercent: 48,
                    state: state,
                    totalSteps: total,
                    action: async () =>
                    {
                        await _deploymentService.EnsureSupportFoldersAsync(
                            state.LogsFolderPath,
                            state.UpgradeFolderPath,
                            serviceUser,
                            AppendLog,
                            _cts.Token);

                        var existingVersions = state.ExistingInstallation?.ComponentVersions;

                        if (state.Mode == InstallMode.Update)
                        {
                            AppendLog("Update mode: stopping selected IIS sites, app pools, and Windows Services before deploying updated files...");
                            await _iisConfigurator.StopSitesAndAppPoolsAsync(state, AppendLog, _cts.Token);
                            rollback.Register(
                                "Restart previously stopped IIS sites & app pools",
                                log => _iisConfigurator.StartSitesAndAppPoolsAsync(state, log, CancellationToken.None));

                            foreach (var svc in state.Config.WindowsServices)
                            {
                                if (state.ShouldDeployService(svc.ServiceName))
                                {
                                    await _serviceManager.StopServiceIfExistsAsync(svc.ServiceName, AppendLog);
                                }
                            }
                        }

                        string payloadsDir = Path.Combine(state.BaseDirectory, state.Config.PayloadsFolderName);

                        foreach (var app in state.Config.Apps)
                        {
                            if (!state.ShouldDeployWebApp(app))
                            {
                                AppendLog($"Skipping {app.Key} deployment (not selected for update).");
                                continue;
                            }

                            string target = state.GetWebAppTargetPath(app);
                            bool existedBefore = Directory.Exists(target);
                            string backup = null;
                            if (state.Mode == InstallMode.Update)
                            {
                                string oldVer = existingVersions != null && existingVersions.TryGetValue(app.Key, out string v) ? v : state.ExistingInstallation?.InstalledVersion;
                                backup = await _deploymentService.BackupDirectoryAsync(target, state.UpgradeFolderPath, app.Key, oldVer, AppendLog, _cts.Token);
                            }

                            await _deploymentService.DeployPayloadAsync(payloadsDir, app.PayloadName, target, AppendLog, _cts.Token);

                            if (!string.IsNullOrEmpty(backup))
                            {
                                string b = backup;
                                string key = app.Key;
                                rollback.Register($"Restore {key} from backup", log => _deploymentService.RestoreBackupAsync(b, target, log));
                            }
                            else if (!existedBefore)
                            {
                                rollback.Register($"Remove newly deployed folder '{target}'", log => DeleteDirectorySafeAsync(target, log));
                            }

                            await _deploymentService.GrantIisPermissionsAsync(target, AppendLog, _cts.Token, serviceUser);
                        }

                        foreach (var svc in state.Config.WindowsServices)
                        {
                            if (!state.ShouldDeployService(svc.ServiceName))
                            {
                                AppendLog($"Skipping Windows Service '{svc.ServiceName}' deployment (not selected for update).");
                                continue;
                            }

                            if (ConnectivityChecker.HasPayload(payloadsDir, svc.PayloadName))
                            {
                                string svcTarget = state.GetServiceTargetPath(svc);
                                bool existedBefore = Directory.Exists(svcTarget);
                                string svcBackup = null;
                                if (state.Mode == InstallMode.Update)
                                {
                                    string oldVer = existingVersions != null && existingVersions.TryGetValue(svc.ServiceName, out string v) ? v : state.ExistingInstallation?.InstalledVersion;
                                    svcBackup = await _deploymentService.BackupDirectoryAsync(svcTarget, state.UpgradeFolderPath, svc.ServiceName, oldVer, AppendLog, _cts.Token);
                                }
                                await _deploymentService.DeployPayloadAsync(payloadsDir, svc.PayloadName, svcTarget, AppendLog, _cts.Token);

                                if (!string.IsNullOrEmpty(svcBackup))
                                {
                                    string b = svcBackup;
                                    string t = svcTarget;
                                    string name = svc.ServiceName;
                                    rollback.Register($"Restore Windows Service '{name}' files from backup", log => _deploymentService.RestoreBackupAsync(b, t, log));
                                }
                                else if (!existedBefore)
                                {
                                    string t = svcTarget;
                                    rollback.Register($"Remove newly deployed service folder '{t}'", log => DeleteDirectorySafeAsync(t, log));
                                }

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
                    statusText: $"Step 3/{total}: Replacing tokens & updating web.config, appsettings.json, and service configs...",
                    hint: "Verify web.config, appsettings.json, and service *.exe.config are valid XML/JSON and not locked by another process.",
                    startPercent: 52,
                    endPercent: 60,
                    state: state,
                    totalSteps: total,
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

                        foreach (var app in state.Config.Apps)
                        {
                            if (!state.ShouldDeployWebApp(app))
                                continue;

                            bool isJson = app.Runtime == WebAppRuntime.AspNetCore;
                            string configFile = Path.Combine(state.GetWebAppTargetPath(app), app.ConfigFileName);
                            _configUpdater.UpdateConfigFileHybrid(
                                configFile,
                                isJson,
                                connStr,
                                app.ConnectionStringNames,
                                tokens,
                                AppendLog);

                            if (app.UseMachineKey && !isJson)
                            {
                                var (appliedValKey, appliedDecKey) = _configUpdater.EnsureStaticMachineKey(
                                    configFile,
                                    AppendLog,
                                    preserveExisting: state.Mode == InstallMode.Update,
                                    // Several .NET Framework apps on a fresh install share one key.
                                    overrideKey: state.ImportedMachineKey ?? (state.Mode == InstallMode.Update ? null : state.AppliedMachineKey));

                                state.AppliedMachineKey = new MachineKeyData
                                {
                                    ValidationKey = appliedValKey,
                                    DecryptionKey = appliedDecKey,
                                    Validation = state.ImportedMachineKey?.Validation ?? "HMACSHA256",
                                    Decryption = state.ImportedMachineKey?.Decryption ?? "AES"
                                };
                            }

                            _configUpdater.ApplyTopologySettings(configFile, isJson, state, AppendLog);
                        }

                        foreach (var svc in state.Config.WindowsServices)
                        {
                            if (!state.ShouldDeployService(svc.ServiceName))
                                continue;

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
                    statusText: $"Step 4/{total}: Executing database SQL script(s)...",
                    hint: "Verify SQL Server is reachable, credentials have DDL permissions, and Payloads\\Database\\*.sql scripts are valid.",
                    startPercent: 64,
                    endPercent: 72,
                    state: state,
                    totalSteps: total,
                    action: async () =>
                    {
                        if (!state.ShouldRunDatabaseUpdate)
                        {
                            AppendLog("Skipping database SQL migrations (not selected for update).");
                            return;
                        }
                        await _sqlScriptRunner.RunDatabaseScriptsAsync(state, AppendLog, _cts.Token);
                    });

                // Step 5: Grant Service Account Logon Right (if Windows Auth) & Configure IIS HTTPS Sites (72% -> 86%)
                await RunStepAsync(
                    stepNumber: 5,
                    stepName: "IIS Folders, HTTPS Sites & SSL Certificate",
                    statusText: $"Step 5/{total}: Configuring IIS folders, HTTPS websites, and App Pool identities...",
                    hint: "Verify IIS WebAdministration module is installed, the configured ports are not blocked, and the SSL certificate is valid.",
                    startPercent: 76,
                    endPercent: 86,
                    state: state,
                    totalSteps: total,
                    action: async () =>
                    {
                        if (state.HasCustomServiceAccount)
                        {
                            await _serviceManager.GrantLogOnAsServiceRightAsync(serviceUser, AppendLog, _cts.Token);
                        }
                        if (state.Mode == InstallMode.FreshInstall)
                        {
                            rollback.Register(
                                "Remove newly created IIS websites, app pools, SSL bindings & firewall rules",
                                log => _iisConfigurator.RemoveIisSitesAndAppPoolsAsync(state, log, CancellationToken.None));
                        }
                        await _iisConfigurator.ConfigureIisSitesAsync(state, AppendLog, _cts.Token);

                        if (state.IsTwoServerDeployment &&
                            !string.IsNullOrWhiteSpace(state.OtherServerIp) &&
                            !string.IsNullOrWhiteSpace(state.ApiFqdn))
                        {
                            string originalHosts = HostsFileManager.UpsertHostEntry(state.OtherServerIp, state.ApiFqdn, AppendLog);
                            rollback.Register(
                                $"Restore Windows hosts file (undo {state.OtherServerIp} -> {state.ApiFqdn})",
                                log =>
                                {
                                    HostsFileManager.RestoreContent(originalHosts, log);
                                    return Task.CompletedTask;
                                });
                        }
                    });

                // Step 6 (DLP server only): data protection certificate, agent endpoint + pin, bootstrap
                if (runDlpStep)
                {
                    await RunStepAsync(
                        stepNumber: 6,
                        stepName: "DLP Server Settings & Database Bootstrap",
                        statusText: $"Step 6/{total}: Configuring the data protection certificate, agent endpoint, and first administrator...",
                        hint: "Check the certificate store, that SQL Server is reachable with the configured credentials, and the bootstrap output above.",
                        startPercent: 86,
                        endPercent: 90,
                        state: state,
                        totalSteps: total,
                        action: async () =>
                        {
                            await _dlpConfigurator.EnsureDataProtectionCertificateAsync(state, AppendLog, _cts.Token);
                            await _dlpConfigurator.GrantPrivateKeyReadAsync(state, AppendLog, _cts.Token);
                            if (state.Dlp.PinServerCertificate && string.IsNullOrWhiteSpace(state.ResolvedCertThumbprint))
                                AppendLog("[WARN] No SSL certificate was configured in this run; the server TLS pin is left unchanged.");
                            else
                                state.Dlp.ServerPin = _dlpConfigurator.ComputeServerPin(state, AppendLog) ?? string.Empty;
                            await _dlpConfigurator.EnsureLogUploadFolderAsync(state, AppendLog, _cts.Token);
                            _dlpConfigurator.WriteAppSettings(state, AppendLog);
                            await _dlpConfigurator.ConfigureWindowsSignInAsync(state, AppendLog, _cts.Token);
                            await _dlpConfigurator.RunBootstrapAsync(state, AppendLog, _cts.Token);
                            state.SummaryNotes.Add($"DLP Mode:               {state.Dlp.Mode}");
                            state.SummaryNotes.Add($"Agent Endpoint:         {DlpConfigurator.BuildAgentPublicUrl(state)}");
                            if (!string.IsNullOrWhiteSpace(state.Dlp.ServerPin))
                                state.SummaryNotes.Add($"Server TLS Pin:         {state.Dlp.ServerPin}");
                            state.SummaryNotes.Add($"Data Protection Cert:   {state.Dlp.ResolvedDataProtectionThumbprint} (LocalMachine\\My)");
                            if (!string.IsNullOrWhiteSpace(state.Dlp.DataProtectionBackupPath))
                                state.SummaryNotes.Add($"Data Protection Backup: {state.Dlp.DataProtectionBackupPath}  <- move it to offline storage");
                            // The sites started in step 5 before these settings existed.
                            await _iisConfigurator.StartSitesAndAppPoolsAsync(state, AppendLog, _cts.Token, recycle: true);
                        });
                }

                // Install Windows Services (86% -> 96%)
                await RunStepAsync(
                    stepNumber: runDlpStep ? 7 : 6,
                    stepName: "Windows Services Installation",
                    statusText: $"Step {(runDlpStep ? 7 : 6)}/{total}: Installing Windows Services...",
                    hint: "Verify service executables exist in target folders and Service Account credentials (if Windows Auth) are valid.",
                    startPercent: 90,
                    endPercent: 96,
                    state: state,
                    totalSteps: total,
                    action: async () =>
                    {
                        foreach (var svc in state.Config.WindowsServices)
                        {
                            if (!state.ShouldDeployService(svc.ServiceName))
                            {
                                AppendLog($"Skipping Windows Service '{svc.ServiceName}' registration (not selected for update).");
                                continue;
                            }

                            string svcDir = state.GetServiceTargetPath(svc);
                            if (state.Mode == InstallMode.FreshInstall)
                            {
                                string svcName = svc.ServiceName;
                                rollback.Register(
                                    $"Stop & remove newly registered Windows Service '{svcName}'",
                                    log => _serviceManager.StopAndRemoveServiceAsync(svcName, log, CancellationToken.None));
                            }
                            await _serviceManager.InstallOrUpdateServiceAsync(
                                svc,
                                svcDir,
                                serviceUser,
                                servicePass,
                                AppendLog,
                                _cts.Token);
                        }
                    });

                // Finalize
                await RunStepAsync(
                    stepNumber: total,
                    stepName: "Finalization",
                    statusText: $"Step {total}/{total}: Finalizing installation...",
                    hint: "Review the setup log for any finalization issues.",
                    startPercent: 98,
                    endPercent: 100,
                    state: state,
                    totalSteps: total,
                    action: () =>
                    {
                        state.InstallationSucceeded = true;
                        state.SummaryNotes.Add($"IIS WWW Root Folder:    {state.IisWwwRootPath}");
                        foreach (var app in state.Config.Apps)
                        {
                            state.SummaryNotes.Add($"{app.Key} ({app.RuntimeLabel}): {state.GetWebAppTargetPath(app)} (https://localhost:{app.Port})");
                            foreach (var vdir in app.VirtualDirectories ?? new System.Collections.Generic.List<VirtualDirectoryConfig>())
                                state.SummaryNotes.Add($"  Virtual Directory: https://localhost:{app.Port}/{vdir.Name} -> {IisConfigurator.ResolveVirtualDirectoryPath(state, vdir)}");
                            if (app.UseMachineKey)
                                state.SummaryNotes.Add($"  Machine Key: static AES/HMACSHA256 in {app.ConfigFileName}");
                        }
                        state.SummaryNotes.Add($"Logs Folder:            {state.LogsFolderPath}");
                        state.SummaryNotes.Add($"Upgrade Files Folder:   {state.UpgradeFolderPath}");
                        state.SummaryNotes.Add($"Windows Services:       {string.Join(", ", state.Config.WindowsServices.ConvertAll(s => s.ServiceName))}");
                        state.SummaryNotes.Add($"Database Configured:    {state.DbServer},{state.DbPort} / {state.DbName} (Scripts Executed: {state.RunDatabaseScripts})");
                        if (state.HasCustomServiceAccount)
                        {
                            state.SummaryNotes.Add($"Service Account Identity: {state.ServiceAccountUsername} (applied to IIS App Pools & Windows Services)");
                        }
                        state.SummaryNotes.Add($"SSL Cert Thumbprint:    {state.ResolvedCertThumbprint}");
                        state.SummaryNotes.Add($"API FQDN / BE FQDN:     {state.ApiFqdn} / {state.BeFqdn}");
                        if (state.IsTwoServerDeployment)
                        {
                            state.SummaryNotes.Add($"Two-Server Peer IP:     {state.OtherServerIp} (mapped to {state.ApiFqdn} in Windows hosts file)");
                        }

                        InstallationDetector.SaveReceipt(state, AppendLog);
                        AppendLog("=== INSTALLATION COMPLETED SUCCESSFULLY ===");
                        return Task.CompletedTask;
                    });

                outcome = SetupOutcome.Success;
                rollback.Clear();
            }
            catch (OperationCanceledException)
            {
                outcome = SetupOutcome.Cancelled;
                AppendLog("=== INSTALLATION CANCELLED BY USER ===");
                state.SummaryNotes.Add("Installation was cancelled by the user.");
                await ExecuteRollbackAndReportAsync(rollback, state);
                SetStep("Installation cancelled (changes rolled back).", 0);
            }
            catch (InstallStepException stepEx)
            {
                outcome = SetupOutcome.Failed;
                fatalException = stepEx;
                await ExecuteRollbackAndReportAsync(rollback, state);
                SetStep($"Step {stepEx.StepNumber}/7 ({stepEx.StepName}) failed (rolled back): {stepEx.InnerException?.Message ?? stepEx.Message}", 0);
            }
            catch (Exception ex)
            {
                outcome = SetupOutcome.Failed;
                fatalException = ex;
                _activeLogger?.Error("Unexpected fatal error during installation.", ex);
                AppendLog($"[FATAL ERROR] {ex}");
                state.SummaryNotes.Add($"Unexpected Error: {ex.Message}");
                await ExecuteRollbackAndReportAsync(rollback, state);
                SetStep($"Installation failed (rolled back): {ex.Message}", 0);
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
            var rollback = new RollbackManager();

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
                        var dirsToRemove = new System.Collections.Generic.List<string>();
                        foreach (var app in state.Config.Apps)
                        {
                            string recorded = null;
                            state.ExistingInstallation?.AppPaths.TryGetValue(app.Key, out recorded);
                            dirsToRemove.Add(string.IsNullOrWhiteSpace(recorded) ? state.GetWebAppTargetPath(app) : recorded);
                        }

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
                        if (!string.IsNullOrWhiteSpace(state.ApiFqdn))
                        {
                            HostsFileManager.RemoveManagedEntry(state.ApiFqdn, AppendLog);
                        }
                        InstallationDetector.RemoveReceipt(state.Config.ProductName, AppendLog);
                        state.InstallationSucceeded = true;
                        state.SummaryNotes.Add($"Uninstalled {state.Config.ProductName}.");
                        state.SummaryNotes.Add($"Removed IIS Websites: {string.Join(", ", state.Config.Apps.Select(state.GetSiteName))}");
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

        private async Task ExecuteRollbackAndReportAsync(RollbackManager rollback, InstallState state)
        {
            if (rollback == null || rollback.PendingCount == 0)
                return;

            SetStep("Error detected — rolling back changes...", 0);
            var rbSummary = await rollback.ExecuteRollbackAsync(AppendLog);
            state.SummaryNotes.Add($"Rollback    : Executed {rbSummary.TotalActions} undo action(s) ({rbSummary.Succeeded} succeeded, {rbSummary.Failed} warning(s)).");
            state.SummaryNotes.Add("Note        : OS prerequisites and SQL database data are intentionally preserved during rollback.");
        }

        private static Task DeleteDirectorySafeAsync(string path, Action<string> log)
        {
            return Task.Run(() =>
            {
                if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                    log?.Invoke($"Removed folder: {path}");
                }
            });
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
