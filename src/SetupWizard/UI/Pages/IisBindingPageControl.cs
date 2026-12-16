using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using DevExpress.XtraLayout;
using SetupWizard.Models;
using SetupWizard.Services;

namespace SetupWizard.UI.Pages
{
    public class IisBindingPageControl : XtraUserControl
    {
        private readonly IisConfigurator _iisConfigurator = new IisConfigurator();
        private TableLayoutPanel _sitesTable;
        private readonly Dictionary<string, TextEdit> _siteNameEdits = new Dictionary<string, TextEdit>(StringComparer.OrdinalIgnoreCase);
        private LayoutControlGroup _certGroup;
        private LayoutControlGroup _machineKeyGroup;
        private RadioGroup _rgCertMode;
        private ComboBoxEdit _cmbCertificates;
        private SimpleButton _btnRefreshCerts;
        private LabelControl _lblMachineKeyStatus;
        private SimpleButton _btnImportMachineKey;
        private SimpleButton _btnExportMachineKey;
        private SimpleButton _btnResetMachineKey;
        private TextEdit _txtApiFqdn;
        private TextEdit _txtBeFqdn;
        private CheckEdit _chkTwoServer;
        private TextEdit _txtOtherServerIp;
        private LabelControl _lblEndpointStatus;
        private InstallState _state;

        public event EventHandler<bool> ReadinessChanged;

        public IisBindingPageControl()
        {
            InitializeUi();
        }

        private void InitializeUi()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(12);

            var layout = new LayoutControl { Dock = DockStyle.Fill };
            layout.BeginUpdate();

