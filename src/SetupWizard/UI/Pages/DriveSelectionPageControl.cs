using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using DevExpress.XtraLayout;
using SetupWizard.Models;
using SetupWizard.Services;

namespace SetupWizard.UI.Pages
{
    public class DriveSelectionPageControl : XtraUserControl
    {
        private ComboBoxEdit _cmbDrives;
        private SimpleButton _btnRefreshDrives;
        private TextEdit _txtRootFolder;
        private LabelControl _lblIisWwwRootPath;
        private LabelControl _lblAtharAdminPortalPath;
        private LabelControl _lblAtharAPIPath;
        private LabelControl _lblLogsPath;
        private LabelControl _lblUpgradePath;
        private ProgressBarControl _pbDiskSpace;
        private LabelControl _lblDiskInfo;
        private InstallState _state;

        public event EventHandler<bool> ReadinessChanged;

        public DriveSelectionPageControl()
        {
            InitializeUi();
        }

        private void InitializeUi()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(12);

            var layout = new LayoutControl { Dock = DockStyle.Fill };
            layout.BeginUpdate();

            _cmbDrives = new ComboBoxEdit();
            _cmbDrives.Properties.TextEditStyle = TextEditStyles.DisableTextEditor;
            _cmbDrives.Properties.Appearance.Font = new Font("Segoe UI", 10f);
            _cmbDrives.Properties.AppearanceDropDown.Font = new Font("Segoe UI", 10f);
            _cmbDrives.SelectedIndexChanged += (s, e) => UpdatePreview();

            _btnRefreshDrives = new SimpleButton { Text = "Refresh Drives", Width = 120, Height = 26 };
            _btnRefreshDrives.Click += (s, e) => PopulateDrives();

            _pbDiskSpace = new ProgressBarControl { Height = 20 };
            _pbDiskSpace.Properties.ShowTitle = true;

            _lblDiskInfo = new LabelControl { Text = "Select a drive above." };

            _txtRootFolder = new TextEdit();
            _txtRootFolder.EditValueChanged += (s, e) => UpdatePreview();

            _lblIisWwwRootPath = new LabelControl
            {
                Appearance = { Font = new Font("Consolas", 9.5f), ForeColor = Color.FromArgb(79, 0, 140) }
            };

            _lblAtharAdminPortalPath = new LabelControl
            {
                Appearance = { Font = new Font("Consolas", 9.5f), ForeColor = Color.FromArgb(79, 0, 140) }
            };

            _lblAtharAPIPath = new LabelControl
            {
                Appearance = { Font = new Font("Consolas", 9.5f), ForeColor = Color.FromArgb(79, 0, 140) }
            };

            _lblLogsPath = new LabelControl
            {
                Appearance = { Font = new Font("Consolas", 9.5f), ForeColor = Color.FromArgb(79, 0, 140) }
            };

            _lblUpgradePath = new LabelControl
            {
                Appearance = { Font = new Font("Consolas", 9.5f), ForeColor = Color.FromArgb(79, 0, 140) }
            };

            var root = layout.Root;
            root.GroupBordersVisible = false;

            var lblHeader = new LabelControl
            {
                Text = "Select the drive where the two web apps, two Windows services, Logs folder, and Upgrade Files folder will be created:",
                AutoSizeMode = LabelAutoSizeMode.Vertical,
                Appearance = { Font = new Font("Segoe UI", 9.5f) }
            };

            root.AddItem("", lblHeader).TextVisible = false;
            var driveItem = root.AddItem("Target Drive:", _cmbDrives);
            var refreshItem = root.AddItem("", _btnRefreshDrives);
            refreshItem.TextVisible = false;
            refreshItem.Move(driveItem, DevExpress.XtraLayout.Utils.InsertType.Right);
            refreshItem.SizeConstraintsType = SizeConstraintsType.Custom;
            refreshItem.MinSize = new Size(130, 26);
            refreshItem.MaxSize = new Size(130, 32);

