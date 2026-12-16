using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using SetupWizard.Models;
using SetupWizard.Services;
using Xunit;

namespace SetupWizard.Tests
{
    public class DlpConfiguratorTests : IDisposable
    {
        // Self-signed test certificates; expected pins computed with:
        // openssl x509 -pubkey -noout | openssl pkey -pubin -outform der | openssl dgst -sha256 -binary | base64
        private const string RsaCert = "MIIDBzCCAe+gAwIBAgIUPzHUwYS/rhHQJRay3reqCGWo6XkwDQYJKoZIhvcNAQELBQAwEzERMA8GA1UEAwwIZGxwLnRlc3QwHhcNMjYxMjE2MTMyNDU1WhcNMzYxMjEzMTMyNDU1WjATMREwDwYDVQQDDAhkbHAudGVzdDCCASIwDQYJKoZIhvcNAQEBBQADggEPADCCAQoCggEBAK1SIeb8YgM56KXSjcemxyDXgWIyrEod5IGGqZt3nTEWhNQb7Sg/vw270TLfavzEQHYRmKdYWMEVJkmAnJHeQT9R252BGh4eVxOgLWZ4W6LHXe2gCALqcB+WcsySZ/GBQb35HHwSxbu5nFApMIYynnx+ZzG0dl+Xh52FoLjpryCMMLLlt18L031f//LyW73yoqbTmLjaPjjpQf8TtZhGEsLsyh0a47LEcGOI+2gS6iVUDVsK46tsIpxk4VyyTiOTLeDGgTQOkxUawOYw4gV5x1UZJnqCjH5+IshVaARF1v6IXZDEbBUUB2+FH18QsTt+1chDh+T7UCifZ5o/dywUQfsCAwEAAaNTMFEwHQYDVR0OBBYEFIxzQwhERJJDFOp4AtAX+9EqD9ftMB8GA1UdIwQYMBaAFIxzQwhERJJDFOp4AtAX+9EqD9ftMA8GA1UdEwEB/wQFMAMBAf8wDQYJKoZIhvcNAQELBQADggEBABki/53HDSpyNCXnnzRM2SGyv6kTwcHNQI9lrvrRZ73NMpUiFB7NEiDNummN5YXmO+B2z0/KzW+JXJgCEt3Xn0vrAtKJoLzpAHzjafNlRqu/3Ikulve9Zubhv2pn1VIR/0YyvWEE4+ouMTf2BC/vh6rnwUBNJIkEIPXb2rIjzXaI3g6jBpdKxDB4qYXQ4yk9otdEgtv7IQuHkCUcL6upL/h3LxgeYIrPOtVkk5GSfx2Y1w03u2kRT8U9z15gEQF+KpoysR2vaqomFVazj3gAUnGkMSUjPyo/hZcrWfLwf71jbxDafkX5EltqClU1EOgUMpXyr1kF/yoOC9i0JB8BH/I=";
        private const string RsaPin = "Cz/rlyJzDPoMjbIx3FEo63IVYZlxanVsvvv/o/uFWOc=";
        private const string EcCert = "MIIBejCCAR+gAwIBAgIUOwbULC9UkMr/qSdf1FN/Z5B1OcQwCgYIKoZIzj0EAwIwEjEQMA4GA1UEAwwHZWMudGVzdDAeFw0yNjEyMTYxMzI0NTVaFw0zNjEyMTMxMzI0NTVaMBIxEDAOBgNVBAMMB2VjLnRlc3QwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAQBwSTPHx22kIL49IY0wVoZ7Urdf6wIe1vhCf60QnlpakKlkVVfMh6iVbhYq1womww+d/StmJSwJ0iLJTejiDB9o1MwUTAdBgNVHQ4EFgQULnGGZEMEL1lWpuElffVVGuWg9GwwHwYDVR0jBBgwFoAULnGGZEMEL1lWpuElffVVGuWg9GwwDwYDVR0TAQH/BAUwAwEB/zAKBggqhkjOPQQDAgNJADBGAiEAm3jwfEi/YO4LVW3U88R6Rz/aNkR8XLKPWArhPN0x5sMCIQCsy6xJAjDk4pbfeiv1pa7pIxUdi+ucLJBnh23DSepQQg==";
        private const string EcPin = "POOT3i3P6LyqHIBR8+LZXlPIrPZ6lSlFtgoQWtjC8ns=";

        private readonly string _tempDir;

        public DlpConfiguratorTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "DlpConfiguratorTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        public void Dispose()
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }

