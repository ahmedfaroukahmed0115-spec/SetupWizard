using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;
using DevExpress.XtraLayout;
using SetupWizard.Models;
using SetupWizard.Services;

namespace SetupWizard.UI.Pages
{
    public class MaintenancePageControl : XtraUserControl
    {
        private class ComponentRow
        {
            public string Key { get; set; }
            public bool Selected { get; set; }
            public string Component { get; set; }
            public string InstalledVersion { get; set; }
            public string PackageVersion { get; set; }
            public string Status { get; set; }
            public bool IsUpgrade { get; set; }
        }

        private LabelControl _lblHeader;
        private GridControl _gridComponents;
        private GridView _viewComponents;
        private RadioGroup _rgMode;
        private CheckEdit _chkRemoveDataFolders;
        private BindingList<ComponentRow> _rows = new BindingList<ComponentRow>();
        private InstallState _state;

        public event EventHandler<bool> ReadinessChanged;
        public bool IsReady => ComputeReadiness();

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
                Text = "An existing installation was detected. Choose Update/Repair (and select components to update) or Uninstall:",
                AutoSizeMode = LabelAutoSizeMode.Vertical,
                Appearance = { Font = new Font("Segoe UI", 10f, FontStyle.Bold), ForeColor = Color.FromArgb(79, 0, 140) }
            };

            _rgMode = new RadioGroup();
            _rgMode.Properties.Items.Add(new RadioGroupItem(
                InstallMode.Update,
                "Update / Repair — Update selected components below (auto-checks newer versions; creates backups in UpgradeFiles)"));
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

            _gridComponents = new GridControl { MinimumSize = new Size(200, 180) };
            _viewComponents = new GridView(_gridComponents);
            _gridComponents.MainView = _viewComponents;
            _viewComponents.OptionsView.ShowGroupPanel = false;
            _viewComponents.OptionsView.ShowIndicator = false;
            _viewComponents.OptionsView.ColumnAutoWidth = true;
            _viewComponents.RowHeight = 26;

            var colSel = _viewComponents.Columns.AddVisible("Selected", "Update");
            colSel.Width = 65;
            colSel.OptionsColumn.AllowEdit = true;

            var colComp = _viewComponents.Columns.AddVisible("Component", "Component");
            colComp.Width = 220;
            colComp.OptionsColumn.AllowEdit = false;

            var colInst = _viewComponents.Columns.AddVisible("InstalledVersion", "Installed");
            colInst.Width = 100;
            colInst.OptionsColumn.AllowEdit = false;

            var colPkg = _viewComponents.Columns.AddVisible("PackageVersion", "Package");
            colPkg.Width = 100;
            colPkg.OptionsColumn.AllowEdit = false;

            var colStatus = _viewComponents.Columns.AddVisible("Status", "Status");
            colStatus.Width = 150;
            colStatus.OptionsColumn.AllowEdit = false;

            _viewComponents.RowCellStyle += OnRowCellStyle;
            _viewComponents.CellValueChanging += (s, e) =>
            {
                if (e.Column.FieldName == "Selected" && _viewComponents.GetRow(e.RowHandle) is ComponentRow row)
                {
                    row.Selected = Convert.ToBoolean(e.Value);
                    NotifyReadiness();
                }
            };
            _viewComponents.CellValueChanged += (s, e) => NotifyReadiness();

            var root = layout.Root;
            root.GroupBordersVisible = false;
            root.AddItem("", _lblHeader).TextVisible = false;

            var actionGroup = root.AddGroup("Select Maintenance Action");
            actionGroup.AddItem("", _rgMode).TextVisible = false;
            actionGroup.AddItem("", _chkRemoveDataFolders).TextVisible = false;

            var gridItem = root.AddItem("Components to Update / Repair:", _gridComponents);
            gridItem.TextLocation = DevExpress.Utils.Locations.Top;

