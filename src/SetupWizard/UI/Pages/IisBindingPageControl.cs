using System;
using System.Collections.Generic;
using System.Drawing;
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
        private TextEdit _txtAtharAdminPortalSiteName;
        private TextEdit _txtAtharAPISiteName;
        private LabelControl _lblAtharAdminPortalBinding;
        private LabelControl _lblAtharAPIBinding;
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

            _txtAtharAdminPortalSiteName = new TextEdit();
            _txtAtharAdminPortalSiteName.EditValueChanged += (s, e) => NotifyReadiness();
            _txtAtharAPISiteName = new TextEdit();
            _txtAtharAPISiteName.EditValueChanged += (s, e) => NotifyReadiness();

            _lblAtharAdminPortalBinding = new LabelControl
            {
                Appearance = { Font = new Font("Consolas", 9.5f, FontStyle.Bold), ForeColor = Color.FromArgb(79, 0, 140) }
            };

            _lblAtharAPIBinding = new LabelControl
            {
                Appearance = { Font = new Font("Consolas", 9.5f, FontStyle.Bold), ForeColor = Color.FromArgb(79, 0, 140) }
            };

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
            siteGroup.AddItem(".NET Framework 4.8 Site Name:", _txtAtharAdminPortalSiteName);
            siteGroup.AddItem(".NET Framework 4.8 Binding:", _lblAtharAdminPortalBinding);
            siteGroup.AddItem(".NET Core 8 Site Name:", _txtAtharAPISiteName);
            siteGroup.AddItem(".NET Core 8 Binding:", _lblAtharAPIBinding);

            var certGroup = root.AddGroup("SSL Certificate for HTTPS (Ports 443 & 440)");
            certGroup.AddItem("", _rgCertMode).TextVisible = false;
            certGroup.AddItem("Machine Certificate:", _cmbCertificates);
            certGroup.AddItem("", _btnRefreshCerts).TextVisible = false;

            var endpointGroup = root.AddGroup("FQDN Endpoints & Two-Server Topology (Reflected in web.config & appsettings.json)");
            endpointGroup.AddItem("API FQDN:", _txtApiFqdn);
            endpointGroup.AddItem("BE / Portal FQDN:", _txtBeFqdn);
            endpointGroup.AddItem("", _chkTwoServer).TextVisible = false;
            endpointGroup.AddItem("Other Server IP:", _txtOtherServerIp);
            endpointGroup.AddItem("", _lblEndpointStatus).TextVisible = false;

            var mkGroup = root.AddGroup("Web Farm / Load Balancer Machine Key (.NET 4.8 Portal)");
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
            _txtAtharAdminPortalSiteName.Text = state.AtharAdminPortalSiteName;
            _txtAtharAPISiteName.Text = state.AtharAPISiteName;

            _lblAtharAdminPortalBinding.Text = $"HTTPS  *: {state.Config.AtharAdminPortal.Port}   (App Pool: {state.Config.AtharAdminPortal.AppPoolName} — .NET CLR v4.0)";
            _lblAtharAPIBinding.Text = $"HTTPS  *: {state.Config.AtharAPI.Port}   (App Pool: {state.Config.AtharAPI.AppPoolName} — No Managed Code)";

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
                            "Shared machine key imported successfully! This exact key will be written to AtharAdminPortal\\web.config.",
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
                FileName = "AtharAdminPortal_MachineKey.json"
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
            string site1 = (_txtAtharAdminPortalSiteName.Text ?? string.Empty).Trim();
            string site2 = (_txtAtharAPISiteName.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(site1) || string.IsNullOrWhiteSpace(site2))
                return false;
            if (string.Equals(site1, site2, StringComparison.OrdinalIgnoreCase))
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

            string s48 = (_txtAtharAdminPortalSiteName.Text ?? string.Empty).Trim();
            string s8 = (_txtAtharAPISiteName.Text ?? string.Empty).Trim();
            string apiFqdn = (_txtApiFqdn.Text ?? string.Empty).Trim();
            string beFqdn = (_txtBeFqdn.Text ?? string.Empty).Trim();
            bool twoServer = _chkTwoServer.Checked;
            string otherIp = (_txtOtherServerIp.Text ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(s48) || string.IsNullOrWhiteSpace(s8))
            {
                errorMessage = "Please enter valid IIS site names for both applications.";
                return false;
            }
            if (string.Equals(s48, s8, StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = "The two IIS websites must have distinct site names.";
                return false;
            }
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

            _state.AtharAdminPortalSiteName = s48;
            _state.AtharAPISiteName = s8;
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
