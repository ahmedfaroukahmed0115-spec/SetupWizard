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
    public class PreFlightPageControl : XtraUserControl
    {
        private readonly ConnectivityChecker _checker = new ConnectivityChecker();
        private GridControl _grid;
        private GridView _view;
        private TextEdit _txtProbeHost;
        private SpinEdit _spinProbePort;
        private SimpleButton _btnRecheck;
        private LabelControl _lblSummary;
        private InstallState _state;

        public event EventHandler ChecksCompleted;

        public PreFlightPageControl()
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
                Height = 68,
                BorderStyle = DevExpress.XtraEditors.Controls.BorderStyles.NoBorder
            };

            var lblIntro = new LabelControl
            {
                Text = "Verify system readiness, network/SQL server connectivity, HTTPS ports (443 & 440), and offline package availability before installing.",
                AutoSizeMode = LabelAutoSizeMode.Vertical,
                Dock = DockStyle.Top,
                Appearance = { Font = new Font("Segoe UI", 9.5f) }
            };

            var probeBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 36,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0, 4, 0, 0)
            };

            probeBar.Controls.Add(new LabelControl { Text = "Optional Connectivity Host:", Padding = new Padding(0, 6, 4, 0) });

            _txtProbeHost = new TextEdit { Width = 190 };
            _txtProbeHost.Properties.NullValuePrompt = "e.g. sqlserver01 or localhost";
            probeBar.Controls.Add(_txtProbeHost);

            probeBar.Controls.Add(new LabelControl { Text = "Port:", Padding = new Padding(8, 6, 4, 0) });

            _spinProbePort = new SpinEdit { Width = 80 };
            _spinProbePort.Properties.MinValue = 1;
            _spinProbePort.Properties.MaxValue = 65535;
            _spinProbePort.Properties.IsFloatValue = false;
            _spinProbePort.Properties.Mask.EditMask = "d";
            _spinProbePort.Properties.Mask.UseMaskAsDisplayFormat = true;
            _spinProbePort.Properties.DisplayFormat.FormatType = DevExpress.Utils.FormatType.Numeric;
            _spinProbePort.Properties.DisplayFormat.FormatString = "D";
            _spinProbePort.Properties.EditFormat.FormatType = DevExpress.Utils.FormatType.Numeric;
            _spinProbePort.Properties.EditFormat.FormatString = "D";
            _spinProbePort.EditValue = 1433;
            probeBar.Controls.Add(_spinProbePort);

            _btnRecheck = new SimpleButton
            {
                Text = "Run Checks",
                Width = 110,
                Height = 26,
                Margin = new Padding(12, 0, 0, 0)
            };
            _btnRecheck.Click += async (s, e) => await RunChecksAsync(_state);
            probeBar.Controls.Add(_btnRecheck);

            topPanel.Controls.Add(probeBar);
            topPanel.Controls.Add(lblIntro);

            _grid = new GridControl { Dock = DockStyle.Fill };
            _view = new GridView(_grid);
            _grid.MainView = _view;
            _view.OptionsBehavior.Editable = false;
            _view.OptionsView.ShowGroupPanel = false;
            _view.OptionsView.ShowIndicator = false;
            _view.OptionsView.ColumnAutoWidth = true;
            _view.RowHeight = 28;

            _view.Columns.AddVisible("Category", "Category").Width = 110;
            _view.Columns.AddVisible("Name", "Check").Width = 220;
            _view.Columns.AddVisible("StatusText", "Status").Width = 110;
            _view.Columns.AddVisible("Details", "Details").Width = 340;
            _view.RowCellStyle += OnRowCellStyle;

            _lblSummary = new LabelControl
            {
                Dock = DockStyle.Bottom,
                Height = 30,
                AutoSizeMode = LabelAutoSizeMode.None,
                Text = "Running pre-flight connectivity checks...",
                Appearance = { Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) }
            };

            Controls.Add(_grid);
            Controls.Add(_lblSummary);
            Controls.Add(topPanel);
        }

        private void OnRowCellStyle(object sender, RowCellStyleEventArgs e)
        {
            if (e.Column.FieldName != "StatusText") return;
            var item = _view.GetRow(e.RowHandle) as CheckItem;
            if (item == null) return;

            switch (item.Status)
            {
                case CheckStatus.Passed:
                case CheckStatus.Installed:
                    e.Appearance.ForeColor = Color.ForestGreen;
                    e.Appearance.Font = new Font(e.Appearance.Font, FontStyle.Bold);
                    break;
                case CheckStatus.Warning:
                    e.Appearance.ForeColor = Color.DarkOrange;
                    e.Appearance.Font = new Font(e.Appearance.Font, FontStyle.Bold);
                    break;
                case CheckStatus.Failed:
                    e.Appearance.ForeColor = Color.Firebrick;
                    e.Appearance.Font = new Font(e.Appearance.Font, FontStyle.Bold);
                    break;
            }
        }

        public async Task RunChecksAsync(InstallState state)
        {
            if (state == null) return;
            _state = state;

            if (string.IsNullOrWhiteSpace(_txtProbeHost.Text) && !string.IsNullOrWhiteSpace(state.DbServer))
            {
                _txtProbeHost.Text = state.DbServer;
                _spinProbePort.EditValue = state.DbPort;
            }

            _btnRecheck.Enabled = false;
            _lblSummary.Text = "Running pre-flight and connectivity checks...";
            _lblSummary.Appearance.ForeColor = Color.DimGray;

            try
            {
                string host = _txtProbeHost.Text?.Trim();
                int port = Convert.ToInt32(_spinProbePort.EditValue ?? 1433);

                List<CheckItem> results = await _checker.RunPreFlightChecksAsync(state, host, port);
                _grid.DataSource = results;
                _view.BestFitColumns();

                bool hasBlockingFailure = results.Any(r => r.IsBlocking);
                state.PreFlightPassed = !hasBlockingFailure;

                foreach (var item in results)
                {
                    state.Logger?.Info($"[Pre-flight] {item.Category} / {item.Name}: {item.StatusText} — {item.Details}");
                }

                if (hasBlockingFailure)
                {
                    _lblSummary.Text = "One or more required checks failed. Resolve blocking issues and click 'Run Checks'.";
                    _lblSummary.Appearance.ForeColor = Color.Firebrick;
                }
                else
                {
                    _lblSummary.Text = "All required pre-flight checks passed. Click Next to scan system prerequisites.";
                    _lblSummary.Appearance.ForeColor = Color.ForestGreen;
                }
            }
            catch (Exception ex)
            {
                state.PreFlightPassed = false;
                state.Logger?.Error("Pre-flight check error.", ex);
                _lblSummary.Text = $"Pre-flight check error: {ex.Message}";
                _lblSummary.Appearance.ForeColor = Color.Firebrick;
            }
            finally
            {
                _btnRecheck.Enabled = true;
                ChecksCompleted?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}
