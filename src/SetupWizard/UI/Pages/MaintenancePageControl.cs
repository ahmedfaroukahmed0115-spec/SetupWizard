using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using DevExpress.XtraLayout;
using SetupWizard.Models;
using SetupWizard.Services;

namespace SetupWizard.UI.Pages
{
    public class MaintenancePageControl : XtraUserControl
    {
        private LabelControl _lblHeader;
        private MemoEdit _txtDetected;
        private RadioGroup _rgMode;
        private CheckEdit _chkRemoveDataFolders;
        private InstallState _state;

        public MaintenancePageControl()
        {
            InitializeUi();
        }

        private void InitializeUi()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(12);

            var layout = new LayoutControl { Dock = DockStyle.Fill };
            layout.BeginUpdate();

            _lblHeader = new LabelControl
            {
                Text = "An existing installation was detected on this machine. Choose whether you want to update/repair it or uninstall it:",
                AutoSizeMode = LabelAutoSizeMode.Vertical,
                Appearance = { Font = new Font("Segoe UI", 10f, FontStyle.Bold), ForeColor = Color.SteelBlue }
            };

            _txtDetected = new MemoEdit { MinimumSize = new Size(200, 120) };
            _txtDetected.Properties.ReadOnly = true;
            _txtDetected.Properties.Appearance.Font = new Font("Consolas", 9.5f);

            _rgMode = new RadioGroup();
            _rgMode.Properties.Items.Add(new RadioGroupItem(
                InstallMode.Update,
                "Update / Repair — Redeploy application files, refresh configs, and update IIS & Windows Services"));
            _rgMode.Properties.Items.Add(new RadioGroupItem(
                InstallMode.Uninstall,
                "Uninstall — Stop and remove Windows Services, IIS websites, App Pools, and deployed application files"));
            _rgMode.EditValue = InstallMode.Update;
            _rgMode.SelectedIndexChanged += (s, e) => UpdateOptionStates();

            _chkRemoveDataFolders = new CheckEdit
            {
                Text = "Also delete Logs and UpgradeFiles folders during uninstall (unchecked preserves logs & upgrade files)",
                Checked = false
            };

            var root = layout.Root;
            root.GroupBordersVisible = false;
            root.AddItem("", _lblHeader).TextVisible = false;

            var detectedItem = root.AddItem("Detected Existing Components:", _txtDetected);
            detectedItem.TextLocation = DevExpress.Utils.Locations.Top;

            var actionGroup = root.AddGroup("Select Maintenance Action");
            actionGroup.AddItem("", _rgMode).TextVisible = false;
            actionGroup.AddItem("", _chkRemoveDataFolders).TextVisible = false;

            layout.EndUpdate();
            Controls.Add(layout);
        }

        public void LoadState(InstallState state)
        {
            _state = state;
            var info = state.ExistingInstallation;

            var sb = new StringBuilder();
            if (info != null)
            {
                if (!string.IsNullOrWhiteSpace(info.InstalledVersion))
                    sb.AppendLine($"Installed Version : {info.InstalledVersion}");
                if (!string.IsNullOrWhiteSpace(info.InstalledAt))
                    sb.AppendLine($"Installed At      : {info.InstalledAt}");
                if (!string.IsNullOrWhiteSpace(info.SelectedDrive))
                    sb.AppendLine($"Drive / Root      : {state.RootInstallPath}");
                if (!string.IsNullOrWhiteSpace(info.AtharAdminPortalPath))
                    sb.AppendLine($"Portal Path       : {info.AtharAdminPortalPath}");
                if (!string.IsNullOrWhiteSpace(info.AtharAPIPath))
                    sb.AppendLine($"API Path          : {info.AtharAPIPath}");

                if (info.DetectedComponents.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("Detected Components:");
                    foreach (string comp in info.DetectedComponents)
                    {
                        sb.AppendLine($"  • {comp}");
                    }
                }
            }

            _txtDetected.Text = sb.ToString().TrimEnd();
            _rgMode.EditValue = state.Mode == InstallMode.Uninstall ? InstallMode.Uninstall : InstallMode.Update;
            _chkRemoveDataFolders.Checked = state.RemoveDataFoldersOnUninstall;
            UpdateOptionStates();
        }

        private void UpdateOptionStates()
        {
            bool isUninstall = _rgMode.EditValue is InstallMode m && m == InstallMode.Uninstall;
            _chkRemoveDataFolders.Enabled = isUninstall;
        }

        public void SaveToState(InstallState state)
        {
            state.Mode = _rgMode.EditValue is InstallMode m ? m : InstallMode.Update;
            state.RemoveDataFoldersOnUninstall = _chkRemoveDataFolders.Checked;
        }
    }
}
