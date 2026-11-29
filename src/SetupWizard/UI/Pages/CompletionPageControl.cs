using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using DevExpress.XtraLayout;
using SetupWizard.Models;

namespace SetupWizard.UI.Pages
{
    public class CompletionPageControl : XtraUserControl
    {
        private LabelControl _lblHeadline;
        private MemoEdit _txtSummary;
        private HyperlinkLabelControl _lnkAtharAdminPortal;
        private HyperlinkLabelControl _lnkAtharAPI;
        private SimpleButton _btnOpenLog;
        private SimpleButton _btnOpenLogFolder;
        private SimpleButton _btnExportMachineKey;
        private InstallState _state;

        public CompletionPageControl()
        {
            InitializeUi();
        }

        private void InitializeUi()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(12);

            var layout = new LayoutControl { Dock = DockStyle.Fill };
            layout.BeginUpdate();

            _lblHeadline = new LabelControl
            {
                AutoSizeMode = LabelAutoSizeMode.Vertical,
                Appearance = { Font = new Font("Segoe UI", 12f, FontStyle.Bold) }
            };

            _txtSummary = new MemoEdit { MinimumSize = new Size(200, 150) };
            _txtSummary.Properties.ReadOnly = true;
            _txtSummary.Properties.Appearance.Font = new Font("Consolas", 9.5f);

            _lnkAtharAdminPortal = new HyperlinkLabelControl { Text = "Open .NET Framework 4.8 App (https://localhost:443)" };
            _lnkAtharAdminPortal.HyperlinkClick += (s, e) => OpenUrl($"https://localhost:{_state?.Config.AtharAdminPortal.Port ?? 443}");

            _lnkAtharAPI = new HyperlinkLabelControl { Text = "Open .NET Core 8 App (https://localhost:440)" };
            _lnkAtharAPI.HyperlinkClick += (s, e) => OpenUrl($"https://localhost:{_state?.Config.AtharAPI.Port ?? 440}");

            _btnOpenLog = new SimpleButton { Text = "Open Setup Log File", Height = 30 };
            _btnOpenLog.Click += (s, e) =>
            {
                if (_state != null && !string.IsNullOrWhiteSpace(_state.LogFilePath) && File.Exists(_state.LogFilePath))
                {
                    Process.Start(new ProcessStartInfo(_state.LogFilePath) { UseShellExecute = true });
                }
                else
                {
                    XtraMessageBox.Show("Setup log file could not be found.", "Log Not Found", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            _btnOpenLogFolder = new SimpleButton { Text = "Open Setup Logs Folder", Height = 30 };
            _btnOpenLogFolder.Click += (s, e) =>
            {
                string folder = _state != null && !string.IsNullOrWhiteSpace(_state.LogFilePath)
                    ? Path.GetDirectoryName(_state.LogFilePath)
                    : null;
                if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
                {
                    Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
                }
            };

            _btnExportMachineKey = new SimpleButton { Text = "Export Machine Key (for Load Balancer)...", Height = 30 };
            _btnExportMachineKey.Click += (s, e) =>
            {
                if (_state?.AppliedMachineKey == null || !_state.AppliedMachineKey.IsValid)
                {
                    XtraMessageBox.Show("No machine key was configured in this session.", "Export Machine Key", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                using (var dlg = new SaveFileDialog
                {
                    Title = "Export Shared Machine Key for Load-Balanced Servers",
                    Filter = "Machine Key JSON (*.json)|*.json|Machine Key XML (*.xml)|*.xml",
                    FileName = "AtharAdminPortal_MachineKey.json"
                })
                {
                    if (dlg.ShowDialog() == DialogResult.OK)
                    {
                        try
                        {
                            Services.ConfigUpdater.ExportMachineKeyToFile(dlg.FileName, _state.AppliedMachineKey);
                            XtraMessageBox.Show(
                                $"Machine key exported successfully to:\n{dlg.FileName}\n\nImport this file on your second server (Step 5) so both servers share the same key under your load balancer.",
                                "Machine Key Exported",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Information);
                        }
                        catch (Exception ex)
                        {
                            XtraMessageBox.Show($"Failed to export machine key: {ex.Message}", "Export Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }
                }
            };

            var root = layout.Root;
            root.GroupBordersVisible = false;
            root.AddItem("", _lblHeadline).TextVisible = false;

            var summaryItem = root.AddItem("Installation Summary:", _txtSummary);
            summaryItem.TextLocation = DevExpress.Utils.Locations.Top;

            var linksGroup = root.AddGroup("Quick Launch");
            linksGroup.AddItem("", _lnkAtharAdminPortal).TextVisible = false;
            linksGroup.AddItem("", _lnkAtharAPI).TextVisible = false;
            linksGroup.AddItem("", _btnOpenLog).TextVisible = false;
            linksGroup.AddItem("", _btnOpenLogFolder).TextVisible = false;
            linksGroup.AddItem("", _btnExportMachineKey).TextVisible = false;

            layout.EndUpdate();
            Controls.Add(layout);
        }

        public void LoadSummary(InstallState state)
        {
            _state = state;
            if (state.InstallationSucceeded)
            {
                if (state.Mode == Services.InstallMode.Uninstall)
                    _lblHeadline.Text = $"{state.Config.ProductName} has been uninstalled successfully!";
                else if (state.Mode == Services.InstallMode.Update)
                    _lblHeadline.Text = $"{state.Config.ProductName} has been updated and configured successfully!";
                else
                    _lblHeadline.Text = $"{state.Config.ProductName} has been installed and configured successfully!";

                _lblHeadline.Appearance.ForeColor = Color.ForestGreen;
            }
            else
            {
                string action = state.Mode == Services.InstallMode.Uninstall ? "Uninstall" : "Installation";
                _lblHeadline.Text = $"{action} did not complete. Review the log below for details.";
                _lblHeadline.Appearance.ForeColor = Color.Firebrick;
            }

            bool showAppLinks = state.InstallationSucceeded && state.Mode != Services.InstallMode.Uninstall;
            _lnkAtharAdminPortal.Text = $"Open .NET Framework 4.8 App (https://localhost:{state.Config.AtharAdminPortal.Port})";
            _lnkAtharAPI.Text = $"Open .NET Core 8 App (https://localhost:{state.Config.AtharAPI.Port})";
            _lnkAtharAdminPortal.Enabled = showAppLinks;
            _lnkAtharAPI.Enabled = showAppLinks;
            _btnExportMachineKey.Enabled = showAppLinks && state.AppliedMachineKey != null && state.AppliedMachineKey.IsValid;

            string logInfo = $"Setup Log File: {state.LogFilePath}";
            if (!string.IsNullOrWhiteSpace(state.SecondaryLogFilePath))
            {
                logInfo += Environment.NewLine + $"Log Copy:       {state.SecondaryLogFilePath}";
            }

            _txtSummary.Text = string.Join(Environment.NewLine, state.SummaryNotes)
                + Environment.NewLine + Environment.NewLine
                + logInfo;
        }

        private static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                XtraMessageBox.Show($"Could not open URL: {ex.Message}", "Launch Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
