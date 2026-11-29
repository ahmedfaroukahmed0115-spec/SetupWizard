using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;
using SetupWizard.Models;
using SetupWizard.Services;

namespace SetupWizard.UI.Pages
{
    public class ReviewSummaryPageControl : XtraUserControl
    {
        private class SummaryRow
        {
            public string Section { get; set; }
            public string Setting { get; set; }
            public string Value { get; set; }
        }

        private LabelControl _lblHeader;
        private GridControl _grid;
        private GridView _view;
        private LabelControl _lblFooterHint;

        public ReviewSummaryPageControl()
        {
            InitializeUi();
        }

        private void InitializeUi()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(12);

            _lblHeader = new LabelControl
            {
                Dock = DockStyle.Top,
                Height = 34,
                AutoSizeMode = LabelAutoSizeMode.None,
                Text = "Review all deployment settings below. Click Back to make changes, or click Next to begin installation.",
                Appearance = { Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), ForeColor = Color.FromArgb(79, 0, 140) }
            };

            _grid = new GridControl { Dock = DockStyle.Fill };
            _view = new GridView(_grid);
            _grid.MainView = _view;
            _view.OptionsBehavior.Editable = false;
            _view.OptionsView.ShowGroupPanel = false;
            _view.OptionsView.ShowIndicator = false;
            _view.OptionsView.ColumnAutoWidth = true;
            _view.OptionsView.ShowPreview = false;
            _view.RowHeight = 26;

            var colSection = _view.Columns.AddVisible("Section", "Section");
            colSection.Width = 140;
            colSection.GroupIndex = 0;

            var colSetting = _view.Columns.AddVisible("Setting", "Setting");
            colSetting.Width = 210;

            var colValue = _view.Columns.AddVisible("Value", "Configured Value");
            colValue.Width = 430;

            _view.RowCellStyle += (s, e) =>
            {
                if (e.Column.FieldName == "Setting")
                {
                    e.Appearance.Font = new Font(e.Appearance.Font, FontStyle.Bold);
                    e.Appearance.ForeColor = Color.FromArgb(30, 41, 59);
                }
                else if (e.Column.FieldName == "Value")
                {
                    e.Appearance.ForeColor = Color.FromArgb(79, 0, 140);
                }
            };

            _lblFooterHint = new LabelControl
            {
                Dock = DockStyle.Bottom,
                Height = 28,
                AutoSizeMode = LabelAutoSizeMode.None,
                Text = "A real-time setup log will be written to SetupLogs\\ and copied to the target Logs folder.",
                Appearance = { Font = new Font("Segoe UI", 8.5f, FontStyle.Italic), ForeColor = Color.DimGray }
            };