            layout.EndUpdate();
            Controls.Add(layout);
        }

        private void OnRowCellStyle(object sender, RowCellStyleEventArgs e)
        {
            if (e.Column.FieldName != "Status") return;
            var row = _viewComponents.GetRow(e.RowHandle) as ComponentRow;
            if (row == null) return;

            if (row.IsUpgrade)
            {
                e.Appearance.ForeColor = Color.RoyalBlue;
                e.Appearance.Font = new Font(e.Appearance.Font, FontStyle.Bold);
            }
            else
            {
                e.Appearance.ForeColor = Color.ForestGreen;
            }
        }

        public void LoadState(InstallState state)
        {
            _state = state;
            var installedMap = state.ExistingInstallation?.ComponentVersions
                ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            _rows = new BindingList<ComponentRow>();

            // 1. .NET Core Hosting Bundle
            string minCoreVer = state.Config.Prerequisites.DotNetCoreMinVersion ?? "8.0.0";
            bool coreOk = PrerequisiteManager.IsDotNetCoreHostingBundleInstalled(minCoreVer, out string liveCoreVer, out _);
            _rows.Add(BuildRow(
                key: "DotNetCoreHosting",
                displayName: ".NET Core Hosting Bundle",
                installed: liveCoreVer ?? "Not installed",
                package: $">= {minCoreVer}",
                isUpgrade: !coreOk));

            // 2. .NET 4.8 Portal
            string portalInstalled = GetInstalledVersion(installedMap, "AtharAdminPortal", state.ExistingInstallation?.InstalledVersion);
            string portalPkg = state.Config.AtharAdminPortal.Version ?? state.Config.ProductVersion;
            _rows.Add(BuildRow(
                key: "AtharAdminPortal",
                displayName: $"{state.Config.AtharAdminPortal.PayloadName} (.NET 4.8)",
                installed: portalInstalled,
                package: portalPkg,
                isUpgrade: VersionComparer.IsUpgradeAvailable(portalInstalled, portalPkg)));

            // 3. .NET Core API
            string apiInstalled = GetInstalledVersion(installedMap, "AtharAPI", state.ExistingInstallation?.InstalledVersion);
            string apiPkg = state.Config.AtharAPI.Version ?? state.Config.ProductVersion;
            _rows.Add(BuildRow(
                key: "AtharAPI",
                displayName: $"{state.Config.AtharAPI.PayloadName} (.NET Core)",
                installed: apiInstalled,
                package: apiPkg,
                isUpgrade: VersionComparer.IsUpgradeAvailable(apiInstalled, apiPkg)));

            // 4. Windows Services
            foreach (var svc in state.Config.WindowsServices)
            {
                string svcInstalled = GetInstalledVersion(installedMap, svc.ServiceName, state.ExistingInstallation?.InstalledVersion);
                string svcPkg = svc.Version ?? state.Config.ProductVersion;
                _rows.Add(BuildRow(
                    key: "SVC:" + svc.ServiceName,
                    displayName: $"Service: {svc.ServiceName}",
                    installed: svcInstalled,
                    package: svcPkg,
                    isUpgrade: VersionComparer.IsUpgradeAvailable(svcInstalled, svcPkg)));
            }

            // 5. Database Schema / Migrations
            string dbInstalled = GetInstalledVersion(installedMap, "Database", state.ExistingInstallation?.InstalledVersion);
            string dbPkg = state.Config.DatabaseScripts.Version ?? state.Config.ProductVersion;
            _rows.Add(BuildRow(
                key: "Database",
                displayName: "Database Schema & SQL Migrations",
                installed: dbInstalled,
                package: dbPkg,
                isUpgrade: VersionComparer.IsUpgradeAvailable(dbInstalled, dbPkg)));

            // If nothing is strictly newer, pre-select apps/services/db so user can easily run a Repair
            if (!_rows.Any(r => r.Selected))
            {
                foreach (var r in _rows.Where(r => r.Key != "DotNetCoreHosting"))
                {
                    r.Selected = true;
                }
            }

            _gridComponents.DataSource = _rows;
            _viewComponents.BestFitColumns();

            _rgMode.EditValue = state.Mode == InstallMode.Uninstall ? InstallMode.Uninstall : InstallMode.Update;
            _chkRemoveDataFolders.Checked = state.RemoveDataFoldersOnUninstall;
            UpdateOptionStates();
        }

        private static string GetInstalledVersion(Dictionary<string, string> map, string key, string fallbackSuiteVersion)
        {
            if (map != null && map.TryGetValue(key, out string ver) && !string.IsNullOrWhiteSpace(ver))
                return ver;
            return string.IsNullOrWhiteSpace(fallbackSuiteVersion) ? "Unknown" : fallbackSuiteVersion;
        }

        private static ComponentRow BuildRow(string key, string displayName, string installed, string package, bool isUpgrade)
        {
            return new ComponentRow
            {
                Key = key,
                Selected = isUpgrade,
                Component = displayName,
                InstalledVersion = string.IsNullOrWhiteSpace(installed) ? "Unknown" : installed,
                PackageVersion = package,
                IsUpgrade = isUpgrade,
                Status = isUpgrade ? "Upgrade Available" : "Up to date"
            };
        }

        private void UpdateOptionStates()
        {
            bool isUninstall = _rgMode.EditValue is InstallMode m && m == InstallMode.Uninstall;
            _chkRemoveDataFolders.Enabled = isUninstall;
            _gridComponents.Enabled = !isUninstall;
            NotifyReadiness();
        }

        private bool ComputeReadiness()
        {
            bool isUninstall = _rgMode.EditValue is InstallMode m && m == InstallMode.Uninstall;
            if (isUninstall)
                return true;

            return _rows != null && _rows.Any(r => r.Selected);
        }

        private void NotifyReadiness()
        {
            ReadinessChanged?.Invoke(this, ComputeReadiness());
        }

        public void SaveToState(InstallState state)
        {
            _viewComponents.CloseEditor();
            _viewComponents.UpdateCurrentRow();

            state.Mode = _rgMode.EditValue is InstallMode m ? m : InstallMode.Update;
            state.RemoveDataFoldersOnUninstall = _chkRemoveDataFolders.Checked;

            state.UpdateDotNetCore = _rows.Any(r => r.Key == "DotNetCoreHosting" && r.Selected);
            state.UpdatePortal = _rows.Any(r => r.Key == "AtharAdminPortal" && r.Selected);
            state.UpdateApi = _rows.Any(r => r.Key == "AtharAPI" && r.Selected);
            state.UpdateDatabase = _rows.Any(r => r.Key == "Database" && r.Selected);

            state.SelectedServicesToUpdate.Clear();
            foreach (var r in _rows.Where(r => r.Key.StartsWith("SVC:", StringComparison.Ordinal) && r.Selected))
            {
                state.SelectedServicesToUpdate.Add(r.Key.Substring(4));
            }
        }
    }
}
