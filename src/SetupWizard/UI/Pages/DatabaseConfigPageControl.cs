using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using DevExpress.XtraLayout;
using SetupWizard.Models;
using SetupWizard.Services;

namespace SetupWizard.UI.Pages
{
    public class DatabaseConfigPageControl : XtraUserControl
    {
        private TextEdit _txtServer;
        private SpinEdit _spinPort;
        private TextEdit _txtDatabase;
        private RadioGroup _rgAuthMode;
        private TextEdit _txtSqlUsername;
        private TextEdit _txtSqlPassword;
        private TextEdit _txtSvcAccountUser;
        private TextEdit _txtSvcAccountPassword;
        private LayoutControlGroup _grpServiceAccount;
        private CheckEdit _chkTrustCert;
        private CheckEdit _chkRunSqlScripts;
        private SimpleButton _btnTestConnection;
        private LabelControl _lblTestResult;
        private InstallState _state;
        private bool _connectionTestedAndPassed;
        private bool _isLoadingState;

        public event EventHandler<bool> ReadinessChanged;

        public DatabaseConfigPageControl()
        {
            InitializeUi();
        }

        private void InitializeUi()
        {
            Dock = DockStyle.Fill;
            Padding = new Padding(12);

            var layout = new LayoutControl { Dock = DockStyle.Fill };
            layout.BeginUpdate();

            _txtServer = new TextEdit();
            _txtServer.Properties.NullValuePrompt = "e.g. localhost or 192.168.1.50\\SQLEXPRESS";
            _txtServer.EditValueChanged += (s, e) => OnConnectionSettingChanged();

            _spinPort = new SpinEdit();
            _spinPort.Properties.MinValue = 1;
            _spinPort.Properties.MaxValue = 65535;
            _spinPort.Properties.IsFloatValue = false;
            _spinPort.Properties.Mask.EditMask = "d";
            _spinPort.Properties.Mask.UseMaskAsDisplayFormat = true;
            _spinPort.Properties.DisplayFormat.FormatType = DevExpress.Utils.FormatType.Numeric;
            _spinPort.Properties.DisplayFormat.FormatString = "D";
            _spinPort.Properties.EditFormat.FormatType = DevExpress.Utils.FormatType.Numeric;
            _spinPort.Properties.EditFormat.FormatString = "D";
            _spinPort.EditValue = 1433;
            _spinPort.EditValueChanged += (s, e) => OnConnectionSettingChanged();

            _txtDatabase = new TextEdit();
            _txtDatabase.Properties.NullValuePrompt = "e.g. AppDatabase";
            _txtDatabase.EditValueChanged += (s, e) => OnConnectionSettingChanged();

            _rgAuthMode = new RadioGroup();
            _rgAuthMode.Properties.Items.Add(new RadioGroupItem(false, "SQL Server Authentication"));
            _rgAuthMode.Properties.Items.Add(new RadioGroupItem(true, "Windows Authentication (Service Account)"));
            _rgAuthMode.Properties.Columns = 2;
            _rgAuthMode.SelectedIndexChanged += (s, e) =>
            {
                UpdateAuthInputs();
                OnConnectionSettingChanged();
            };

            _txtSqlUsername = new TextEdit();
            _txtSqlUsername.EditValueChanged += (s, e) => OnConnectionSettingChanged();
            _txtSqlPassword = new TextEdit();
            _txtSqlPassword.Properties.UseSystemPasswordChar = true;
            _txtSqlPassword.EditValueChanged += (s, e) => OnConnectionSettingChanged();

            _txtSvcAccountUser = new TextEdit();
            _txtSvcAccountUser.Properties.NullValuePrompt = @"e.g. DOMAIN\svc_app or .\svc_app";
            _txtSvcAccountUser.EditValueChanged += (s, e) => NotifyReadiness();
            _txtSvcAccountPassword = new TextEdit();
            _txtSvcAccountPassword.Properties.UseSystemPasswordChar = true;
            _txtSvcAccountPassword.EditValueChanged += (s, e) => NotifyReadiness();

            _chkTrustCert = new CheckEdit
            {
                Text = "Trust Server Certificate (recommended for self-signed SQL Server SSL)",
                Checked = true
            };
            _chkTrustCert.CheckedChanged += (s, e) => OnConnectionSettingChanged();

            _chkRunSqlScripts = new CheckEdit
            {
                Text = "Run database SQL script(s) from Payloads\\Database during installation",
                Checked = true
            };

            _btnTestConnection = new SimpleButton
            {
                Text = "Test SQL Server Connection",
                Height = 30
            };
            _btnTestConnection.Click += async (s, e) => await TestConnectionAsync();

            _lblTestResult = new LabelControl
            {
                AutoSizeMode = LabelAutoSizeMode.Vertical,
                Text = "Enter database settings above. These values will update web.config, appsettings.json, and service configs.",
                Appearance = { Font = new Font("Segoe UI", 9f) }
            };

            var root = layout.Root;
            root.GroupBordersVisible = false;

            var dbGroup = root.AddGroup("SQL Server Connection Details");
            dbGroup.AddItem("Server / Host:", _txtServer);
            dbGroup.AddItem("Port:", _spinPort);
            dbGroup.AddItem("Database Name:", _txtDatabase);
            dbGroup.AddItem("Authentication:", _rgAuthMode);
            dbGroup.AddItem("SQL Username:", _txtSqlUsername);
            dbGroup.AddItem("SQL Password:", _txtSqlPassword);
            dbGroup.AddItem("", _chkTrustCert).TextVisible = false;
            dbGroup.AddItem("", _chkRunSqlScripts).TextVisible = false;

            _grpServiceAccount = root.AddGroup("Windows Service Account (Applied to IIS Websites & Both Windows Services)");
            _grpServiceAccount.AddItem("Service Account User:", _txtSvcAccountUser);
            _grpServiceAccount.AddItem("Service Account Password:", _txtSvcAccountPassword);

            var testGroup = root.AddGroup("Connection Verification");
            testGroup.AddItem("", _btnTestConnection).TextVisible = false;
            testGroup.AddItem("", _lblTestResult).TextVisible = false;

            layout.EndUpdate();
            Controls.Add(layout);
        }

