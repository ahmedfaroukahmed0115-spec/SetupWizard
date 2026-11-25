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

            _txtSummary = new MemoEdit();
            _txtSummary.Properties.ReadOnly = true;
            _txtSummary.Properties.Appearance.Font = new Font("Consolas", 9.5f);

            _lnkAtharAdminPortal = new HyperlinkLabelControl { Text = "Open .NET Framework 4.8 App (https://localhost:443)" };
            _lnkAtharAdminPortal.HyperlinkClick += (s, e) => OpenUrl($"https://localhost:{_state?.Config.AtharAdminPortal.Port ?? 443}");

            _lnkAtharAPI = new HyperlinkLabelControl { Text = "Open .NET Core 8 App (https://localhost:440)" };
            _lnkAtharAPI.HyperlinkClick += (s, e) => OpenUrl($"https://localhost:{_state?.Config.AtharAPI.Port ?? 440}");

            _btnOpenLog = new SimpleButton { Text = "Open Installation Log", Height = 30 };
            _btnOpenLog.Click += (s, e) =>
            {
                if (_state != null && File.Exists(_state.LogFilePath))
                {
                    Process.Start(new ProcessStartInfo(_state.LogFilePath) { UseShellExecute = true });
                }
            };

            var root = layout.Root;
            root.GroupBordersVisible = false;
            root.AddItem("", _lblHeadline).TextVisible = false;

            var summaryItem = root.AddItem("Installation Summary:", _txtSummary);
            summaryItem.TextLocation = DevExpress.Utils.Locations.Top;
            summaryItem.SizeConstraintsType = SizeConstraintsType.Custom;
            summaryItem.MinSize = new Size(200, 150);

            var linksGroup = root.AddGroup("Quick Launch");
            linksGroup.AddItem("", _lnkAtharAdminPortal).TextVisible = false;
            linksGroup.AddItem("", _lnkAtharAPI).TextVisible = false;
            linksGroup.AddItem("", _btnOpenLog).TextVisible = false;

            layout.EndUpdate();
            Controls.Add(layout);
        }

        public void LoadSummary(InstallState state)
        {
            _state = state;
            if (state.InstallationSucceeded)
            {
                _lblHeadline.Text = $"{state.Config.ProductName} has been installed and configured successfully!";
                _lblHeadline.Appearance.ForeColor = Color.ForestGreen;
            }
            else
            {
                _lblHeadline.Text = "Installation did not complete. Review the log below for details.";
                _lblHeadline.Appearance.ForeColor = Color.Firebrick;
            }

            _lnkAtharAdminPortal.Text = $"Open .NET Framework 4.8 App (https://localhost:{state.Config.AtharAdminPortal.Port})";
            _lnkAtharAPI.Text = $"Open .NET Core 8 App (https://localhost:{state.Config.AtharAPI.Port})";
            _lnkAtharAdminPortal.Enabled = state.InstallationSucceeded;
            _lnkAtharAPI.Enabled = state.InstallationSucceeded;

            _txtSummary.Text = string.Join(Environment.NewLine, state.SummaryNotes)
                + Environment.NewLine + Environment.NewLine
                + $"Log file: {state.LogFilePath}";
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
