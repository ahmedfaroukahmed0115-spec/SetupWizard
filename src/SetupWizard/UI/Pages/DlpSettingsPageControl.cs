using System;
using System.Drawing;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using DevExpress.XtraLayout;
using LayoutVisibility = DevExpress.XtraLayout.Utils.LayoutVisibility;
using SetupWizard.Models;
using SetupWizard.Services;

namespace SetupWizard.UI.Pages
{
    /// <summary>DLP server settings: deployment mode, first administrator, agent endpoint, data protection certificate.</summary>
    public class DlpSettingsPageControl : XtraUserControl
    {
        private RadioGroup _rgMode;
        private TextEdit _txtTenantName;
        private TextEdit _txtTenantCode;
        private TextEdit _txtAdminUser;
        private TextEdit _txtAdminEmail;
        private TextEdit _txtAdminPassword;
        private TextEdit _txtAdminPasswordConfirm;
        private TextEdit _txtAgentHost;
        private CheckEdit _chkPin;
        private CheckEdit _chkWindows;
        private TextEdit _txtWindowsGroup;
        private LayoutControlGroup _windowsGroup;
        private TextEdit _txtDpThumbprint;
        private TextEdit _txtBackupPassword;
        private TextEdit _txtBackupPasswordConfirm;
        private LabelControl _lblStatus;
        private LayoutControlItem _itemTenantName;
        private LayoutControlItem _itemTenantCode;
        private LayoutControlGroup _adminGroup;
        private InstallState _state;

        public event EventHandler<bool> ReadinessChanged;

        public DlpSettingsPageControl()
        {
            InitializeUi();
        }

        private void InitializeUi()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(12);

            var layout = new LayoutControl { Dock = DockStyle.Fill };
            layout.BeginUpdate();

            _rgMode = new RadioGroup();
            _rgMode.Properties.Items.Add(new RadioGroupItem("OnPrem", "On-premises: one organization (tenant) and its administrator"));
            _rgMode.Properties.Items.Add(new RadioGroupItem("Saas", "SaaS: platform operator account; customer tenants are created in the control panel"));
            _rgMode.SelectedIndexChanged += (s, e) => { UpdateModeControls(); NotifyReadiness(); };

            _txtTenantName = NewText("e.g. Contoso");
            _txtTenantCode = NewText("e.g. contoso (used at sign-in; default: default)");
            _txtAdminUser = NewText("e.g. admin");
            _txtAdminEmail = NewText("e.g. it.admin@contoso.com");
            _txtAdminPassword = NewText(null, password: true);
            _txtAdminPasswordConfirm = NewText(null, password: true);
            _txtAgentHost = NewText("default: API FQDN, else this computer's FQDN");
            _chkPin = new CheckEdit { Text = "Pin the SSL certificate's public key in enrollment tokens (needed when devices don't trust its CA)" };
            _chkPin.CheckedChanged += (s, e) => NotifyReadiness();
            _chkWindows = new CheckEdit { Text = "Let domain users sign in to the control panel with Windows (Kerberos/NTLM)" };
            _chkWindows.CheckedChanged += (s, e) => { _txtWindowsGroup.Enabled = _chkWindows.Checked; NotifyReadiness(); };
            _txtWindowsGroup = NewText("e.g. CORP\\DLP-Admins (members become SuperAdmin)");
            _txtWindowsGroup.Enabled = false;
            _txtDpThumbprint = NewText("empty = reuse or create 'CN=DLP Data Protection' in LocalMachine\\My");
            _txtBackupPassword = NewText(null, password: true);
            _txtBackupPasswordConfirm = NewText(null, password: true);

            _lblStatus = new LabelControl
            {
                AutoSizeMode = LabelAutoSizeMode.Vertical,
                Appearance = { Font = new Font("Segoe UI", 8.8f), ForeColor = Color.DarkOrange }
            };

            var root = layout.Root;
            root.GroupBordersVisible = false;

            var modeGroup = root.AddGroup("Deployment Mode");
            modeGroup.AddItem("", _rgMode).TextVisible = false;

            _adminGroup = root.AddGroup("First Administrator (password is used once by the bootstrap and never stored)");
            _itemTenantName = _adminGroup.AddItem("Organization Name:", _txtTenantName);
            _itemTenantCode = _adminGroup.AddItem("Tenant Code:", _txtTenantCode);
            _adminGroup.AddItem("User Name:", _txtAdminUser);
            _adminGroup.AddItem("E-mail:", _txtAdminEmail);
            _adminGroup.AddItem("Password:", _txtAdminPassword);
            _adminGroup.AddItem("Confirm Password:", _txtAdminPasswordConfirm);

            var agentGroup = root.AddGroup("Agent Endpoint (written into device enrollment tokens)");
            agentGroup.AddItem("Agent Host Name:", _txtAgentHost);
            agentGroup.AddItem("", _chkPin).TextVisible = false;

            _windowsGroup = root.AddGroup("Windows Sign-in (on-premises)");
            _windowsGroup.AddItem("", _chkWindows).TextVisible = false;
            _windowsGroup.AddItem("Admin AD Group:", _txtWindowsGroup);

            var dpGroup = root.AddGroup("Data Protection Certificate (encrypts tenant signing keys in the database)");
            dpGroup.AddItem("Existing Thumbprint:", _txtDpThumbprint);
            dpGroup.AddItem("PFX Backup Password:", _txtBackupPassword);
            dpGroup.AddItem("Confirm Backup Password:", _txtBackupPasswordConfirm);

            root.AddItem("", _lblStatus).TextVisible = false;

            layout.EndUpdate();
            Controls.Add(layout);
        }

