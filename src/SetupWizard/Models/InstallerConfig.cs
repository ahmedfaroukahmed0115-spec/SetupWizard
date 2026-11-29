using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace SetupWizard.Models
{
    public class InstallerConfig
    {
        public string ProductName { get; set; } = "Athar Enterprise Suite";
        public string ProductVersion { get; set; } = "1.0.0";
        public string DefaultRootFolder { get; set; } = "AtharEnterpriseSuite";
        public string IisRootFolderName { get; set; } = "inetpub";
        public string IisWwwRootFolderName { get; set; } = "wwwroot";
        public string LogsFolderName { get; set; } = "Logs";
        public string UpgradeFolderName { get; set; } = "UpgradeFiles";

        public WebAppConfig AtharAdminPortal { get; set; } = new WebAppConfig
        {
            DisplayName = ".NET Framework 4.8 Web Application",
            Version = "1.0.0",
            SiteName = "AtharAdminPortalWebSite",
            AppPoolName = "AtharAdminPortalPool",
            SubFolder = "AtharAdminPortal",
            PayloadName = "AtharAdminPortal",
            Port = 443,
            UseHttps = true,
            ConnectionStringNames = new List<string> { "DefaultConnection" }
        };

        public WebAppConfig AtharAPI { get; set; } = new WebAppConfig
        {
            DisplayName = ".NET Core 8 Web Application",
            Version = "1.0.0",
            SiteName = "AtharAPIWebSite",
            AppPoolName = "AtharAPIPool",
            SubFolder = "AtharAPI",
            PayloadName = "AtharAPI",
            Port = 440,
            UseHttps = true,
            ConnectionStringNames = new List<string> { "DefaultConnection" }
        };

        public List<WindowsServiceConfig> WindowsServices { get; set; } = new List<WindowsServiceConfig>
        {
            new WindowsServiceConfig
            {
                ServiceName = "AtharBEService",
                Version = "1.0.0",
                DisplayName = "Athar BE Service",
                Description = "Athar BE Windows Service.",
                SubFolder = @"Services\AtharBEService",
                PayloadName = "AtharBEService",
                ExecutableName = "AtharBEService.exe",
                StartAfterInstall = false,
                ConnectionStringNames = new List<string> { "DefaultConnection" }
            },
            new WindowsServiceConfig
            {
                ServiceName = "AtharCleanupService",
                Version = "1.0.0",
                DisplayName = "Athar Cleanup Service",
                Description = "Athar Cleanup Windows Service.",
                SubFolder = @"Services\AtharCleanupService",
                PayloadName = "AtharCleanupService",
                ExecutableName = "AtharCleanupService.exe",
                StartAfterInstall = false,
                ConnectionStringNames = new List<string> { "DefaultConnection" }
            }
        };

        public DatabaseScriptsConfig DatabaseScripts { get; set; } = new DatabaseScriptsConfig();
        public PrerequisiteFilesConfig Prerequisites { get; set; } = new PrerequisiteFilesConfig();
        public string PayloadsFolderName { get; set; } = "Payloads";
        public DefaultDatabaseConfig DefaultDatabase { get; set; } = new DefaultDatabaseConfig();
        public string SelfSignedCertFriendlyName { get; set; } = "Athar Enterprise Suite Self-Signed SSL";

        public static InstallerConfig Load(string baseDirectory)
        {
            string path = Path.Combine(baseDirectory, "installer.config.json");
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                var settings = new JsonSerializerSettings
                {
                    ObjectCreationHandling = ObjectCreationHandling.Replace
                };
                var loaded = JsonConvert.DeserializeObject<InstallerConfig>(json, settings);
                if (loaded != null)
                {
                    return loaded;
                }
            }
            return new InstallerConfig();
        }
    }

    public class WebAppConfig
    {
        public string DisplayName { get; set; }
        public string Version { get; set; } = "1.0.0";
        public string SiteName { get; set; }
        public string AppPoolName { get; set; }
        public string SubFolder { get; set; }
        public string PayloadName { get; set; }
        public int Port { get; set; }
        public bool UseHttps { get; set; } = true;
        public List<string> ConnectionStringNames { get; set; } = new List<string> { "DefaultConnection" };
    }

    public class WindowsServiceConfig
    {
        public string ServiceName { get; set; }
        public string Version { get; set; } = "1.0.0";
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string SubFolder { get; set; }
        public string PayloadName { get; set; }
        public string ExecutableName { get; set; }
        public bool StartAfterInstall { get; set; } = true;
        public List<string> ConnectionStringNames { get; set; } = new List<string> { "DefaultConnection" };
    }

    public class DatabaseScriptsConfig
    {
        public string Version { get; set; } = "1.0.0";
        public string FolderName { get; set; } = "Database";
        public string TrackMigrationsTable { get; set; } = "__SetupWizardMigrations";
        public List<string> Scripts { get; set; } = new List<string> { "init.sql" };
        public bool CreateDatabaseIfMissing { get; set; } = true;
    }

    public class PrerequisiteFilesConfig
    {
        public string FolderName { get; set; } = "Prerequisites";
        public string DotNetCoreMinVersion { get; set; } = "8.0.0";
        public string DotNet48Installer { get; set; } = "ndp48-x86-x64-allos-enu.exe";
        public string UrlRewriteInstaller { get; set; } = "rewrite_amd64_en-US.msi";
        public string DotNet8HostingBundleInstaller { get; set; } = "dotnet-hosting-8.0-win.exe";
    }

    public class DefaultDatabaseConfig
    {
        public string Server { get; set; } = "localhost";
        public int Port { get; set; } = 1433;
        public string DatabaseName { get; set; } = "AppDatabase";
        public bool UseWindowsAuth { get; set; } = false;
        public bool TrustServerCertificate { get; set; } = true;
    }
}
