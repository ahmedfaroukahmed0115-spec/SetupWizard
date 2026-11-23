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
        private TextEdit _txtNet48SiteName;
        private TextEdit _txtNet8SiteName;
        private LabelControl _lblNet48Binding;
        private LabelControl _lblNet8Binding;
        private RadioGroup _rgCertMode;
        private ComboBoxEdit _cmbCertificates;
        private SimpleButton _btnRefreshCerts;
        private InstallState _state;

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

            _txtNet48SiteName = new TextEdit();
            _txtNet8SiteName = new TextEdit();

            _lblNet48Binding = new LabelControl
            {
                Appearance = { Font = new Font("Consolas", 9.5f, FontStyle.Bold), ForeColor = Color.SteelBlue }
            };

            _lblNet8Binding = new LabelControl
            {
                Appearance = { Font = new Font("Consolas", 9.5f, FontStyle.Bold), ForeColor = Color.SteelBlue }
            };

            _rgCertMode = new RadioGroup();
            _rgCertMode.Properties.Items.Add(new RadioGroupItem(true, "Auto-generate a Self-Signed SSL Certificate (5-year validity, trusted locally)"));
            _rgCertMode.Properties.Items.Add(new RadioGroupItem(false, "Use an existing SSL Certificate from Local Machine Store"));
            _rgCertMode.SelectedIndexChanged += (s, e) => UpdateCertControls();

            _cmbCertificates = new ComboBoxEdit();
            _cmbCertificates.Properties.TextEditStyle = TextEditStyles.DisableTextEditor;

            _btnRefreshCerts = new SimpleButton { Text = "Refresh Certificates", Height = 26 };
            _btnRefreshCerts.Click += (s, e) => LoadCertificates();

            var root = layout.Root;
            root.GroupBordersVisible = false;

            var siteGroup = root.AddGroup("IIS Website & HTTPS Port Bindings");
            siteGroup.AddItem(".NET Framework 4.8 Site Name:", _txtNet48SiteName);
            siteGroup.AddItem(".NET Framework 4.8 Binding:", _lblNet48Binding);
            siteGroup.AddItem(".NET Core 8 Site Name:", _txtNet8SiteName);
            siteGroup.AddItem(".NET Core 8 Binding:", _lblNet8Binding);

            var certGroup = root.AddGroup("SSL Certificate for HTTPS (Ports 443 & 440)");
            certGroup.AddItem("", _rgCertMode).TextVisible = false;
            certGroup.AddItem("Machine Certificate:", _cmbCertificates);
            certGroup.AddItem("", _btnRefreshCerts).TextVisible = false;

            layout.EndUpdate();
            Controls.Add(layout);
        }

        public void LoadState(InstallState state)
        {
            _state = state;
            _txtNet48SiteName.Text = state.Net48SiteName;
            _txtNet8SiteName.Text = state.Net8SiteName;

            _lblNet48Binding.Text = $"HTTPS  *: {state.Config.Net48App.Port}   (App Pool: {state.Config.Net48App.AppPoolName} — .NET CLR v4.0)";
            _lblNet8Binding.Text = $"HTTPS  *: {state.Config.Net8App.Port}   (App Pool: {state.Config.Net8App.AppPoolName} — No Managed Code)";

            _rgCertMode.EditValue = state.UseAutoSelfSignedCert;
            LoadCertificates();
            UpdateCertControls();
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
        }

        private void UpdateCertControls()
        {
            bool autoSelfSigned = Convert.ToBoolean(_rgCertMode.EditValue ?? true);
            _cmbCertificates.Enabled = !autoSelfSigned;
            _btnRefreshCerts.Enabled = !autoSelfSigned;
        }

        public bool ValidatePage(out string errorMessage)
        {
            if (_state == null)
            {
                errorMessage = "Installer state not initialized.";
                return false;
            }

            string s48 = (_txtNet48SiteName.Text ?? string.Empty).Trim();
            string s8 = (_txtNet8SiteName.Text ?? string.Empty).Trim();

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

            _state.Net48SiteName = s48;
            _state.Net8SiteName = s8;
            _state.UseAutoSelfSignedCert = autoSelfSigned;

            errorMessage = null;
            return true;
        }
    }
}