        [Theory]
        [InlineData(RsaCert, RsaPin)]
        [InlineData(EcCert, EcPin)]
        public void ComputeSpkiPin_MatchesOpenSsl(string certBase64, string expectedPin)
        {
            Assert.Equal(expectedPin, DlpConfigurator.ComputeSpkiPin(Convert.FromBase64String(certBase64)));
        }

        [Fact]
        public void ComputeSpkiPin_RejectsNonCertificate()
        {
            Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => DlpConfigurator.ComputeSpkiPin(new byte[] { 0x04, 0x01, 0x00 }));
        }

        [Fact]
        public void BootstrapEnvironment_OnPrem_CarriesTenantAndAdmin()
        {
            var state = new InstallState();
            state.Dlp = new DlpSettings { Mode = "OnPrem", TenantName = "Contoso", TenantSubdomain = "contoso", AdminUserName = "admin", AdminEmail = "a@contoso.test", AdminPassword = "Very-Long-Password-1" };

            var env = DlpConfigurator.BuildBootstrapEnvironment(state);

            Assert.Equal("OnPrem", env["Bootstrap__Mode"]);
            Assert.Equal("Contoso", env["Bootstrap__Tenant__Name"]);
            Assert.Equal("Very-Long-Password-1", env["Bootstrap__Tenant__Admin__Password"]);
            Assert.False(env.ContainsKey("Bootstrap__PlatformOperator__UserName"));
        }

        [Fact]
        public void BootstrapEnvironment_Saas_CreatesOperator_AndUpdateWithoutPasswordOnlyMigrates()
        {
            var state = new InstallState();
            state.Dlp = new DlpSettings { Mode = "Saas", AdminUserName = "operator", AdminEmail = "op@dlp.test", AdminPassword = "Very-Long-Password-1" };
            Assert.Equal("operator", DlpConfigurator.BuildBootstrapEnvironment(state)["Bootstrap__PlatformOperator__UserName"]);

            state.Dlp.AdminPassword = string.Empty;
            var env = DlpConfigurator.BuildBootstrapEnvironment(state);
            Assert.Equal(2, env.Count);
            Assert.Equal("true", env["Bootstrap__ApplyMigrations"]);
        }

        [Fact]
        public void WriteAppSettings_PatchesAdminAgentAndWorker()
        {
            var state = NewDlpState();
            state.Dlp.ResolvedDataProtectionThumbprint = "ABCDEF";
            state.Dlp.ServerPin = RsaPin;
            state.Dlp.AgentHostName = "dlp.corp.local";
            state.Dlp.EnableWindowsSignIn = true;
            state.Dlp.WindowsAdminGroup = @"CORP\DLP-Admins";

            string admin = WriteJson(state.GetWebAppTargetPath(state.Config.FindApp("DlpAdmin")), @"{ ""Bootstrap"": { ""Mode"": ""OnPrem"", ""Tenant"": { ""Name"": ""x"" } }, ""Keep"": 1 }");
            string agent = WriteJson(state.GetWebAppTargetPath(state.Config.FindApp("DlpAgent")), "{}");
            string worker = WriteJson(state.GetServiceTargetPath(state.Config.WindowsServices[0]), "{}");

            new DlpConfigurator().WriteAppSettings(state, _ => { });

            var a = JObject.Parse(File.ReadAllText(admin));
            Assert.Equal("ABCDEF", (string)a["DataProtection"]["Certificate"]["Thumbprint"]);
            Assert.Equal("https://dlp.corp.local:8443/", (string)a["AgentEndpoint"]["PublicUrl"]);
            Assert.Equal(RsaPin, (string)a["AgentEndpoint"]["TlsPins"][0]);
            Assert.Equal("Saas", (string)a["Bootstrap"]["Mode"]);
            Assert.Equal(JTokenType.Null, a["Bootstrap"]["Tenant"].Type);
            Assert.Equal(1, (int)a["Keep"]);
            Assert.True((bool)a["WindowsAuth"]["Enabled"]);
            Assert.Equal(@"CORP\DLP-Admins", (string)a["WindowsAuth"]["RoleGroups"]["SuperAdmin"][0]);

            var g = JObject.Parse(File.ReadAllText(agent));
            Assert.Equal(RsaPin, (string)g["AgentEndpoint"]["TlsPins"][0]);
            Assert.Null(g["Bootstrap"]);

            var w = JObject.Parse(File.ReadAllText(worker));
            Assert.Equal("LocalMachine", (string)w["DataProtection"]["Certificate"]["StoreLocation"]);
            Assert.Null(w["AgentEndpoint"]);
        }

        [Fact]
        public void AgentPublicUrl_FallsBackToApiFqdn_AndOmitsDefaultPort()
        {
            var state = NewDlpState();
            state.ApiFqdn = "api.corp.local";
            Assert.Equal("https://api.corp.local:8443/", DlpConfigurator.BuildAgentPublicUrl(state));

            state.Config.FindApp("DlpAgent").Port = 443;
            state.Dlp.AgentHostName = "agents.corp.local";
            Assert.Equal("https://agents.corp.local/", DlpConfigurator.BuildAgentPublicUrl(state));
        }

        [Fact]
        public void KeyReaders_AreAppPools_OrTheCustomServiceAccount()
        {
            var state = NewDlpState();
            Assert.Equal(new[] { "IIS AppPool\\DlpAdminPool", "IIS AppPool\\DlpAgentPool" }, DlpConfigurator.GetKeyReaders(state));

            state.DbUseWindowsAuth = true;
            state.ServiceAccountUsername = "CORP\\svc_dlp";
            Assert.Equal(new[] { "CORP\\svc_dlp" }, DlpConfigurator.GetKeyReaders(state));
        }

        [Theory]
        [InlineData("OnPrem", "Contoso", "admin", "a@b.c", "Long-Enough-Pass1", "Backup-Password-1", false, null)]
        [InlineData("OnPrem", "", "admin", "a@b.c", "Long-Enough-Pass1", "Backup-Password-1", false, "tenant")]
        [InlineData("Saas", "", "operator", "a@b.c", "Long-Enough-Pass1", "Backup-Password-1", false, null)]
        [InlineData("OnPrem", "Contoso", "admin", "a@b.c", "short", "Backup-Password-1", false, "12 characters")]
        [InlineData("OnPrem", "Contoso", "admin", "a@b.c", "Long-Enough-Pass1", "", false, "backup password")]
        [InlineData("OnPrem", "", "", "", "", "", true, null)]
        [InlineData("OnPrem", "", "", "", "", "", true, "AD group", true)]
        [InlineData("Saas", "", "", "", "", "", true, "on-premises", true)]
        public void DlpSettings_Validate(string mode, string tenant, string user, string email, string password, string backup, bool isUpdate, string expectedError, bool windows = false)
        {
            var settings = new DlpSettings { Mode = mode, TenantName = tenant, AdminUserName = user, AdminEmail = email, AdminPassword = password, DataProtectionBackupPassword = backup, EnableWindowsSignIn = windows };

            string error = settings.Validate(isUpdate);

            if (expectedError == null) Assert.Null(error);
            else Assert.Contains(expectedError, error, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void SampleDlpConfig_Loads()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            while (dir != null && !Directory.Exists(Path.Combine(dir, "samples"))) dir = Path.GetDirectoryName(dir);
            Assert.NotNull(dir);
            File.Copy(Path.Combine(dir, "samples", "dlp-server.installer.config.json"), Path.Combine(_tempDir, "installer.config.json"));

            var cfg = InstallerConfig.Load(_tempDir);

            Assert.Equal(new[] { "DlpAdmin", "DlpAgent" }, System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(cfg.Apps, a => a.Key)));
            Assert.True(cfg.FindApp(cfg.Dlp.AgentWebAppKey).RequireClientCertificate);
            Assert.False(cfg.NeedsDotNet48);
            Assert.True(cfg.NeedsWebSockets);
            Assert.False(cfg.Prerequisites.RequireUrlRewrite);
            Assert.Equal("DlpWorker", Assert.Single(cfg.WindowsServices).ServiceName);
        }

        private InstallState NewDlpState()
        {
            var state = new InstallState { SelectedDrive = _tempDir, RootFolderName = "Dlp" };
            state.Config.IisRootFolderName = "inetpub";
            state.Config.WebApps = new List<WebAppConfig>
            {
                new WebAppConfig { Key = "DlpAdmin", Runtime = WebAppRuntime.AspNetCore, Port = 443, AppPoolName = "DlpAdminPool", SubFolder = "DlpAdmin" },
                new WebAppConfig { Key = "DlpAgent", Runtime = WebAppRuntime.AspNetCore, Port = 8443, AppPoolName = "DlpAgentPool", SubFolder = "DlpAgent", RequireClientCertificate = true }
            };
            state.Config.WindowsServices = new List<WindowsServiceConfig> { new WindowsServiceConfig { ServiceName = "DlpWorker", SubFolder = "DlpWorker" } };
            state.Config.Dlp = new DlpServerConfig();
            state.Dlp = new DlpSettings { Mode = "Saas" };
            return state;
        }

        private static string WriteJson(string dir, string json)
        {
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "appsettings.json");
            File.WriteAllText(path, json);
            return path;
        }
    }
}