        private TextEdit NewText(string prompt, bool password = false)
        {
            var t = new TextEdit();
            if (prompt != null) t.Properties.NullValuePrompt = prompt;
            if (password) t.Properties.UseSystemPasswordChar = true;
            t.EditValueChanged += (s, e) => NotifyReadiness();
            return t;
        }

        public void LoadState(InstallState state)
        {
            _state = state;
            var dlp = state.Dlp;
            _rgMode.EditValue = dlp.IsSaas ? "Saas" : "OnPrem";
            _txtTenantName.Text = dlp.TenantName;
            _txtTenantCode.Text = dlp.TenantSubdomain;
            _txtAdminUser.Text = dlp.AdminUserName;
            _txtAdminEmail.Text = dlp.AdminEmail;
            _txtAgentHost.Text = string.IsNullOrWhiteSpace(dlp.AgentHostName) ? state.ApiFqdn : dlp.AgentHostName;
            _chkPin.Checked = dlp.PinServerCertificate;
            _chkWindows.Checked = dlp.EnableWindowsSignIn;
            _txtWindowsGroup.Text = dlp.WindowsAdminGroup;
            _txtWindowsGroup.Enabled = dlp.EnableWindowsSignIn;
            _txtDpThumbprint.Text = dlp.DataProtectionThumbprint;

            _adminGroup.Text = state.Mode == InstallMode.Update
                ? "First Administrator (update: leave the password empty to keep existing accounts)"
                : "First Administrator (password is used once by the bootstrap and never stored)";
            UpdateModeControls();
            NotifyReadiness();
        }

        private void UpdateModeControls()
        {
            bool onPrem = !string.Equals(_rgMode.EditValue as string, "Saas", StringComparison.OrdinalIgnoreCase);
            _itemTenantName.Visibility = onPrem ? LayoutVisibility.Always : LayoutVisibility.Never;
            _itemTenantCode.Visibility = onPrem ? LayoutVisibility.Always : LayoutVisibility.Never;
            _windowsGroup.Visibility = onPrem ? LayoutVisibility.Always : LayoutVisibility.Never;
            if (!onPrem) _chkWindows.Checked = false;
        }

        private DlpSettings ReadSettings()
        {
            return new DlpSettings
            {
                Mode = _rgMode.EditValue as string ?? "OnPrem",
                TenantName = (_txtTenantName.Text ?? string.Empty).Trim(),
                TenantSubdomain = (_txtTenantCode.Text ?? string.Empty).Trim().ToLowerInvariant(),
                AdminUserName = (_txtAdminUser.Text ?? string.Empty).Trim(),
                AdminEmail = (_txtAdminEmail.Text ?? string.Empty).Trim(),
                AdminPassword = _txtAdminPassword.Text ?? string.Empty,
                AgentHostName = (_txtAgentHost.Text ?? string.Empty).Trim(),
                PinServerCertificate = _chkPin.Checked,
                EnableWindowsSignIn = _chkWindows.Checked,
                WindowsAdminGroup = (_txtWindowsGroup.Text ?? string.Empty).Trim(),
                DataProtectionThumbprint = (_txtDpThumbprint.Text ?? string.Empty).Replace(" ", string.Empty).Trim(),
                DataProtectionBackupPassword = _txtBackupPassword.Text ?? string.Empty
            };
        }

        private string ComputeError()
        {
            if (_state == null) return "Installer state not initialized.";
            var settings = ReadSettings();
            string error = settings.Validate(_state.Mode == InstallMode.Update);
            if (error != null) return error;
            if (!string.Equals(_txtAdminPassword.Text ?? string.Empty, _txtAdminPasswordConfirm.Text ?? string.Empty, StringComparison.Ordinal))
                return "The administrator passwords do not match.";
            if (!string.Equals(_txtBackupPassword.Text ?? string.Empty, _txtBackupPasswordConfirm.Text ?? string.Empty, StringComparison.Ordinal))
                return "The backup passwords do not match.";
            return null;
        }

        private void NotifyReadiness()
        {
            string error = ComputeError();
            _lblStatus.Text = error ?? $"✔ Devices will enroll against {DlpConfigurator.BuildAgentPublicUrl(WithSettings())}";
            _lblStatus.Appearance.ForeColor = error == null ? Color.ForestGreen : Color.DarkOrange;
            ReadinessChanged?.Invoke(this, error == null);
        }

        private InstallState WithSettings()
        {
            // Preview only: the agent URL depends on the host name being edited.
            var preview = new InstallState { Config = _state.Config, ApiFqdn = _state.ApiFqdn };
            preview.Dlp = ReadSettings();
            return preview;
        }

        public bool ValidatePage(out string errorMessage)
        {
            errorMessage = ComputeError();
            if (errorMessage != null) return false;
            var settings = ReadSettings();
            var dlp = _state.Dlp;
            dlp.Mode = settings.Mode;
            dlp.TenantName = settings.TenantName;
            dlp.TenantSubdomain = settings.TenantSubdomain;
            dlp.AdminUserName = settings.AdminUserName;
            dlp.AdminEmail = settings.AdminEmail;
            dlp.AdminPassword = settings.AdminPassword;
            dlp.AgentHostName = settings.AgentHostName;
            dlp.PinServerCertificate = settings.PinServerCertificate;
            dlp.EnableWindowsSignIn = settings.EnableWindowsSignIn;
            dlp.WindowsAdminGroup = settings.WindowsAdminGroup;
            dlp.DataProtectionThumbprint = settings.DataProtectionThumbprint;
            dlp.DataProtectionBackupPassword = settings.DataProtectionBackupPassword;
            return true;
        }
    }
}
