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
            if (IsRunning) return;

            IsRunning = true;
            _cts = new CancellationTokenSource();
            _logBuffer.Clear();
            _txtLog.Text = string.Empty;
            state.SummaryNotes.Clear();
            state.InstallationSucceeded = false;

            string logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "SetupWizard",
                "Logs");
            Directory.CreateDirectory(logDir);
            state.LogFilePath = Path.Combine(logDir, $"install_{DateTime.Now:yyyyMMdd_HHmmss}.log");

            string serviceUser = state.HasCustomServiceAccount ? state.ServiceAccountUsername : null;
            string servicePass = state.HasCustomServiceAccount ? state.ServiceAccountPassword : null;

            try
            {
                // Step 1: Prerequisites (0% -> 25%)
                SetStep("Step 1/7: Installing missing prerequisites (IIS, .NET 4.8, URL Rewrite, .NET 8 Hosting)...", 8);
                await _prereqManager.InstallMissingPrerequisitesAsync(state, AppendLog, _cts.Token);
                SetProgress(25);

                // Step 2: Create Logs & Upgrade folders + Deploy Web Apps & Windows Services payloads (25% -> 48%)
                SetStep("Step 2/7: Creating Logs & Upgrade folders and deploying web apps & services...", 30);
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
                SetProgress(48);

                // Step 3: Patch web.config, appsettings.json, and .NET 4.8 service *.exe.config files (48% -> 60%)
                SetStep("Step 3/7: Replacing tokens & updating web.config, appsettings.json, and service configs...", 52);
                string connStr = SqlConnectionTester.BuildConnectionString(
                    state.DbServer,
                    state.DbPort,
                    state.DbName,
                    state.DbUseWindowsAuth,
                    state.DbUsername,
                    state.DbPassword,
                    state.DbTrustServerCertificate);

                var tokens = ConfigUpdater.BuildTokenMap(state);

                _configUpdater.UpdateConfigFileHybrid(
                    Path.Combine(state.AtharAdminPortalTargetPath, "web.config"),
                    isJson: false,
                    connStr,
                    state.Config.AtharAdminPortal.ConnectionStringNames,
                    tokens,
                    AppendLog);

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
                SetProgress(60);

                // Step 4: Execute SQL Scripts against Database (60% -> 72%)
                SetStep("Step 4/7: Executing database SQL script(s)...", 64);
                await _sqlScriptRunner.RunDatabaseScriptsAsync(state, AppendLog, _cts.Token);
                SetProgress(72);

                // Step 5: Grant Service Account Logon Right (if Windows Auth) & Configure IIS HTTPS Sites (72% -> 86%)
                SetStep("Step 5/7: Configuring IIS HTTPS Websites (Port 443 & Port 440) and App Pool identities...", 76);
                if (state.HasCustomServiceAccount)
                {
                    await _serviceManager.GrantLogOnAsServiceRightAsync(serviceUser, AppendLog, _cts.Token);
                }
                await _iisConfigurator.ConfigureIisSitesAsync(state, AppendLog, _cts.Token);
                SetProgress(86);

                // Step 6: Install 2 Windows Services (86% -> 96%)
                SetStep("Step 6/7: Installing Windows Services...", 90);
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
                SetProgress(96);

                // Step 7: Finalize
                SetStep("Step 7/7: Finalizing installation...", 100);
                state.InstallationSucceeded = true;
                state.SummaryNotes.Add($".NET Framework 4.8 App: {state.AtharAdminPortalTargetPath} (https://localhost:{state.Config.AtharAdminPortal.Port})");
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

                AppendLog("=== INSTALLATION COMPLETED SUCCESSFULLY ===");
            }
            catch (OperationCanceledException)
            {
                AppendLog("=== INSTALLATION CANCELLED BY USER ===");
                SetStep("Installation cancelled.", 0);
            }
            catch (Exception ex)
            {
                AppendLog($"[FATAL ERROR] {ex}");
                SetStep($"Installation failed: {ex.Message}", 0);
                state.SummaryNotes.Add($"Error: {ex.Message}");
            }
            finally
            {
                try
                {
                    File.WriteAllText(state.LogFilePath, _logBuffer.ToString());
                }
                catch
                {
                    // Ignore log file write error
                }

                IsRunning = false;
                InstallationFinished?.Invoke(this, state.InstallationSucceeded);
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
            _txtLog.MaskBox.AppendText(line + Environment.NewLine);
            _txtLog.SelectionStart = _txtLog.Text.Length;
            _txtLog.ScrollToCaret();
        }
    }
}
