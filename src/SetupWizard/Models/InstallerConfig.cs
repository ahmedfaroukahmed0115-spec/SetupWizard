using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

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

        /// <summary>Publisher shown in Programs and Features.</summary>
        public string Publisher { get; set; } = "sirar by stc";

        /// <summary>
        /// The IIS web applications to install, any number. When empty, the legacy pair
        /// <see cref="AtharAdminPortal"/> (.NET Framework 4.8) + <see cref="AtharAPI"/> (ASP.NET Core) is used,
        /// so existing installer.config.json files keep working unchanged.
        /// </summary>
        public List<WebAppConfig> WebApps { get; set; }

        /// <summary>Optional DLP server settings step (data protection certificate, agent endpoint, first admin).</summary>
        public DlpServerConfig Dlp { get; set; }

        [JsonIgnore]
        public IReadOnlyList<WebAppConfig> Apps
        {
            get
            {
                if (WebApps != null && WebApps.Count > 0)
                {
                    foreach (var app in WebApps)
                    {
                        if (string.IsNullOrWhiteSpace(app.Key)) app.Key = app.PayloadName ?? app.SiteName;
                    }
                    return WebApps;
                }

                AtharAdminPortal.Key = string.IsNullOrWhiteSpace(AtharAdminPortal.Key) ? "AtharAdminPortal" : AtharAdminPortal.Key;
                AtharAdminPortal.Runtime = WebAppRuntime.Net48;
                AtharAdminPortal.UseMachineKey = true;
                if (AtharAdminPortal.VirtualDirectories == null || AtharAdminPortal.VirtualDirectories.Count == 0)
                    AtharAdminPortal.VirtualDirectories = new List<VirtualDirectoryConfig> { new VirtualDirectoryConfig { Name = "ffimages", Target = VirtualDirectoryConfig.LogsFolder } };
                AtharAPI.Key = string.IsNullOrWhiteSpace(AtharAPI.Key) ? "AtharAPI" : AtharAPI.Key;
                AtharAPI.Runtime = WebAppRuntime.AspNetCore;
                return new[] { AtharAdminPortal, AtharAPI };
            }
        }

        public WebAppConfig FindApp(string key) =>
            Apps.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));

        [JsonIgnore]
        public bool NeedsDotNet48 => Prerequisites.RequireDotNet48 ?? Apps.Any(a => a.Runtime == WebAppRuntime.Net48);

        [JsonIgnore]
        public bool NeedsAspNetCoreHosting => Apps.Any(a => a.Runtime == WebAppRuntime.AspNetCore) || Prerequisites.RequireAspNetCoreHosting;

        [JsonIgnore]
        public bool NeedsWebSockets => Apps.Any(a => a.EnableWebSockets);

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

    [JsonConverter(typeof(StringEnumConverter))]
    public enum WebAppRuntime
    {
        /// <summary>App pool CLR v4.0 (.NET Framework 4.8), configured through web.config.</summary>
        Net48,

        /// <summary>App pool "No Managed Code" + ASP.NET Core Module, configured through appsettings.json.</summary>
        AspNetCore
    }

    public class VirtualDirectoryConfig
    {
        public const string LogsFolder = "Logs";
        public const string UpgradeFolder = "Upgrade";

        public string Name { get; set; }

        /// <summary>"Logs", "Upgrade" or an absolute path.</summary>
        public string Target { get; set; } = LogsFolder;
    }

    public class WebAppConfig
    {
        /// <summary>Stable id: registry receipt names ({Key}SiteName, {Key}Path), component versions, tokens TO_BE_REPLACED_{Key}_PORT.</summary>
        public string Key { get; set; }

        public WebAppRuntime Runtime { get; set; } = WebAppRuntime.AspNetCore;

        /// <summary>IIS asks browsers/agents for a TLS client certificate (sslFlags Ssl,SslNegotiateCert) - for mTLS APIs.</summary>
        public bool RequireClientCertificate { get; set; }

        /// <summary>Needs the IIS WebSocket Protocol feature (SignalR).</summary>
        public bool EnableWebSockets { get; set; }

        /// <summary>Writes a static machineKey into web.config (web farms). .NET Framework apps only.</summary>
        public bool UseMachineKey { get; set; }

        public List<VirtualDirectoryConfig> VirtualDirectories { get; set; } = new List<VirtualDirectoryConfig>();

        [JsonIgnore]
        public string ConfigFileName => Runtime == WebAppRuntime.Net48 ? "web.config" : "appsettings.json";

        [JsonIgnore]
        public string RuntimeLabel => Runtime == WebAppRuntime.Net48 ? ".NET Framework 4.8" : "ASP.NET Core";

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

        /// <summary>ASP.NET Core Hosting Bundle installer file. Falls back to <see cref="DotNet8HostingBundleInstaller"/> (older configs).</summary>
        public string AspNetCoreHostingBundleInstaller { get; set; }

        /// <summary>null = only when an app targets .NET Framework 4.8.</summary>
        public bool? RequireDotNet48 { get; set; }

        /// <summary>Install the Hosting Bundle even if no web app is ASP.NET Core (e.g. .NET Windows services only).</summary>
        public bool RequireAspNetCoreHosting { get; set; }

        public bool RequireUrlRewrite { get; set; } = true;

        [JsonIgnore]
        public string HostingBundleInstaller =>
            string.IsNullOrWhiteSpace(AspNetCoreHostingBundleInstaller) ? DotNet8HostingBundleInstaller : AspNetCoreHostingBundleInstaller;
    }

    public class DlpServerConfig
    {
        /// <summary>Web app keys (see <see cref="WebAppConfig.Key"/>).</summary>
        public string AdminWebAppKey { get; set; } = "DlpAdmin";
        public string AgentWebAppKey { get; set; } = "DlpAgent";

        /// <summary>Windows services that share the data protection key ring (the event Worker).</summary>
        public List<string> ServiceNames { get; set; } = new List<string> { "DlpWorker" };

        /// <summary>Executable in the Admin API folder that applies migrations and creates the first tenant/admin, then exits.</summary>
        public string BootstrapExecutable { get; set; } = "Dlp.Api.Admin.exe";

        public string DataProtectionCertSubject { get; set; } = "CN=DLP Data Protection";
        public int DataProtectionCertYears { get; set; } = 20;

        /// <summary>Folder for agent log uploads, shared by the Admin, Agent and Worker. Empty = {install root}\LogUploads. Use a UNC share with several nodes.</summary>
        public string LogUploadPath { get; set; } = string.Empty;

        public int LogUploadMaxMegabytes { get; set; } = 50;

        /// <summary>Load balancer / ARR addresses (IP or CIDR) that forward the client certificate. Empty = devices connect to IIS directly.</summary>
        public List<string> TrustedProxies { get; set; } = new List<string>();

        /// <summary>"DataProtection" (default) or "Cng": tenant keys in an HSM vendor's key storage provider.</summary>
        public string TenantKeyStore { get; set; } = "DataProtection";

        /// <summary>CNG key storage provider name when <see cref="TenantKeyStore"/> is "Cng".</summary>
        public string CngProvider { get; set; } = string.Empty;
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
