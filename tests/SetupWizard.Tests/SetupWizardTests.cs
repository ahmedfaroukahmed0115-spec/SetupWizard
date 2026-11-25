using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;
using SetupWizard.Models;
using SetupWizard.Services;
using Xunit;

namespace SetupWizard.Tests
{
    public class SetupWizardTests : IDisposable
    {
        private readonly string _tempDir;

        public SetupWizardTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "SetupWizardTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        public void Dispose()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [Fact]
        public void BuildConnectionString_SqlAuth_IncludesHostPortAndCredentials()
        {
            string connStr = SqlConnectionTester.BuildConnectionString(
                server: "10.0.0.15",
                port: 1434,
                database: "ProdDb",
                useWindowsAuth: false,
                username: "appuser",
                password: "Secret!123",
                trustServerCertificate: true);

            Assert.Contains("Data Source=10.0.0.15,1434", connStr);
            Assert.Contains("Initial Catalog=ProdDb", connStr);
            Assert.Contains("User ID=appuser", connStr);
            Assert.Contains("Password=Secret!123", connStr);
            Assert.Contains("Integrated Security=False", connStr);
        }

        [Fact]
        public void BuildConnectionString_WindowsAuth_SetsIntegratedSecurityTrue()
        {
            string connStr = SqlConnectionTester.BuildConnectionString(
                server: "localhost",
                port: 1433,
                database: "LocalDb",
                useWindowsAuth: true,
                username: null,
                password: null,
                trustServerCertificate: true);

            Assert.Contains("Data Source=localhost,1433", connStr);
            Assert.Contains("Initial Catalog=LocalDb", connStr);
            Assert.Contains("Integrated Security=True", connStr);
        }