            // Rows (site name + binding) are built per web app in LoadState.
            _sitesTable = new TableLayoutPanel
            {
                ColumnCount = 3,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(300, 30)
            };
            _sitesTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _sitesTable.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240));
            _sitesTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _rgCertMode = new RadioGroup();
            _rgCertMode.Properties.Items.Add(new RadioGroupItem(true, "Auto-generate a Self-Signed SSL Certificate (5-year validity, trusted locally)"));
            _rgCertMode.Properties.Items.Add(new RadioGroupItem(false, "Use an existing SSL Certificate from Local Machine Store"));
            _rgCertMode.SelectedIndexChanged += (s, e) => UpdateCertControls();

            _cmbCertificates = new ComboBoxEdit();
            _cmbCertificates.Properties.TextEditStyle = TextEditStyles.DisableTextEditor;
            _cmbCertificates.SelectedIndexChanged += (s, e) => NotifyReadiness();

            _btnRefreshCerts = new SimpleButton { Text = "Refresh Certificates", Height = 26 };
            _btnRefreshCerts.Click += (s, e) => LoadCertificates();

            _lblMachineKeyStatus = new LabelControl
            {
                AutoSizeMode = LabelAutoSizeMode.Vertical,
                Text = "Mode: Auto-generate static key (or preserve existing on update).",
                Appearance = { Font = new Font("Segoe UI", 9f), ForeColor = Color.DimGray }
            };

            _btnImportMachineKey = new SimpleButton { Text = "Import Machine Key...", Height = 26 };
            _btnImportMachineKey.Click += (s, e) => ImportMachineKey();

            _btnExportMachineKey = new SimpleButton { Text = "Generate && Export Key...", Height = 26 };
            _btnExportMachineKey.Click += (s, e) => ExportMachineKey();

            _btnResetMachineKey = new SimpleButton { Text = "Reset to Auto", Height = 26 };
            _btnResetMachineKey.Click += (s, e) =>
            {
                if (_state != null)
                {
                    _state.ImportedMachineKey = null;
                    UpdateMachineKeyStatus();
                }
            };

            _txtApiFqdn = new TextEdit();
            _txtApiFqdn.Properties.NullValuePrompt = "e.g. athar.company.local";
            _txtApiFqdn.EditValueChanged += (s, e) => UpdateEndpointValidation();

            _txtBeFqdn = new TextEdit();
            _txtBeFqdn.Properties.NullValuePrompt = "e.g. atharbe.company.local";
            _txtBeFqdn.EditValueChanged += (s, e) => UpdateEndpointValidation();

            _chkTwoServer = new CheckEdit
            {
                Text = "Two-Server / Load-Balanced Deployment (specify other server IP)",
                Checked = false
            };
            _chkTwoServer.CheckedChanged += (s, e) =>
            {
                _txtOtherServerIp.Enabled = _chkTwoServer.Checked;
                UpdateEndpointValidation();
            };

            _txtOtherServerIp = new TextEdit { Enabled = false };
            _txtOtherServerIp.Properties.NullValuePrompt = "e.g. 10.0.1.22";
            _txtOtherServerIp.EditValueChanged += (s, e) => UpdateEndpointValidation();

            _lblEndpointStatus = new LabelControl
            {
                AutoSizeMode = LabelAutoSizeMode.Vertical,
                Text = "Enter valid FQDNs for API and BE (reflected in web.config & appsettings.json).",
                Appearance = { Font = new Font("Segoe UI", 8.8f), ForeColor = Color.DarkOrange }
            };

            var root = layout.Root;
            root.GroupBordersVisible = false;

            var siteGroup = root.AddGroup("IIS Website & HTTPS Port Bindings");
            siteGroup.AddItem("", _sitesTable).TextVisible = false;

            var certGroup = root.AddGroup("SSL Certificate for HTTPS");
            _certGroup = certGroup;
            certGroup.AddItem("", _rgCertMode).TextVisible = false;
            certGroup.AddItem("Machine Certificate:", _cmbCertificates);
            certGroup.AddItem("", _btnRefreshCerts).TextVisible = false;

            var endpointGroup = root.AddGroup("FQDN Endpoints & Two-Server Topology (Reflected in web.config & appsettings.json)");
            endpointGroup.AddItem("API FQDN:", _txtApiFqdn);
            endpointGroup.AddItem("BE / Portal FQDN:", _txtBeFqdn);
            endpointGroup.AddItem("", _chkTwoServer).TextVisible = false;
            endpointGroup.AddItem("Other Server IP:", _txtOtherServerIp);
            endpointGroup.AddItem("", _lblEndpointStatus).TextVisible = false;

            var mkGroup = root.AddGroup("Web Farm / Load Balancer Machine Key (.NET Framework apps)");
            _machineKeyGroup = mkGroup;
            mkGroup.AddItem("", _lblMachineKeyStatus).TextVisible = false;
            var btnImpItem = mkGroup.AddItem("", _btnImportMachineKey);
            btnImpItem.TextVisible = false;
            var btnExpItem = mkGroup.AddItem("", _btnExportMachineKey);
            btnExpItem.TextVisible = false;
            btnExpItem.Move(btnImpItem, DevExpress.XtraLayout.Utils.InsertType.Right);
            var btnRstItem = mkGroup.AddItem("", _btnResetMachineKey);
            btnRstItem.TextVisible = false;
            btnRstItem.Move(btnExpItem, DevExpress.XtraLayout.Utils.InsertType.Right);

            layout.EndUpdate();
            Controls.Add(layout);
        }

        public void LoadState(InstallState state)
        {
            _state = state;
            BuildSiteRows(state);
            _certGroup.Text = $"SSL Certificate for HTTPS (Ports {string.Join(" & ", state.Config.Apps.Select(a => a.Port).Distinct())})";
            _machineKeyGroup.Visibility = state.Config.Apps.Any(a => a.UseMachineKey)
                ? DevExpress.XtraLayout.Utils.LayoutVisibility.Always
                : DevExpress.XtraLayout.Utils.LayoutVisibility.Never;

            _rgCertMode.EditValue = state.UseAutoSelfSignedCert;
            _txtApiFqdn.Text = state.ApiFqdn ?? string.Empty;
            _txtBeFqdn.Text = state.BeFqdn ?? string.Empty;
            _chkTwoServer.Checked = state.IsTwoServerDeployment;
            _txtOtherServerIp.Text = state.OtherServerIp ?? string.Empty;
            _txtOtherServerIp.Enabled = _chkTwoServer.Checked;

            LoadCertificates();
            UpdateCertControls();
            UpdateMachineKeyStatus();
            UpdateEndpointValidation();
        }

        private void BuildSiteRows(InstallState state)
        {
            _sitesTable.SuspendLayout();
            _sitesTable.Controls.Clear();
            _sitesTable.RowStyles.Clear();
            _siteNameEdits.Clear();
            _sitesTable.RowCount = state.Config.Apps.Count;

            int row = 0;
            foreach (var app in state.Config.Apps)
            {
                var caption = new LabelControl { Text = $"{app.DisplayName ?? app.Key} site name:", Padding = new Padding(0, 4, 8, 0) };
                var edit = new TextEdit { Text = state.GetSiteName(app), Dock = DockStyle.Fill };
                edit.EditValueChanged += (s, e) => NotifyReadiness();
                string extras = (app.RequireClientCertificate ? ", client cert" : string.Empty) + (app.EnableWebSockets ? ", WebSockets" : string.Empty);
                var binding = new LabelControl
                {
                    Text = $"HTTPS *:{app.Port}  (Pool: {app.AppPoolName}, {(app.Runtime == WebAppRuntime.Net48 ? ".NET CLR v4.0" : "No Managed Code")}{extras})",
                    Padding = new Padding(8, 4, 0, 0),
                    Appearance = { Font = new Font("Consolas", 9f, FontStyle.Bold), ForeColor = Color.FromArgb(79, 0, 140) }
                };

                _sitesTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                _sitesTable.Controls.Add(caption, 0, row);
                _sitesTable.Controls.Add(edit, 1, row);
                _sitesTable.Controls.Add(binding, 2, row);
                _siteNameEdits[app.Key] = edit;
                row++;
            }
            _sitesTable.ResumeLayout();
        }

        private Dictionary<string, string> ReadSiteNames() =>
            _siteNameEdits.ToDictionary(kvp => kvp.Key, kvp => (kvp.Value.Text ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase);

        internal static string ValidateSiteNames(IDictionary<string, string> siteNames)
        {
            if (siteNames.Values.Any(string.IsNullOrWhiteSpace))
                return "Please enter an IIS site name for every web application.";
            if (siteNames.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != siteNames.Count)
                return "Each IIS website must have a distinct site name.";
            return null;
        }

        private void ImportMachineKey()
        {
            if (_state == null) return;
            using (var dlg = new OpenFileDialog
            {
                Title = "Import Shared Machine Key (JSON, XML, or Server 1 web.config)",
                Filter = "Machine Key / Config (*.json;*.xml;*.config)|*.json;*.xml;*.config|All Files (*.*)|*.*"
            })
            {
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    try
                    {
                        var imported = ConfigUpdater.ImportMachineKeyFromFile(dlg.FileName);
                        _state.ImportedMachineKey = imported;
                        _state.Logger?.Info($"Imported shared machine key from {dlg.FileName} ({imported.Decryption} / {imported.Validation}).");
                        UpdateMachineKeyStatus();
                        XtraMessageBox.Show(
                            "Shared machine key imported successfully! This exact key will be written to web.config of the .NET Framework app(s).",
                            "Machine Key Imported",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        XtraMessageBox.Show($"Could not import machine key:\n{ex.Message}", "Import Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void ExportMachineKey()
        {
            if (_state == null) return;
            var keyToExport = _state.ImportedMachineKey != null && _state.ImportedMachineKey.IsValid
                ? _state.ImportedMachineKey
                : ConfigUpdater.GenerateStaticMachineKey();

            using (var dlg = new SaveFileDialog
            {
                Title = "Export Shared Machine Key for Load-Balanced Servers",
                Filter = "Machine Key JSON (*.json)|*.json|Machine Key XML (*.xml)|*.xml",
                FileName = "MachineKey.json"
            })
            {
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    try
                    {
                        ConfigUpdater.ExportMachineKeyToFile(dlg.FileName, keyToExport);
                        // Also pin this exact exported key for THIS server so Server 1 & Server 2 match!
                        _state.ImportedMachineKey = keyToExport;
                        _state.Logger?.Info($"Exported & pinned shared machine key to {dlg.FileName}.");
                        UpdateMachineKeyStatus();
                        XtraMessageBox.Show(
                            $"Machine key saved to:\n{dlg.FileName}\n\nThis same key is now selected for this server—copy this file to your second server and click 'Import Machine Key' there.",
                            "Machine Key Exported",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        XtraMessageBox.Show($"Could not export machine key:\n{ex.Message}", "Export Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void UpdateMachineKeyStatus()
        {
            if (_state?.ImportedMachineKey != null && _state.ImportedMachineKey.IsValid)
            {
                string preview = _state.ImportedMachineKey.ValidationKey.Length > 10
                    ? _state.ImportedMachineKey.ValidationKey.Substring(0, 10) + "..."
                    : _state.ImportedMachineKey.ValidationKey;
                _lblMachineKeyStatus.Text = $"Shared Key Loaded: {preview} ({_state.ImportedMachineKey.Decryption} / {_state.ImportedMachineKey.Validation})";
                _lblMachineKeyStatus.Appearance.ForeColor = Color.ForestGreen;
                _btnExportMachineKey.Text = "Export Current Key...";
                _btnResetMachineKey.Enabled = true;
            }
            else
            {
                _lblMachineKeyStatus.Text = "Mode: Auto-generate static key (or import/export a shared key for Load-Balanced servers).";
                _lblMachineKeyStatus.Appearance.ForeColor = Color.DimGray;
                _btnExportMachineKey.Text = "Generate && Export Key...";
                _btnResetMachineKey.Enabled = false;
            }
        }

        private void LoadCertificates()
        {
            _cmbCertificates.Properties.Items.Clear();
            List<CertificateOption> certs = _iisConfigurator.GetAvailableCertificates();
            foreach (var c in certs)
            {
                _cmbCertificates.Properties.Items.Add(c);
            }

            if (_cmbCertificates.Properties.Items.Count > 0)
            {
                _cmbCertificates.SelectedIndex = 0;
            }
            NotifyReadiness();
        }

        private void UpdateCertControls()
        {
            bool autoSelfSigned = Convert.ToBoolean(_rgCertMode.EditValue ?? true);
            _cmbCertificates.Enabled = !autoSelfSigned;
            _btnRefreshCerts.Enabled = !autoSelfSigned;
            NotifyReadiness();
        }

        private void UpdateEndpointValidation()
        {
            bool apiOk = ConnectivityChecker.IsValidFqdn(_txtApiFqdn.Text);
            bool beOk = ConnectivityChecker.IsValidFqdn(_txtBeFqdn.Text);
            bool ipOk = !_chkTwoServer.Checked || ConnectivityChecker.IsValidIpAddress(_txtOtherServerIp.Text);

            if (!apiOk)
            {
                _lblEndpointStatus.Text = "Please enter a valid API FQDN (e.g. athar.company.local).";
                _lblEndpointStatus.Appearance.ForeColor = Color.DarkOrange;
            }
            else if (!beOk)
            {
                _lblEndpointStatus.Text = "Please enter a valid BE / Portal FQDN (e.g. atharbe.company.local).";
                _lblEndpointStatus.Appearance.ForeColor = Color.DarkOrange;
            }
            else if (!ipOk)
            {
                _lblEndpointStatus.Text = "Please enter a valid IPv4/IPv6 address for the other server (e.g. 10.0.1.22).";
                _lblEndpointStatus.Appearance.ForeColor = Color.DarkOrange;
            }
            else
            {
                _lblEndpointStatus.Text = _chkTwoServer.Checked
                    ? $"✔ Valid FQDNs & Two-Server IP ({_txtOtherServerIp.Text.Trim()})."
                    : "✔ Valid API & BE FQDNs.";
                _lblEndpointStatus.Appearance.ForeColor = Color.ForestGreen;
            }

            NotifyReadiness();
        }

        private bool ComputeReadiness()
        {
            if (ValidateSiteNames(ReadSiteNames()) != null)
                return false;

            if (!ConnectivityChecker.IsValidFqdn(_txtApiFqdn.Text))
                return false;
            if (!ConnectivityChecker.IsValidFqdn(_txtBeFqdn.Text))
                return false;
            if (_chkTwoServer.Checked && !ConnectivityChecker.IsValidIpAddress(_txtOtherServerIp.Text))
                return false;

            bool autoSelfSigned = Convert.ToBoolean(_rgCertMode.EditValue ?? true);
            if (!autoSelfSigned && !(_cmbCertificates.SelectedItem is CertificateOption))
                return false;

            return true;
        }

        private void NotifyReadiness()
        {
            ReadinessChanged?.Invoke(this, ComputeReadiness());
        }

        public bool ValidatePage(out string errorMessage)
        {
            if (_state == null)
            {
                errorMessage = "Installer state not initialized.";
                return false;
            }

            var siteNames = ReadSiteNames();
            string apiFqdn = (_txtApiFqdn.Text ?? string.Empty).Trim();
            string beFqdn = (_txtBeFqdn.Text ?? string.Empty).Trim();
            bool twoServer = _chkTwoServer.Checked;
            string otherIp = (_txtOtherServerIp.Text ?? string.Empty).Trim();

            errorMessage = ValidateSiteNames(siteNames);
            if (errorMessage != null)
                return false;
            if (!ConnectivityChecker.IsValidFqdn(apiFqdn))
            {
                errorMessage = "Please enter a valid API FQDN (e.g. athar.company.local).";
                return false;
            }
            if (!ConnectivityChecker.IsValidFqdn(beFqdn))
            {
                errorMessage = "Please enter a valid BE / Portal FQDN (e.g. atharbe.company.local).";
                return false;
            }
            if (twoServer && !ConnectivityChecker.IsValidIpAddress(otherIp))
            {
                errorMessage = "Please enter a valid IP address for the second server (e.g. 10.0.1.22).";
                return false;
            }

            bool autoSelfSigned = Convert.ToBoolean(_rgCertMode.EditValue ?? true);
            if (!autoSelfSigned)
            {
                var selectedCert = _cmbCertificates.SelectedItem as CertificateOption;
                if (selectedCert == null)
                {
                    errorMessage = "No valid machine SSL certificate selected. Please select one or choose Auto-generate Self-Signed Certificate.";
                    return false;
                }
                _state.SelectedCertThumbprint = selectedCert.Thumbprint;
                _state.SelectedCertStoreName = selectedCert.StoreName;
            }

            foreach (var kvp in siteNames)
                _state.SiteNames[kvp.Key] = kvp.Value;
            _state.ApiFqdn = apiFqdn;
            _state.BeFqdn = beFqdn;
            _state.IsTwoServerDeployment = twoServer;
            _state.OtherServerIp = twoServer ? otherIp : string.Empty;
            _state.UseAutoSelfSignedCert = autoSelfSigned;

            errorMessage = null;
            return true;
        }
    }
}
