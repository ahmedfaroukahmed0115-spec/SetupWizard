using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using DevExpress.XtraLayout;
using SetupWizard.Models;

namespace SetupWizard.UI.Pages
{
    public class DriveSelectionPageControl : XtraUserControl
    {
        private class DriveOption
        {
            public string RootName { get; set; }
            public string Label { get; set; }
            public long FreeBytes { get; set; }
            public long TotalBytes { get; set; }

            public double FreeGb => FreeBytes / (1024d * 1024d * 1024d);
            public double TotalGb => TotalBytes / (1024d * 1024d * 1024d);

            public override string ToString()
            {
                string vol = string.IsNullOrWhiteSpace(Label) ? "Local Disk" : Label;
                return $"{RootName} ({vol}) — {FreeGb:F1} GB free of {TotalGb:F1} GB";
            }
        }

        private ListBoxControl _lstDrives;
        private TextEdit _txtRootFolder;
        private LabelControl _lblAtharAdminPortalPath;
        private LabelControl _lblAtharAPIPath;
        private LabelControl _lblLogsPath;
        private LabelControl _lblUpgradePath;
        private ProgressBarControl _pbDiskSpace;
        private LabelControl _lblDiskInfo;
        private InstallState _state;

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

            _lstDrives = new ListBoxControl { ItemHeight = 28 };
            _lstDrives.Appearance.Font = new Font("Segoe UI", 10f);
            _lstDrives.SelectedIndexChanged += (s, e) => UpdatePreview();

            _pbDiskSpace = new ProgressBarControl { Height = 20 };
            _pbDiskSpace.Properties.ShowTitle = true;

            _lblDiskInfo = new LabelControl { Text = "Select a drive above." };

            _txtRootFolder = new TextEdit();
            _txtRootFolder.EditValueChanged += (s, e) => UpdatePreview();

            _lblAtharAdminPortalPath = new LabelControl
            {
                Appearance = { Font = new Font("Consolas", 9.5f), ForeColor = Color.SteelBlue }
            };

            _lblAtharAPIPath = new LabelControl
            {
                Appearance = { Font = new Font("Consolas", 9.5f), ForeColor = Color.SteelBlue }
            };

            _lblLogsPath = new LabelControl
            {
                Appearance = { Font = new Font("Consolas", 9.5f), ForeColor = Color.SteelBlue }
            };

            _lblUpgradePath = new LabelControl
            {
                Appearance = { Font = new Font("Consolas", 9.5f), ForeColor = Color.SteelBlue }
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
            var driveItem = root.AddItem("Available Fixed Drives:", _lstDrives);
            driveItem.TextLocation = DevExpress.Utils.Locations.Top;
            driveItem.SizeConstraintsType = SizeConstraintsType.Custom;
            driveItem.MinSize = new Size(200, 115);

            root.AddItem("Selected Drive Usage:", _pbDiskSpace);
            root.AddItem("", _lblDiskInfo).TextVisible = false;
            root.AddItem("Installation Root Folder:", _txtRootFolder);

            var previewGroup = root.AddGroup("Target Deployment Paths");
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

            var drives = DriveInfo.GetDrives()
                .Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
                .Select(d => new DriveOption
                {
                    RootName = d.Name,
                    Label = d.VolumeLabel,
                    FreeBytes = d.AvailableFreeSpace,
                    TotalBytes = d.TotalSize
                })
                .ToList();

            _lstDrives.Items.Clear();
            foreach (var d in drives)
            {
                _lstDrives.Items.Add(d);
            }

            int idx = drives.FindIndex(d => string.Equals(d.RootName, state.SelectedDrive, StringComparison.OrdinalIgnoreCase));
            _lstDrives.SelectedIndex = idx >= 0 ? idx : (drives.Count > 0 ? 0 : -1);

            UpdatePreview();
        }

        private void UpdatePreview()
        {
            if (_state == null) return;

            var selected = _lstDrives.SelectedItem as DriveOption;
            if (selected == null) return;

            string folder = (_txtRootFolder.Text ?? string.Empty).Trim().Trim('\\', '/');
            if (string.IsNullOrWhiteSpace(folder))
                folder = _state.Config.DefaultRootFolder;

            _state.SelectedDrive = selected.RootName;
            _state.RootFolderName = folder;

            int usedPercent = selected.TotalBytes > 0
                ? (int)Math.Round(((double)(selected.TotalBytes - selected.FreeBytes) / selected.TotalBytes) * 100.0)
                : 0;

            _pbDiskSpace.EditValue = Math.Max(0, Math.Min(100, usedPercent));
            _lblDiskInfo.Text = $"Free space on {selected.RootName}: {selected.FreeGb:F2} GB / {selected.TotalGb:F2} GB";

            _lblAtharAdminPortalPath.Text = _state.AtharAdminPortalTargetPath;
            _lblAtharAPIPath.Text = _state.AtharAPITargetPath;
            _lblLogsPath.Text = _state.LogsFolderPath;
            _lblUpgradePath.Text = _state.UpgradeFolderPath;
        }

        public bool ValidatePage(out string errorMessage)
        {
            if (_lstDrives.SelectedItem == null)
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