            root.AddItem("Selected Drive Usage:", _pbDiskSpace);
            root.AddItem("", _lblDiskInfo).TextVisible = false;
            root.AddItem("Installation Root Folder:", _txtRootFolder);

            var previewGroup = root.AddGroup("Target Deployment Paths");
            previewGroup.AddItem("IIS WWW Root Folder:", _lblIisWwwRootPath);
            previewGroup.AddItem(".NET Framework 4.8 App (Port 443):", _lblAtharAdminPortalPath);
            previewGroup.AddItem(".NET Core 8 App (Port 440):", _lblAtharAPIPath);
            previewGroup.AddItem("Logs Folder:", _lblLogsPath);
            previewGroup.AddItem("Upgrade Files Folder:", _lblUpgradePath);

            layout.EndUpdate();
            Controls.Add(layout);
        }

        public void LoadState(InstallState state)
        {
            _state = state;
            _txtRootFolder.Text = state.RootFolderName;
            PopulateDrives();
        }

        private void PopulateDrives()
        {
            List<DriveOption> drives = DriveDiscoveryService.GetAvailableDrives(
                msg => _state?.Logger?.Info(msg));

            _cmbDrives.Properties.BeginUpdate();
            try
            {
                _cmbDrives.Properties.Items.Clear();
                foreach (var d in drives)
                {
                    _cmbDrives.Properties.Items.Add(d);
                }
            }
            finally
            {
                _cmbDrives.Properties.EndUpdate();
            }

            if (_state != null)
            {
                int idx = drives.FindIndex(d => string.Equals(d.RootName, _state.SelectedDrive, StringComparison.OrdinalIgnoreCase));
                _cmbDrives.SelectedIndex = idx >= 0 ? idx : (drives.Count > 0 ? 0 : -1);
            }
            else if (drives.Count > 0)
            {
                _cmbDrives.SelectedIndex = 0;
            }

            UpdatePreview();
        }

        private void UpdatePreview()
        {
            if (_state == null)
            {
                ReadinessChanged?.Invoke(this, false);
                return;
            }

            var selected = _cmbDrives.SelectedItem as DriveOption;
            if (selected == null)
            {
                ReadinessChanged?.Invoke(this, false);
                return;
            }

            string rawFolder = (_txtRootFolder.Text ?? string.Empty).Trim();
            bool validFolder = !string.IsNullOrWhiteSpace(rawFolder) && rawFolder.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

            string folder = rawFolder.Trim('\\', '/');
            if (string.IsNullOrWhiteSpace(folder))
                folder = _state.Config.DefaultRootFolder;

            _state.SelectedDrive = selected.RootName;
            _state.RootFolderName = folder;

            int usedPercent = selected.TotalBytes > 0
                ? (int)Math.Round(((double)(selected.TotalBytes - selected.FreeBytes) / selected.TotalBytes) * 100.0)
                : 0;

            _pbDiskSpace.EditValue = Math.Max(0, Math.Min(100, usedPercent));
            _lblDiskInfo.Text = $"Free space on {selected.RootName}: {selected.FreeGb:F2} GB / {selected.TotalGb:F2} GB";

            _lblIisWwwRootPath.Text = _state.IisWwwRootPath;
            _lblAtharAdminPortalPath.Text = _state.AtharAdminPortalTargetPath;
            _lblAtharAPIPath.Text = _state.AtharAPITargetPath;
            _lblLogsPath.Text = _state.LogsFolderPath;
            _lblUpgradePath.Text = _state.UpgradeFolderPath;

            ReadinessChanged?.Invoke(this, validFolder);
        }

        public bool ValidatePage(out string errorMessage)
        {
            if (_cmbDrives.SelectedItem == null)
            {
                errorMessage = "Please select a target drive.";
                return false;
            }

            string folder = (_txtRootFolder.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(folder) || folder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                errorMessage = "Please enter a valid root folder name (no invalid path characters).";
                return false;
            }

            UpdatePreview();
            errorMessage = null;
            return true;
        }
    }
}
