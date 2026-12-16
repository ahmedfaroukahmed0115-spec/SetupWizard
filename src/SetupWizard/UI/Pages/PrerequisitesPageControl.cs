using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;
using SetupWizard.Models;
using SetupWizard.Services;

namespace SetupWizard.UI.Pages
{
    public class PrerequisitesPageControl : XtraUserControl
    {
        private readonly PrerequisiteManager _prereqManager = new PrerequisiteManager();
        private GridControl _grid;
        private GridView _view;
        private SimpleButton _btnRescan;
        private LabelControl _lblStatus;
        private InstallState _state;

        public event EventHandler<bool> ReadinessChanged;

        public PrerequisitesPageControl()
        {
            InitializeUi();
        }

        private void InitializeUi()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(12);

            var topPanel = new PanelControl
            {
                Dock = DockStyle.Top,
                Height = 56,
                BorderStyle = DevExpress.XtraEditors.Controls.BorderStyles.NoBorder
            };

            var lblIntro = new LabelControl
            {
                Text = "The installer checks for IIS (and the WebSocket Protocol when needed), .NET Framework 4.8 and IIS URL Rewrite 2.1 when the configured apps need them, and the ASP.NET Core Hosting Bundle. Any missing component will be installed automatically from the offline Prerequisites folder.",
                AutoSizeMode = LabelAutoSizeMode.Vertical,
                Dock = DockStyle.Fill,
                Appearance = { Font = new Font("Segoe UI", 9.5f) }
            };

            _btnRescan = new SimpleButton
            {
                Text = "Rescan",
                Width = 96,
                Height = 28,
                Dock = DockStyle.Right
            };
            _btnRescan.Click += async (s, e) => await ScanAsync(_state);

            topPanel.Controls.Add(lblIntro);
            topPanel.Controls.Add(_btnRescan);

            _grid = new GridControl { Dock = DockStyle.Fill };
            _view = new GridView(_grid);
            _grid.MainView = _view;
            _view.OptionsBehavior.Editable = false;
            _view.OptionsView.ShowGroupPanel = false;
            _view.OptionsView.ShowIndicator = false;
            _view.OptionsView.ColumnAutoWidth = true;
            _view.RowHeight = 30;

            _view.Columns.AddVisible("Category", "Category").Width = 110;
            _view.Columns.AddVisible("Name", "Component").Width = 240;
            _view.Columns.AddVisible("StatusText", "Status").Width = 150;
            _view.Columns.AddVisible("Details", "Details").Width = 300;
            _view.RowCellStyle += OnRowCellStyle;

            _lblStatus = new LabelControl
            {
                Dock = DockStyle.Bottom,
                Height = 30,
                AutoSizeMode = LabelAutoSizeMode.None,
                Text = "Scanning prerequisites...",
                Appearance = { Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) }
            };

            Controls.Add(_grid);
            Controls.Add(_lblStatus);
            Controls.Add(topPanel);
        }

        private void OnRowCellStyle(object sender, RowCellStyleEventArgs e)
        {
            if (e.Column.FieldName != "StatusText") return;
            var item = _view.GetRow(e.RowHandle) as CheckItem;
            if (item == null) return;

            if (item.Status == CheckStatus.Installed)
            {
                e.Appearance.ForeColor = Color.ForestGreen;
                e.Appearance.Font = new Font(e.Appearance.Font, FontStyle.Bold);
            }
            else if (item.Status == CheckStatus.MissingWillInstall)
            {
                e.Appearance.ForeColor = Color.RoyalBlue;
                e.Appearance.Font = new Font(e.Appearance.Font, FontStyle.Bold);
            }
        }

        public async Task ScanAsync(InstallState state)
        {
            if (state == null) return;
            _state = state;

            _btnRescan.Enabled = false;
            ReadinessChanged?.Invoke(this, false);
            _lblStatus.Text = "Scanning machine prerequisites...";
            _lblStatus.Appearance.ForeColor = Color.DimGray;

            bool scanSucceeded = false;
            try
            {
                List<CheckItem> items = await _prereqManager.ScanPrerequisitesAsync(state);
                _grid.DataSource = items;
                _view.BestFitColumns();

                int missingCount = items.Count(i => i.Status == CheckStatus.MissingWillInstall);
                foreach (var item in items)
                {
                    state.Logger?.Info($"[Prerequisite] {item.Name}: {item.StatusText} — {item.Details}");
                }
                if (missingCount == 0)
                {
                    _lblStatus.Text = "All prerequisites are already installed! Click Next to select the target drive.";
                    _lblStatus.Appearance.ForeColor = Color.ForestGreen;
                }
                else
                {
                    _lblStatus.Text = $"{missingCount} component(s) will be installed automatically during setup.";
                    _lblStatus.Appearance.ForeColor = Color.RoyalBlue;
                }
                scanSucceeded = true;
            }
            catch (Exception ex)
            {
                state.Logger?.Error("Prerequisite scan error.", ex);
                _lblStatus.Text = $"Scan error: {ex.Message}";
                _lblStatus.Appearance.ForeColor = Color.Firebrick;
            }
            finally
            {
                _btnRescan.Enabled = true;
                ReadinessChanged?.Invoke(this, scanSucceeded);
            }
        }
    }
}
