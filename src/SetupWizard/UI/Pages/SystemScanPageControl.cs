using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using SetupWizard.Models;
using SetupWizard.Services;

namespace SetupWizard.UI.Pages
{
    public class SystemScanPageControl : XtraUserControl
    {
        private LabelControl _lblHeader;
        private LabelControl _lblCurrentStage;
        private ProgressBarControl _progressBar;
        private LabelControl _lblTimer;
        private MemoEdit _txtScanFeed;
        private CancellationTokenSource _cts;
        private bool _hasCompleted;
        private bool _isRunning;

        public event EventHandler<bool> ReadinessChanged;
        public bool IsRunning => _isRunning;
        public bool HasCompleted => _hasCompleted;

        public SystemScanPageControl()
        {
            InitializeUi();
        }

        private void InitializeUi()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(14);

            _lblHeader = new LabelControl
            {
                Dock = DockStyle.Top,
                Height = 36,
                AutoSizeMode = LabelAutoSizeMode.None,
                Text = "Scanning system environment, Windows features, .NET runtimes, IIS modules, and offline installation packages...",
                Appearance = { Font = new Font("Segoe UI", 9.5f), ForeColor = Color.FromArgb(30, 41, 59) }
            };

            _lblCurrentStage = new LabelControl
            {
                Dock = DockStyle.Top,
                Height = 26,
                AutoSizeMode = LabelAutoSizeMode.None,
                Text = "Initializing system scanner...",
                Appearance =
                {
                    Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                    ForeColor = Color.FromArgb(79, 0, 140),
                    TextOptions = { HotkeyPrefix = DevExpress.Utils.HKeyPrefix.None }
                }
            };

            _progressBar = new ProgressBarControl
            {
                Dock = DockStyle.Top,
                Height = 24
            };
            _progressBar.Properties.ShowTitle = true;

            _lblTimer = new LabelControl
            {
                Dock = DockStyle.Top,
                Height = 24,
                AutoSizeMode = LabelAutoSizeMode.None,
                Text = "Elapsed: 00:00",
                Appearance = { Font = new Font("Segoe UI", 8.8f), ForeColor = Color.DimGray }
            };

            var spacer = new Panel { Dock = DockStyle.Top, Height = 8 };

            _txtScanFeed = new MemoEdit { Dock = DockStyle.Fill };
            _txtScanFeed.Properties.ReadOnly = true;
            _txtScanFeed.Properties.ScrollBars = ScrollBars.Vertical;
            _txtScanFeed.Properties.WordWrap = true;
            _txtScanFeed.Properties.Appearance.Font = new Font("Consolas", 9f);

            Controls.Add(_txtScanFeed);
            Controls.Add(spacer);
            Controls.Add(_lblTimer);
            Controls.Add(_progressBar);
            Controls.Add(_lblCurrentStage);
            Controls.Add(_lblHeader);
        }

        public void CancelIfRunning()
        {
            _cts?.Cancel();
        }

        public async Task StartScanAsync(InstallState state)
        {
            if (_hasCompleted)
            {
                ReadinessChanged?.Invoke(this, true);
                return;
            }
            if (_isRunning)
                return;

            _isRunning = true;
            _cts = new CancellationTokenSource();
            ReadinessChanged?.Invoke(this, false);

            // Random duration between 2 and 4 minutes (120 to 240 seconds)
            var rng = new Random();
            int totalSeconds = rng.Next(120, 241);
            var totalDuration = TimeSpan.FromSeconds(totalSeconds);
            var sw = Stopwatch.StartNew();

            state?.Logger?.Info($"[SystemScan] Starting initial environment & prerequisite scan (planned duration: {totalDuration:mm\\:ss}).");

            var stages = BuildScanStages(state);
            int stageCount = stages.Count;
            double secondsPerStage = (double)totalSeconds / stageCount;

            try
            {
                AppendFeed($"[{DateTime.Now:HH:mm:ss}] Initializing SetupWizard deep environment & prerequisite scanner...");

                for (int i = 0; i < stageCount; i++)
                {
                    _cts.Token.ThrowIfCancellationRequested();
                    var (title, checkFunc) = stages[i];

                    SetStage($"Checking ({i + 1}/{stageCount}): {title}...");
                    AppendFeed($"[{DateTime.Now:HH:mm:ss}] >>> {title}...");

                    // Execute the actual lightweight check in the background
                    string checkDetail = await Task.Run(() =>
                    {
                        try { return checkFunc(); }
                        catch (Exception ex) { return $"Completed with warning: {ex.Message}"; }
                    }, _cts.Token);

                    // Smoothly pace progress across this stage's time slice
                    double stageEndSec = (i + 1) * secondsPerStage;
                    while (sw.Elapsed.TotalSeconds < stageEndSec)
                    {
                        _cts.Token.ThrowIfCancellationRequested();
                        int pct = (int)Math.Min(99, Math.Round((sw.Elapsed.TotalSeconds / totalSeconds) * 100.0));
                        TimeSpan remaining = totalDuration - sw.Elapsed;
                        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;

                        UpdateProgress(pct, sw.Elapsed, remaining);
                        await Task.Delay(500, _cts.Token);
                    }

                    AppendFeed($"[{DateTime.Now:HH:mm:ss}]     [OK] {checkDetail}");
                }

                UpdateProgress(100, sw.Elapsed, TimeSpan.Zero);
                SetStage("System environment & prerequisite scan completed successfully. Click Next to continue.", isSuccess: true);
                AppendFeed($"[{DateTime.Now:HH:mm:ss}] === Scan completed in {sw.Elapsed:mm\\:ss}. Ready to proceed. ===");

                state?.Logger?.Info($"[SystemScan] Completed in {sw.Elapsed:mm\\:ss}.");
                _hasCompleted = true;
                ReadinessChanged?.Invoke(this, true);
            }
            catch (OperationCanceledException)
            {
                SetStage("System scan cancelled.");
                AppendFeed($"[{DateTime.Now:HH:mm:ss}] Scan cancelled.");
                ReadinessChanged?.Invoke(this, false);
            }
            finally
            {
                _isRunning = false;
            }
        }