        public void LoadState(InstallState state)
        {
            _isLoadingState = true;
            try
            {
                _state = state;
                _txtServer.Text = state.DbServer;
                _spinPort.EditValue = state.DbPort;
                _txtDatabase.Text = state.DbName;
                _rgAuthMode.EditValue = state.DbUseWindowsAuth;
                _txtSqlUsername.Text = state.DbUsername;
                _txtSqlPassword.Text = state.DbPassword;
                _txtSvcAccountUser.Text = state.ServiceAccountUsername;
                _txtSvcAccountPassword.Text = state.ServiceAccountPassword;
                _chkTrustCert.Checked = state.DbTrustServerCertificate;
                _chkRunSqlScripts.Checked = state.RunDatabaseScripts;
                UpdateAuthInputs();
            }
            finally
            {
                _isLoadingState = false;
            }

            if (!_connectionTestedAndPassed)
            {
                _lblTestResult.Text = "Click 'Test SQL Server Connection' to verify database connectivity before continuing.";
                _lblTestResult.Appearance.ForeColor = Color.DarkOrange;
            }
            NotifyReadiness();
        }

        public void SaveToState()
        {
            if (_state == null) return;
            _state.DbServer = (_txtServer.Text ?? string.Empty).Trim();
            _state.DbPort = Convert.ToInt32(_spinPort.EditValue ?? 1433);
            _state.DbName = (_txtDatabase.Text ?? string.Empty).Trim();
            _state.DbUseWindowsAuth = Convert.ToBoolean(_rgAuthMode.EditValue ?? false);
            _state.DbUsername = (_txtSqlUsername.Text ?? string.Empty).Trim();
            _state.DbPassword = _txtSqlPassword.Text ?? string.Empty;
            _state.ServiceAccountUsername = (_txtSvcAccountUser.Text ?? string.Empty).Trim();
            _state.ServiceAccountPassword = _txtSvcAccountPassword.Text ?? string.Empty;
            _state.DbTrustServerCertificate = _chkTrustCert.Checked;
            _state.RunDatabaseScripts = _chkRunSqlScripts.Checked;
        }