        [Fact]
        public void UpdateWebConfig_PatchesTargetConnectionStringAndCreatesBackup()
        {
            string webConfig = Path.Combine(_tempDir, "web.config");
            File.WriteAllText(webConfig, @"<?xml version=""1.0"" encoding=""utf-8""?>
<configuration>
  <connectionStrings>
    <add name=""DefaultConnection"" connectionString=""OldValue"" providerName=""System.Data.SqlClient"" />
    <add name=""OtherConnection"" connectionString=""KeepMe"" providerName=""System.Data.SqlClient"" />
  </connectionStrings>
</configuration>");

            var updater = new ConfigUpdater();
            string newConn = "Data Source=db01,1433;Initial Catalog=MyApp;Integrated Security=True";
            updater.UpdateWebConfig(webConfig, newConn, new[] { "DefaultConnection" });

            Assert.True(File.Exists(webConfig + ".bak"));

            var doc = XDocument.Load(webConfig);
            var adds = doc.Root.Element("connectionStrings").Elements("add").ToList();
            Assert.Equal(newConn, (string)adds[0].Attribute("connectionString"));
            Assert.Equal("KeepMe", (string)adds[1].Attribute("connectionString"));
        }

        [Fact]
        public void UpdateAppSettings_PatchesConnectionStringsAndPreservesOtherKeys()
        {
            string appSettings = Path.Combine(_tempDir, "appsettings.json");
            File.WriteAllText(appSettings, @"{
  ""AllowedHosts"": ""*"",
  ""ConnectionStrings"": {
    ""DefaultConnection"": ""OldValue"",
    ""AuditConnection"": ""KeepMe""
  }
}");

            var updater = new ConfigUpdater();
            string newConn = "Data Source=db01,1433;Initial Catalog=MyApp;Integrated Security=True";
            updater.UpdateAppSettings(appSettings, newConn, new[] { "DefaultConnection" });

            Assert.True(File.Exists(appSettings + ".bak"));

            var json = JObject.Parse(File.ReadAllText(appSettings));
            Assert.Equal("*", (string)json["AllowedHosts"]);
            Assert.Equal(newConn, (string)json["ConnectionStrings"]["DefaultConnection"]);
            Assert.Equal("KeepMe", (string)json["ConnectionStrings"]["AuditConnection"]);
        }

        [Fact]
        public async Task DeployPayloadAsync_ExtractsZipArchiveToTargetFolder()
        {
            string payloadsDir = Path.Combine(_tempDir, "Payloads");
            string srcAppDir = Path.Combine(_tempDir, "SrcApp");
            string targetDir = Path.Combine(_tempDir, "DeployedApp");
            Directory.CreateDirectory(payloadsDir);
            Directory.CreateDirectory(srcAppDir);

            File.WriteAllText(Path.Combine(srcAppDir, "appsettings.json"), "{\"Test\": true}");
            ZipFile.CreateFromDirectory(srcAppDir, Path.Combine(payloadsDir, "Net8App.zip"));

            var svc = new DeploymentService();
            await svc.DeployPayloadAsync(payloadsDir, "Net8App", targetDir, _ => { });

            Assert.True(File.Exists(Path.Combine(targetDir, "appsettings.json")));
        }

        [Fact]
        public void InstallerConfig_LoadDefaults_HasPorts443And440Https()
        {
            var cfg = InstallerConfig.Load(_tempDir);
            Assert.Equal(443, cfg.AtharAdminPortal.Port);
            Assert.True(cfg.AtharAdminPortal.UseHttps);
            Assert.Equal(440, cfg.AtharAPI.Port);
            Assert.True(cfg.AtharAPI.UseHttps);
            Assert.Equal(2, cfg.WindowsServices.Count);
            Assert.Equal("Logs", cfg.LogsFolderName);
            Assert.Equal("UpgradeFiles", cfg.UpgradeFolderName);
        }

        [Fact]
        public void SqlScriptRunner_SplitBatches_HandlesGoSeparatorsAndComments()
        {
            string sql = @"
CREATE TABLE dbo.T1 (Id INT);
GO
INSERT INTO dbo.T1 VALUES (1);
  go -- comment after GO
INSERT INTO dbo.T1 VALUES (2);
GO
";
            var batches = SqlScriptRunner.SplitBatches(sql);
            Assert.Equal(3, batches.Count);
            Assert.Contains("CREATE TABLE dbo.T1", batches[0]);
            Assert.Contains("VALUES (1)", batches[1]);
            Assert.Contains("VALUES (2)", batches[2]);
        }

        [Fact]
        public void InstallState_ComputesSupportFoldersAndCustomServiceAccount()
        {
            var state = new InstallState
            {
                SelectedDrive = @"D:\",
                RootFolderName = "MySuite",
                DbUseWindowsAuth = true,
                ServiceAccountUsername = @"CORP\svc_web"
            };

            Assert.Equal(@"D:\inetpub", state.IisRootPath);
            Assert.Equal(@"D:\inetpub\wwwroot", state.IisWwwRootPath);
            Assert.Equal(@"D:\inetpub\wwwroot\AtharAdminPortal", state.AtharAdminPortalTargetPath);
            Assert.Equal(@"D:\inetpub\wwwroot\AtharAPI", state.AtharAPITargetPath);
            Assert.Equal(@"D:\MySuite\Logs", state.LogsFolderPath);
            Assert.Equal(@"D:\MySuite\UpgradeFiles", state.UpgradeFolderPath);
            Assert.True(state.HasCustomServiceAccount);

            state.DbUseWindowsAuth = false;
            Assert.False(state.HasCustomServiceAccount);
        }

        [Fact]
        public void UpdateConfigFileHybrid_ReplacesAllTokensInNet48ServiceConfig()
        {
            string svcConfig = Path.Combine(_tempDir, "AtharBEService.exe.config");
            File.WriteAllText(svcConfig, @"<?xml version=""1.0"" encoding=""utf-8""?>
<configuration>
  <connectionStrings>
    <add name=""DefaultConnection"" connectionString=""Server=TO_BE_REPLACED_SERVER,TO_BE_REPLACED_PORT;Database=TO_BE_REPLACED_DB;TO_BE_REPLACED_AUTH"" />
  </connectionStrings>
  <appSettings>
    <add key=""LogsPath"" value=""TO_BE_REPLACED_LOGS_PATH"" />
    <add key=""UpgradePath"" value=""TO_BE_REPLACED_UPGRADE_PATH"" />
  </appSettings>
</configuration>");

            var state = new InstallState
            {
                SelectedDrive = @"E:\",
                RootFolderName = "MySuite",
                DbServer = "sql01.corp.local",
                DbPort = 1435,
                DbName = "ProdAppDb",
                DbUseWindowsAuth = true
            };

            var updater = new ConfigUpdater();
            var tokens = ConfigUpdater.BuildTokenMap(state);
            updater.UpdateConfigFileHybrid(svcConfig, isJson: false, "FallbackIgnored", new[] { "DefaultConnection" }, tokens);

            string result = File.ReadAllText(svcConfig);
            Assert.Contains("Server=sql01.corp.local,1435;Database=ProdAppDb;Integrated Security=True;", result);
            Assert.Contains(@"value=""E:\MySuite\Logs""", result);
            Assert.Contains(@"value=""E:\MySuite\UpgradeFiles""", result);
            Assert.DoesNotContain("TO_BE_REPLACED_", result);
        }

        [Fact]
        public void UpdateConfigFileHybrid_EscapesWindowsPathsForJsonAppSettings()
        {
            string jsonPath = Path.Combine(_tempDir, "appsettings.json");
            File.WriteAllText(jsonPath, @"{
  ""Paths"": { ""Logs"": ""TO_BE_REPLACED_LOGS_PATH"" },
  ""ConnectionStrings"": { ""DefaultConnection"": ""Server=TO_BE_REPLACED_SERVER,TO_BE_REPLACED_PORT;Database=TO_BE_REPLACED_DB;TO_BE_REPLACED_AUTH"" }
}");

            var state = new InstallState
            {
                SelectedDrive = @"D:\",
                RootFolderName = "Suite",
                DbServer = "10.1.2.3",
                DbPort = 1433,
                DbName = "CoreDb",
                DbUseWindowsAuth = false,
                DbUsername = "dbuser",
                DbPassword = "P@ss"
            };

            var updater = new ConfigUpdater();
            updater.UpdateConfigFileHybrid(jsonPath, isJson: true, "FallbackIgnored", new[] { "DefaultConnection" }, ConfigUpdater.BuildTokenMap(state));

            var parsed = JObject.Parse(File.ReadAllText(jsonPath));
            Assert.Equal(@"D:\Suite\Logs", (string)parsed["Paths"]["Logs"]);
            Assert.Equal("Server=10.1.2.3,1433;Database=CoreDb;User ID=dbuser;Password=P@ss;", (string)parsed["ConnectionStrings"]["DefaultConnection"]);
        }

        [Fact]
        public void SetupLogger_FinalizeSuccess_RenamesWithSuccessSuffixAndCopiesToSecondaryFolder()
        {
            string secondaryLogsDir = Path.Combine(_tempDir, "DeployedLogs");
            Directory.CreateDirectory(secondaryLogsDir);

            var logger = new SetupLogger(_tempDir);
            logger.Info("Step 1 started");
            string finalPath = logger.Finalize(
                SetupOutcome.Success,
                secondaryDirectory: secondaryLogsDir,
                summaryLines: new[] { "All components installed." });

            Assert.EndsWith("_SUCCESS.log", finalPath);
            Assert.True(File.Exists(finalPath));
            Assert.True(File.Exists(logger.SecondaryLogPath));

            string content = File.ReadAllText(finalPath);
            Assert.Contains("Step 1 started", content);
            Assert.Contains("SETUP OUTCOME  : SUCCESS", content);
            Assert.Contains("All components installed.", content);
        }

        [Fact]
        public void SetupLogger_FinalizeFailed_RenamesWithFailedSuffixAndWritesException()
        {
            var logger = new SetupLogger(_tempDir);
            logger.Warn("Low disk space warning");
            var ex = new InvalidOperationException("SQL script failed at batch 2");

            string finalPath = logger.Finalize(
                SetupOutcome.Failed,
                summaryLines: new[] { "Error: SQL script failed at batch 2" },
                fatalException: ex);

            Assert.EndsWith("_FAILED.log", finalPath);
            Assert.True(File.Exists(finalPath));

            string content = File.ReadAllText(finalPath);
            Assert.Contains("Low disk space warning", content);
            Assert.Contains("SETUP OUTCOME  : FAILED", content);
            Assert.Contains("SQL script failed at batch 2", content);
            Assert.Contains("InvalidOperationException", content);
        }

        [Fact]
        public void DriveDiscoveryService_ReturnsAtLeastOneDrive()
        {
            var drives = DriveDiscoveryService.GetAvailableDrives();
            Assert.NotEmpty(drives);
            Assert.All(drives, d => Assert.False(string.IsNullOrWhiteSpace(d.RootName)));
        }

        [Fact]
        public void InstallerConfig_LoadFromJson_DoesNotDuplicateLists()
        {
            string srcConfig = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "installer.config.json");
            if (File.Exists(srcConfig))
            {
                File.Copy(srcConfig, Path.Combine(_tempDir, "installer.config.json"), overwrite: true);
            }
            else
            {
                File.WriteAllText(Path.Combine(_tempDir, "installer.config.json"), @"{
  ""WindowsServices"": [
    { ""ServiceName"": ""Svc1"", ""SubFolder"": ""Services\\Svc1"", ""PayloadName"": ""Svc1"", ""ExecutableName"": ""Svc1.exe"" },
    { ""ServiceName"": ""Svc2"", ""SubFolder"": ""Services\\Svc2"", ""PayloadName"": ""Svc2"", ""ExecutableName"": ""Svc2.exe"" }
  ],
  ""DatabaseScripts"": {
    ""FolderName"": ""Database"",
    ""Scripts"": [ ""init.sql"" ]
  }
}");
            }

            var cfg = InstallerConfig.Load(_tempDir);
            Assert.Equal(2, cfg.WindowsServices.Count);
            Assert.Single(cfg.DatabaseScripts.Scripts);
        }

        [Fact]
        public void EnsureStaticMachineKey_AddsAesAndHmacSha256KeysToWebConfig()
        {
            string webConfig = Path.Combine(_tempDir, "web.config");
            File.WriteAllText(webConfig, @"<?xml version=""1.0"" encoding=""utf-8""?>
<configuration>
  <system.web>
    <compilation targetFramework=""4.8"" />
  </system.web>
</configuration>");

            var updater = new ConfigUpdater();
            var (valKey, decKey) = updater.EnsureStaticMachineKey(webConfig);

            Assert.Equal(128, valKey.Length);
            Assert.Equal(64, decKey.Length);

            var doc = XDocument.Load(webConfig);
            var mk = doc.Root.Element("system.web")?.Element("machineKey");
            Assert.NotNull(mk);
            Assert.Equal(valKey, (string)mk.Attribute("validationKey"));
            Assert.Equal(decKey, (string)mk.Attribute("decryptionKey"));
            Assert.Equal("HMACSHA256", (string)mk.Attribute("validation"));
            Assert.Equal("AES", (string)mk.Attribute("decryption"));
        }

        [Fact]
        public void InstallState_ApplyDetectedInstallation_PreFillsExistingPathsAndDatabase()
        {
            var state = new InstallState();
            var detected = new ExistingInstallationInfo
            {
                IsInstalled = true,
                InstalledVersion = "1.0.0",
                SelectedDrive = @"E:\",
                RootFolderName = "Athar",
                AtharAdminPortalSiteName = "AtharAdminPortalWebSite",
                AtharAPISiteName = "AtharAPIWebSite",
                DbServer = "localhost",
                DbPort = 62222,
                DbName = "AtharDB",
                DbUseWindowsAuth = false
            };

            state.ApplyDetectedInstallation(detected);

            Assert.Equal(@"E:\", state.SelectedDrive);
            Assert.Equal("Athar", state.RootFolderName);
            Assert.Equal("localhost", state.DbServer);
            Assert.Equal(62222, state.DbPort);
            Assert.Equal("AtharDB", state.DbName);
            Assert.Equal(@"E:\inetpub\wwwroot\AtharAdminPortal", state.AtharAdminPortalTargetPath);
        }
    }
}