            Controls.Add(_grid);
            Controls.Add(_lblFooterHint);
            Controls.Add(_lblHeader);
        }

        public void LoadSummary(InstallState state)
        {
            if (state == null) return;

            var rows = new List<SummaryRow>();

            // 1. Deployment Mode & Components
            string modeLabel = state.Mode == InstallMode.Update
                ? $"Update / Repair (v{state.Config.ProductVersion})"
                : $"Fresh Installation (v{state.Config.ProductVersion})";
            rows.Add(new SummaryRow { Section = "1. Deployment Mode", Setting = "Action", Value = modeLabel });

            if (state.Mode == InstallMode.Update)
            {
                var selected = new List<string>();
                if (state.UpdateDotNetCore) selected.Add(".NET Core Hosting Bundle");
                if (state.UpdatePortal) selected.Add($"AtharAdminPortal (v{state.Config.AtharAdminPortal.Version})");
                if (state.UpdateApi) selected.Add($"AtharAPI (v{state.Config.AtharAPI.Version})");
                foreach (var svc in state.Config.WindowsServices.Where(s => state.ShouldDeployService(s.ServiceName)))
                    selected.Add($"{svc.ServiceName} (v{svc.Version})");
                if (state.UpdateDatabase) selected.Add($"Database Migrations (v{state.Config.DatabaseScripts.Version})");

                rows.Add(new SummaryRow
                {
                    Section = "1. Deployment Mode",
                    Setting = "Selected Components",
                    Value = selected.Count > 0 ? string.Join(", ", selected) : "None selected"
                });
            }

            // 2. Prerequisites
            var missingPrereqs = new List<string>();
            if (state.NeedsIis) missingPrereqs.Add("IIS + ASP.NET 4.8");
            if (state.NeedsDotNet48) missingPrereqs.Add(".NET Framework 4.8");
            if (state.NeedsUrlRewrite) missingPrereqs.Add("IIS URL Rewrite 2.1");
            if (state.NeedsDotNet8Hosting || (state.Mode == InstallMode.Update && state.UpdateDotNetCore))
                missingPrereqs.Add($".NET Core Hosting (>= {state.Config.Prerequisites.DotNetCoreMinVersion})");

            rows.Add(new SummaryRow
            {
                Section = "2. Prerequisites",
                Setting = "To Be Installed",
                Value = missingPrereqs.Count > 0 ? string.Join(", ", missingPrereqs) : "All required prerequisites already installed"
            });

            // 3. Target Drive & Paths
            rows.Add(new SummaryRow { Section = "3. Target Drive & Paths", Setting = "Selected Drive / Root", Value = $"{state.SelectedDrive}  (Root: {state.RootInstallPath})" });
            rows.Add(new SummaryRow { Section = "3. Target Drive & Paths", Setting = "IIS WWW Root", Value = state.IisWwwRootPath });
            if (state.ShouldDeployPortal)
                rows.Add(new SummaryRow { Section = "3. Target Drive & Paths", Setting = "AtharAdminPortal (.NET 4.8)", Value = state.AtharAdminPortalTargetPath });
            if (state.ShouldDeployApi)
                rows.Add(new SummaryRow { Section = "3. Target Drive & Paths", Setting = "AtharAPI (.NET Core)", Value = state.AtharAPITargetPath });
            rows.Add(new SummaryRow { Section = "3. Target Drive & Paths", Setting = "Logs Folder (/ffimages)", Value = state.LogsFolderPath });
            rows.Add(new SummaryRow { Section = "3. Target Drive & Paths", Setting = "UpgradeFiles Folder", Value = state.UpgradeFolderPath });

            // 4. Database Configuration
            rows.Add(new SummaryRow { Section = "4. Database", Setting = "SQL Server & Port", Value = $"{state.DbServer} (Port {state.DbPort})" });
            rows.Add(new SummaryRow { Section = "4. Database", Setting = "Database Name", Value = state.DbName });
            rows.Add(new SummaryRow
            {
                Section = "4. Database",
                Setting = "Authentication",
                Value = state.DbUseWindowsAuth
                    ? $"Windows Authentication (Service Account: {state.ServiceAccountUsername})"
                    : $"SQL Server Authentication (User: {state.DbUsername})"
            });
            rows.Add(new SummaryRow
            {
                Section = "4. Database",
                Setting = "SQL Migrations",
                Value = (state.RunDatabaseScripts && state.ShouldRunDatabaseUpdate)
                    ? $"Enabled (tracked in dbo.{state.Config.DatabaseScripts.TrackMigrationsTable})"
                    : "Skipped"
            });

            // 5. IIS HTTPS, SSL & Machine Key
            if (state.ShouldDeployPortal)
                rows.Add(new SummaryRow { Section = "5. IIS, SSL & Security", Setting = "Portal Site (HTTPS)", Value = $"{state.AtharAdminPortalSiteName} -> Port {state.Config.AtharAdminPortal.Port} (+ /ffimages -> Logs)" });
            if (state.ShouldDeployApi)
                rows.Add(new SummaryRow { Section = "5. IIS, SSL & Security", Setting = "API Site (HTTPS)", Value = $"{state.AtharAPISiteName} -> Port {state.Config.AtharAPI.Port}" });
            rows.Add(new SummaryRow { Section = "5. IIS, SSL & Security", Setting = "API FQDN", Value = state.ApiFqdn });
            rows.Add(new SummaryRow { Section = "5. IIS, SSL & Security", Setting = "BE / Portal FQDN", Value = state.BeFqdn });
            rows.Add(new SummaryRow
            {
                Section = "5. IIS, SSL & Security",
                Setting = "Server Topology",
                Value = state.IsTwoServerDeployment
                    ? $"Two-Server / Load-Balanced (hosts file: {state.OtherServerIp} -> {state.ApiFqdn})"
                    : "Single Server"
            });
            rows.Add(new SummaryRow
            {
                Section = "5. IIS, SSL & Security",
                Setting = "SSL Certificate",
                Value = state.UseAutoSelfSignedCert
                    ? "Auto-generate 5-year locally trusted Self-Signed Certificate"
                    : $"Existing Machine Certificate ({state.SelectedCertThumbprint} [{state.SelectedCertStoreName}])"
            });
            rows.Add(new SummaryRow
            {
                Section = "5. IIS, SSL & Security",
                Setting = "Web Farm Machine Key",
                Value = (state.ImportedMachineKey != null && state.ImportedMachineKey.IsValid)
                    ? $"Imported Shared Key ({state.ImportedMachineKey.Decryption} / {state.ImportedMachineKey.Validation})"
                    : (state.Mode == InstallMode.Update
                        ? "Preserve existing static key (generate if missing)"
                        : "Auto-generate static AES / HMACSHA256 key")
            });

            _grid.DataSource = rows;
            _view.ExpandAllGroups();
            _view.BestFitColumns();
        }
    }
}