        public bool ValidatePage(out string errorMessage)
        {
            SaveToState();

            if (string.IsNullOrWhiteSpace(_state.DbServer))
            {
                errorMessage = "Please enter the SQL Server hostname or IP address.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(_state.DbName))
            {
                errorMessage = "Please enter the Database Name.";
                return false;
            }
            if (!_state.DbUseWindowsAuth && string.IsNullOrWhiteSpace(_state.DbUsername))
            {
                errorMessage = "Please enter a SQL Server username, or switch to Windows Authentication.";
                return false;
            }
            if (_state.DbUseWindowsAuth)
            {
                if (string.IsNullOrWhiteSpace(_state.ServiceAccountUsername))
                {
                    errorMessage = "Please enter the Windows Service Account username (e.g. DOMAIN\\svc_app) to run the IIS websites and Windows services.";
                    return false;
                }
                if (string.IsNullOrEmpty(_state.ServiceAccountPassword))
                {
                    errorMessage = "Please enter the password for the Windows Service Account.";
                    return false;
                }
            }

            if (!_connectionTestedAndPassed)
            {
                errorMessage = "Please click 'Test SQL Server Connection' and verify connectivity succeeds before continuing.";
                return false;
            }

            errorMessage = null;
            return true;
        }

        private void OnConnectionSettingChanged()
        {
            if (_isLoadingState) return;
            _connectionTestedAndPassed = false;
            _lblTestResult.Text = "Connection settings changed — click 'Test SQL Server Connection' to enable Next.";
            _lblTestResult.Appearance.ForeColor = Color.DarkOrange;
            NotifyReadiness();
        }

        private bool ComputeReadiness()
        {
            if (!_connectionTestedAndPassed)
                return false;

            if (string.IsNullOrWhiteSpace(_txtServer.Text) || string.IsNullOrWhiteSpace(_txtDatabase.Text))
                return false;

            bool winAuth = Convert.ToBoolean(_rgAuthMode.EditValue ?? false);
            if (!winAuth)
            {
                return !string.IsNullOrWhiteSpace(_txtSqlUsername.Text);
            }

            return !string.IsNullOrWhiteSpace(_txtSvcAccountUser.Text)
                && !string.IsNullOrEmpty(_txtSvcAccountPassword.Text);
        }

        private void NotifyReadiness()
        {
            ReadinessChanged?.Invoke(this, ComputeReadiness());
        }

        private void UpdateAuthInputs()
        {
            bool winAuth = Convert.ToBoolean(_rgAuthMode.EditValue ?? false);
            _txtSqlUsername.Enabled = !winAuth;
            _txtSqlPassword.Enabled = !winAuth;
            _grpServiceAccount.Enabled = winAuth;
            _txtSvcAccountUser.Enabled = winAuth;
            _txtSvcAccountPassword.Enabled = winAuth;
        }

        private async Task TestConnectionAsync()
        {
            SaveToState();
            if (string.IsNullOrWhiteSpace(_state.DbServer) || string.IsNullOrWhiteSpace(_state.DbName))
            {
                _lblTestResult.Text = "Please enter SQL Server Host and Database Name before testing.";
                _lblTestResult.Appearance.ForeColor = Color.Firebrick;
                return;
            }

            _btnTestConnection.Enabled = false;
            _connectionTestedAndPassed = false;
            NotifyReadiness();
            _lblTestResult.Text = $"Testing connection to {_state.DbServer}:{_state.DbPort} / {_state.DbName}...";
            _lblTestResult.Appearance.ForeColor = Color.DimGray;

            try
            {
                var result = await SqlConnectionTester.TestConnectionAsync(
                    _state.DbServer,
                    _state.DbPort,
                    _state.DbName,
                    _state.DbUseWindowsAuth,
                    _state.DbUsername,
                    _state.DbPassword,
                    _state.DbTrustServerCertificate);

                _connectionTestedAndPassed = result.Success;
                _lblTestResult.Text = result.Message;
                _lblTestResult.Appearance.ForeColor = result.Success ? Color.ForestGreen : Color.Firebrick;
                _state.Logger?.Info($"[DB Test] {_state.DbServer},{_state.DbPort} / {_state.DbName}: {(result.Success ? "Passed" : "Failed")} — {result.Message}");
            }
            finally
            {
                _btnTestConnection.Enabled = true;
                NotifyReadiness();
            }
        }
    }
}