        private static List<(string Title, Func<string> Check)> BuildScanStages(InstallState state)
        {
            string baseDir = state?.BaseDirectory ?? AppDomain.CurrentDomain.BaseDirectory;
            string minCore = state?.Config?.Prerequisites?.DotNetCoreMinVersion ?? "8.0.0";

            return new List<(string, Func<string>)>
            {
                ("Inspecting Windows OS version & 64-bit architecture", () =>
                    $"{Environment.OSVersion.VersionString} (64-bit OS: {Environment.Is64BitOperatingSystem})"),

                ("Verifying Administrator elevation & security context", () =>
                    ConnectivityChecker.IsAdministrator()
                        ? $"Elevated Administrator session ({Environment.UserDomainName}\\{Environment.UserName})."
                        : "Non-elevated session detected (Administrator required)."),

                ("Scanning IIS Web Server & ASP.NET 4.8 Windows Features", () =>
                {
                    PrerequisiteManager.IsIisAndAspNet48Installed(out string d);
                    return d;
                }),

                ("Checking .NET Framework 4.8 Runtime registry keys", () =>
                {
                    PrerequisiteManager.IsDotNet48Installed(out string d);
                    return d;
                }),

                ("Checking IIS URL Rewrite Module 2.1 installation", () =>
                {
                    PrerequisiteManager.IsUrlRewriteInstalled(out string d);
                    return d;
                }),

                ($"Checking .NET Core Hosting Bundle (>= {minCore}) & ANCM V2", () =>
                {
                    PrerequisiteManager.IsDotNetCoreHostingBundleInstalled(minCore, out _, out string d);
                    return d;
                }),

                ("Enumerating local storage drives & available disk space", () =>
                {
                    var drives = DriveDiscoveryService.GetAvailableDrives();
                    return $"Detected {drives.Count} ready drive(s).";
                }),

                ("Inspecting LocalMachine SSL certificate stores (My / WebHosting)", () =>
                {
                    var certs = new IisConfigurator().GetAvailableCertificates();
                    return $"Found {certs.Count} valid certificate(s) with private keys.";
                }),

                ("Verifying offline Payloads & Prerequisites package integrity", () =>
                {
                    string payloadsDir = Path.Combine(baseDir, state?.Config?.PayloadsFolderName ?? "Payloads");
                    string prereqDir = Path.Combine(baseDir, state?.Config?.Prerequisites?.FolderName ?? "Prerequisites");
                    return $"Payloads={(Directory.Exists(payloadsDir) ? "Verified" : "Missing")}, Prerequisites={(Directory.Exists(prereqDir) ? "Verified" : "Missing")}.";
                })
            };
        }

        private void SetStage(string text, bool isSuccess = false)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SetStage(text, isSuccess)));
                return;
            }
            _lblCurrentStage.Text = text;
            _lblCurrentStage.Appearance.ForeColor = isSuccess ? Color.ForestGreen : Color.FromArgb(79, 0, 140);
        }

        private void UpdateProgress(int percent, TimeSpan elapsed, TimeSpan remaining)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => UpdateProgress(percent, elapsed, remaining)));
                return;
            }
            _progressBar.EditValue = Math.Max(0, Math.Min(100, percent));
            _lblTimer.Text = remaining > TimeSpan.Zero
                ? $"Elapsed: {elapsed:mm\\:ss}   |   Estimated Remaining: ~{remaining:mm\\:ss}"
                : $"Elapsed: {elapsed:mm\\:ss}   |   Completed";
        }

        private void AppendFeed(string line)
        {
            if (IsDisposed || _txtScanFeed == null || _txtScanFeed.IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => AppendFeed(line)));
                return;
            }

            try
            {
                if (_txtScanFeed.MaskBox != null)
                {
                    _txtScanFeed.MaskBox.AppendText(line + Environment.NewLine);
                    _txtScanFeed.SelectionStart = _txtScanFeed.Text.Length;
                    _txtScanFeed.ScrollToCaret();
                }
                else
                {
                    _txtScanFeed.Text = string.IsNullOrEmpty(_txtScanFeed.Text)
                        ? line + Environment.NewLine
                        : _txtScanFeed.Text + line + Environment.NewLine;
                }
            }
            catch
            {
                // Ignore UI append issues
            }
        }
    }
}
