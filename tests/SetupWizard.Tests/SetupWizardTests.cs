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
            Assert.Equal(@"D:\inetpub\wwwroot\AtharAdminPortal", state.GetWebAppTargetPath(state.Config.FindApp("AtharAdminPortal")));
            Assert.Equal(@"D:\inetpub\wwwroot\AtharAPI", state.GetWebAppTargetPath(state.Config.FindApp("AtharAPI")));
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
                DbServer = "localhost",
                DbPort = 62222,
                DbName = "AtharDB",
                DbUseWindowsAuth = false
            };

            detected.SiteNames["AtharAdminPortal"] = "PortalRenamed";
            state.ApplyDetectedInstallation(detected);

            Assert.Equal("PortalRenamed", state.GetSiteName(state.Config.FindApp("AtharAdminPortal")));
            Assert.Equal("AtharAPIWebSite", state.GetSiteName(state.Config.FindApp("AtharAPI")));
            Assert.Equal(@"E:\", state.SelectedDrive);
            Assert.Equal("Athar", state.RootFolderName);
            Assert.Equal("localhost", state.DbServer);
            Assert.Equal(62222, state.DbPort);
            Assert.Equal("AtharDB", state.DbName);
            Assert.Equal(@"E:\inetpub\wwwroot\AtharAdminPortal", state.GetWebAppTargetPath(state.Config.FindApp("AtharAdminPortal")));
        }

        [Fact]
        public void VersionComparer_ComparesSemanticVersionsAndUpgradesCorrectly()
        {
            Assert.True(VersionComparer.IsUpgradeAvailable("1.0.0", "1.0.1"));
            Assert.True(VersionComparer.IsUpgradeAvailable("1.0.9", "1.1.0"));
            Assert.True(VersionComparer.IsUpgradeAvailable("8.0.8", "8.0.34"));
            Assert.True(VersionComparer.IsUpgradeAvailable("8.0.34", "9.0.0"));
            Assert.False(VersionComparer.IsUpgradeAvailable("1.2.0", "1.2.0"));
            Assert.False(VersionComparer.IsUpgradeAvailable("2.0.0", "1.9.9"));

            Assert.True(VersionComparer.IsVersionSatisfied("8.0.34", "8.0.0"));
            Assert.False(VersionComparer.IsVersionSatisfied("8.0.34", "9.0.0"));
        }

        [Fact]
        public async Task DeploymentService_BackupDirectoryAsync_CreatesTimestampedSnapshotInUpgradeFiles()
        {
            string srcApp = Path.Combine(_tempDir, "ExistingApp");
            string upgradeFiles = Path.Combine(_tempDir, "UpgradeFiles");
            Directory.CreateDirectory(srcApp);
            File.WriteAllText(Path.Combine(srcApp, "app.dll"), "old-binary");

            var svc = new DeploymentService();
            string backupPath = await svc.BackupDirectoryAsync(srcApp, upgradeFiles, "AtharAPI", "1.0.0", _ => { });

            Assert.NotNull(backupPath);
            Assert.Contains("Backups", backupPath);
            Assert.Contains("AtharAPI_v1.0.0_", backupPath);
            Assert.True(File.Exists(Path.Combine(backupPath, "app.dll")));
        }

        [Fact]
        public void ConfigUpdater_EnsureStaticMachineKey_PreservesExistingKeyOnUpdate()
        {
            string webConfig = Path.Combine(_tempDir, "web.config");
            File.WriteAllText(webConfig, @"<?xml version=""1.0"" encoding=""utf-8""?>
<configuration>
  <system.web>
    <machineKey validationKey=""EXISTINGVALKEY123"" decryptionKey=""EXISTINGDECKEY456"" validation=""HMACSHA256"" decryption=""AES"" />
  </system.web>
</configuration>");

            var updater = new ConfigUpdater();
            var (valKey, decKey) = updater.EnsureStaticMachineKey(webConfig, preserveExisting: true);

            Assert.Equal("EXISTINGVALKEY123", valKey);
            Assert.Equal("EXISTINGDECKEY456", decKey);
        }

        [Fact]
        public void InstallState_SelectiveUpdateFlags_RespectIndividualComponentChoices()
        {
            var state = new InstallState
            {
                Mode = InstallMode.Update,
                UpdateDatabase = false,
                UpdateDotNetCore = false
            };
            state.SelectedWebAppsToUpdate.Add("AtharAPI");
            state.SelectedServicesToUpdate.Add("AtharBEService");

            Assert.False(state.ShouldDeployWebApp(state.Config.FindApp("AtharAdminPortal")));
            Assert.True(state.ShouldDeployWebApp(state.Config.FindApp("AtharAPI")));
            Assert.True(state.AnyWebAppToDeploy);
            Assert.False(state.ShouldRunDatabaseUpdate);
            Assert.True(state.ShouldDeployService("AtharBEService"));
            Assert.False(state.ShouldDeployService("AtharCleanupService"));
        }

        [Fact]
        public void SfxPackAndExtract_RoundTripsNestedFoldersFromAppendedExe()
        {
            string dummyStub = Path.Combine(_tempDir, "stub.exe");
            File.WriteAllBytes(dummyStub, new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00 });

            string srcBundle = Path.Combine(_tempDir, "Bundle");
            Directory.CreateDirectory(Path.Combine(srcBundle, "Payloads", "AtharAPI"));
            File.WriteAllText(Path.Combine(srcBundle, "installer.config.json"), "{\"ProductVersion\":\"1.2.3\"}");
            File.WriteAllText(Path.Combine(srcBundle, "Payloads", "AtharAPI", "appsettings.json"), "{\"Ok\":true}");

            string zipPath = Path.Combine(_tempDir, "bundle.zip");
            ZipFile.CreateFromDirectory(srcBundle, zipPath);

            string sfxExe = Path.Combine(_tempDir, "SingleInstaller.exe");
            SetupBootstrapper.SfxArchiveReader.Pack(dummyStub, zipPath, sfxExe);

            Assert.True(SetupBootstrapper.SfxArchiveReader.TryReadPayloadBounds(sfxExe, out long offset, out long length));
            Assert.Equal(8, offset);
            Assert.True(length > 0);

            string extractedDir = Path.Combine(_tempDir, "Extracted");
            SetupBootstrapper.SfxArchiveReader.ExtractPayload(sfxExe, extractedDir);

            Assert.True(File.Exists(Path.Combine(extractedDir, "installer.config.json")));
            Assert.True(File.Exists(Path.Combine(extractedDir, "Payloads", "AtharAPI", "appsettings.json")));
        }

        [Fact]
        public void SetupLogger_RespectsExplicitOverrideLogDirectory()
        {
            string explicitLogDir = Path.Combine(_tempDir, "ExternalExeDir", "SetupLogs");
            var logger = new SetupLogger(preferredBaseDirectory: _tempDir, overrideLogDirectory: explicitLogDir);
            logger.Info("Launched from single-file SFX");
            string finalPath = logger.Finalize(SetupOutcome.Success);

            Assert.StartsWith(explicitLogDir, finalPath, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(finalPath));
        }

        [Fact]
        public void MachineKey_ExportImportJsonAndWebConfig_AppliesSharedKeyAcrossLoadBalancedNodes()
        {
            var generated = ConfigUpdater.GenerateStaticMachineKey();
            string jsonExport = Path.Combine(_tempDir, "shared_key.json");
            ConfigUpdater.ExportMachineKeyToFile(jsonExport, generated);

            var importedFromJson = ConfigUpdater.ImportMachineKeyFromFile(jsonExport);
            Assert.Equal(generated.ValidationKey, importedFromJson.ValidationKey);
            Assert.Equal(generated.DecryptionKey, importedFromJson.DecryptionKey);

            // Apply imported key to Server 2's web.config
            string server2WebConfig = Path.Combine(_tempDir, "server2_web.config");
            File.WriteAllText(server2WebConfig, @"<?xml version=""1.0"" encoding=""utf-8""?><configuration><system.web /></configuration>");

            var updater = new ConfigUpdater();
            var (valKey, decKey) = updater.EnsureStaticMachineKey(server2WebConfig, overrideKey: importedFromJson);
            Assert.Equal(generated.ValidationKey, valKey);
            Assert.Equal(generated.DecryptionKey, decKey);

            // Also verify direct import from Server 2's web.config works
            var importedFromWebConfig = ConfigUpdater.ImportMachineKeyFromFile(server2WebConfig);
            Assert.Equal(generated.ValidationKey, importedFromWebConfig.ValidationKey);
            Assert.Equal(generated.DecryptionKey, importedFromWebConfig.DecryptionKey);
        }

        [Fact]
        public async Task RollbackManager_ExecutesInReverseOrderAndContinuesAfterWarning()
        {
            var executionOrder = new System.Collections.Generic.List<string>();
            var rollback = new RollbackManager();

            rollback.Register("Undo Step 1", _ => { executionOrder.Add("1"); return Task.CompletedTask; });
            rollback.Register("Undo Step 2 (throws)", _ => { executionOrder.Add("2"); throw new IOException("locked file"); });
            rollback.Register("Undo Step 3", _ => { executionOrder.Add("3"); return Task.CompletedTask; });

            var summary = await rollback.ExecuteRollbackAsync(_ => { });

            Assert.Equal(new[] { "3", "2", "1" }, executionOrder);
            Assert.Equal(3, summary.TotalActions);
            Assert.Equal(2, summary.Succeeded);
            Assert.Equal(1, summary.Failed);
            Assert.Equal(0, rollback.PendingCount);
        }

        [Fact]
        public async Task DeploymentService_RestoreBackupAsync_RestoresPreviousFilesOnRollback()
        {
            string targetApp = Path.Combine(_tempDir, "LiveApp");
            string upgradeFiles = Path.Combine(_tempDir, "UpgradeFiles");
            Directory.CreateDirectory(targetApp);
            File.WriteAllText(Path.Combine(targetApp, "version.txt"), "v1.0.0");

            var svc = new DeploymentService();
            string backupPath = await svc.BackupDirectoryAsync(targetApp, upgradeFiles, "AtharAPI", "1.0.0", _ => { });

            // Simulate failed update overwriting targetApp with broken v1.1.0 files
            File.WriteAllText(Path.Combine(targetApp, "version.txt"), "v1.1.0-broken");
            File.WriteAllText(Path.Combine(targetApp, "bad.dll"), "corrupt");

            await svc.RestoreBackupAsync(backupPath, targetApp, _ => { });

            Assert.Equal("v1.0.0", File.ReadAllText(Path.Combine(targetApp, "version.txt")));
            Assert.False(File.Exists(Path.Combine(targetApp, "bad.dll")));
        }

        [Fact]
        public void ConnectivityChecker_ValidatesFqdnAndIpAddressStrictly()
        {
            Assert.True(ConnectivityChecker.IsValidFqdn("api.company.local"));
            Assert.True(ConnectivityChecker.IsValidFqdn("be-01.prod.example.com"));
            Assert.False(ConnectivityChecker.IsValidFqdn("localhost"));
            Assert.False(ConnectivityChecker.IsValidFqdn("https://api.company.local"));
            Assert.False(ConnectivityChecker.IsValidFqdn("10.0.1.22"));
            Assert.False(ConnectivityChecker.IsValidFqdn("-bad.company.local"));

            Assert.True(ConnectivityChecker.IsValidIpAddress("10.0.1.22"));
            Assert.True(ConnectivityChecker.IsValidIpAddress("192.168.100.5"));
            Assert.False(ConnectivityChecker.IsValidIpAddress("10.1"));
            Assert.False(ConnectivityChecker.IsValidIpAddress("999.1.1.1"));
            Assert.False(ConnectivityChecker.IsValidIpAddress("not-an-ip"));
        }

        [Fact]
        public void ConfigUpdater_ApplyTopologySettings_UpdatesWebConfigAndAppSettings()
        {
            var state = new InstallState
            {
                ApiFqdn = "api.athar.local",
                BeFqdn = "be.athar.local",
                IsTwoServerDeployment = true,
                OtherServerIp = "10.20.30.40"
            };

            string webConfig = Path.Combine(_tempDir, "web.config");
            File.WriteAllText(webConfig, @"<?xml version=""1.0"" encoding=""utf-8""?><configuration><appSettings /></configuration>");

            string appSettings = Path.Combine(_tempDir, "appsettings.json");
            File.WriteAllText(appSettings, @"{ ""AllowedHosts"": ""*"" }");

            var updater = new ConfigUpdater();
            updater.ApplyTopologySettings(webConfig, isJson: false, state);
            updater.ApplyTopologySettings(appSettings, isJson: true, state);

            var xmlDoc = XDocument.Load(webConfig);
            var appSettingsEl = xmlDoc.Root.Element("appSettings").Elements("add").ToDictionary(
                e => (string)e.Attribute("key"),
                e => (string)e.Attribute("value"));
            Assert.Equal("api.athar.local", appSettingsEl["ApiFqdn"]);
            Assert.Equal("be.athar.local", appSettingsEl["BeFqdn"]);
            Assert.Equal("10.20.30.40", appSettingsEl["OtherServerIp"]);

            var json = JObject.Parse(File.ReadAllText(appSettings));
            Assert.Equal("api.athar.local", (string)json["Endpoints"]["ApiFqdn"]);
            Assert.Equal("be.athar.local", (string)json["Endpoints"]["BeFqdn"]);
            Assert.True((bool)json["Endpoints"]["TwoServerDeployment"]);
            Assert.Equal("10.20.30.40", (string)json["Endpoints"]["OtherServerIp"]);
        }

        [Fact]
        public void HostsFileManager_UpsertUpdateRestoreAndRemove_WorksCleanly()
        {
            string fakeHosts = Path.Combine(_tempDir, "hosts");
            File.WriteAllText(fakeHosts, "# Sample hosts\r\n127.0.0.1\tlocalhost\r\n");

            // 1. Insert new entry
            string original = HostsFileManager.UpsertHostEntry("10.20.30.40", "athar.company.local", hostsFilePath: fakeHosts);
            string afterInsert = File.ReadAllText(fakeHosts);
            Assert.Contains("10.20.30.40\tathar.company.local", afterInsert);
            Assert.Contains("127.0.0.1\tlocalhost", afterInsert);

            // 2. Update existing entry in place (no duplicate)
            HostsFileManager.UpsertHostEntry("10.20.30.55", "athar.company.local", hostsFilePath: fakeHosts);
            string afterUpdate = File.ReadAllText(fakeHosts);
            Assert.DoesNotContain("10.20.30.40", afterUpdate);
            Assert.Contains("10.20.30.55\tathar.company.local", afterUpdate);

            // 3. Remove managed entry (uninstall)
            bool removed = HostsFileManager.RemoveManagedEntry("athar.company.local", hostsFilePath: fakeHosts);
            Assert.True(removed);
            Assert.DoesNotContain("athar.company.local", File.ReadAllText(fakeHosts));
            Assert.Contains("127.0.0.1\tlocalhost", File.ReadAllText(fakeHosts));

            // 4. Restore original content (rollback)
            HostsFileManager.UpsertHostEntry("10.20.30.99", "athar.company.local", hostsFilePath: fakeHosts);
            HostsFileManager.RestoreContent(original, hostsFilePath: fakeHosts);
            Assert.Equal(original, File.ReadAllText(fakeHosts));
        }
    
        [Fact]
        public void InstallerConfig_LegacyConfig_MapsToTwoWebApps()
        {
            var cfg = InstallerConfig.Load(_tempDir);
            var apps = cfg.Apps;

            Assert.Equal(new[] { "AtharAdminPortal", "AtharAPI" }, apps.Select(a => a.Key).ToArray());
            Assert.Equal(WebAppRuntime.Net48, apps[0].Runtime);
            Assert.True(apps[0].UseMachineKey);
            Assert.Equal("ffimages", Assert.Single(apps[0].VirtualDirectories).Name);
            Assert.Equal(WebAppRuntime.AspNetCore, apps[1].Runtime);
            Assert.True(cfg.NeedsDotNet48);
            Assert.True(cfg.NeedsAspNetCoreHosting);
            Assert.False(cfg.NeedsWebSockets);
        }

        [Fact]
        public void InstallerConfig_WebAppsList_ReplacesLegacyPair()
        {
            File.WriteAllText(Path.Combine(_tempDir, "installer.config.json"), @"{
  ""ProductName"": ""DLP Server"",
  ""Prerequisites"": { ""AspNetCoreHostingBundleInstaller"": ""dotnet-hosting-10.0-win.exe"" },
  ""WebApps"": [
    { ""Key"": ""DlpAdmin"", ""Runtime"": ""AspNetCore"", ""SiteName"": ""DlpAdmin"", ""AppPoolName"": ""DlpAdminPool"", ""Port"": 443, ""PayloadName"": ""Dlp.Api.Admin"", ""SubFolder"": ""DlpAdmin"", ""EnableWebSockets"": true },
    { ""Key"": ""DlpAgent"", ""Runtime"": ""AspNetCore"", ""SiteName"": ""DlpAgent"", ""AppPoolName"": ""DlpAgentPool"", ""Port"": 8443, ""PayloadName"": ""Dlp.Api.Agent"", ""SubFolder"": ""DlpAgent"", ""RequireClientCertificate"": true, ""EnableWebSockets"": true }
  ],
  ""Dlp"": {}
}");
            var cfg = InstallerConfig.Load(_tempDir);

            Assert.Equal(2, cfg.Apps.Count);
            Assert.True(cfg.FindApp("dlpagent").RequireClientCertificate);
            Assert.False(cfg.NeedsDotNet48);
            Assert.True(cfg.NeedsAspNetCoreHosting);
            Assert.True(cfg.NeedsWebSockets);
            Assert.Equal("dotnet-hosting-10.0-win.exe", cfg.Prerequisites.HostingBundleInstaller);
            Assert.NotNull(cfg.Dlp);
            Assert.Equal("DlpAgent", cfg.Dlp.AgentWebAppKey);
        }

        [Fact]
        public void ConfigUpdater_TokenMap_HasPortTokenPerWebApp()
        {
            var state = new InstallState { ApiFqdn = "dlp.corp.local", BeFqdn = "dlp.corp.local" };
            state.Config.WebApps = new System.Collections.Generic.List<WebAppConfig>
            {
                new WebAppConfig { Key = "DlpAdmin", Runtime = WebAppRuntime.AspNetCore, Port = 443 },
                new WebAppConfig { Key = "DlpAgent", Runtime = WebAppRuntime.AspNetCore, Port = 8443 }
            };

            var tokens = ConfigUpdater.BuildTokenMap(state);

            Assert.Equal("443", tokens["TO_BE_REPLACED_DlpAdmin_PORT"]);
            Assert.Equal("8443", tokens["TO_BE_REPLACED_DlpAgent_PORT"]);
            Assert.Equal("https://dlp.corp.local:443", tokens["TO_BE_REPLACED_API_URL"]);
        }

        [Fact]
        public void ConfigUpdater_ReplaceTokens_LongestTokenWins()
        {
            var tokens = new System.Collections.Generic.Dictionary<string, string>
            {
                ["TO_BE_REPLACED_X"] = "short",
                ["TO_BE_REPLACED_X_PORT"] = "8443"
            };

            string result = ConfigUpdater.ReplaceTokensInText("p=TO_BE_REPLACED_X_PORT;x=TO_BE_REPLACED_X", tokens, out _);

            Assert.Equal("p=8443;x=short", result);
        }

        [Fact]
        public void IisConfigurator_ResolvesVirtualDirectoryTargets()
        {
            var state = new InstallState { SelectedDrive = @"D:\", RootFolderName = "Suite" };

            Assert.Equal(state.LogsFolderPath, IisConfigurator.ResolveVirtualDirectoryPath(state, new VirtualDirectoryConfig { Name = "logs", Target = "Logs" }));
            Assert.Equal(state.UpgradeFolderPath, IisConfigurator.ResolveVirtualDirectoryPath(state, new VirtualDirectoryConfig { Name = "up", Target = "upgrade" }));
            Assert.Equal(@"E:\Files", IisConfigurator.ResolveVirtualDirectoryPath(state, new VirtualDirectoryConfig { Name = "f", Target = @"E:\Files" }));
        }
}
}
