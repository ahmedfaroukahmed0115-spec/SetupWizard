using System;
using System.Collections.Generic;
using System.IO;
using SetupWizard.Services;

namespace SetupWizard.Models
{
    public class InstallState
    {
        public string BaseDirectory { get; set; } = AppDomain.CurrentDomain.BaseDirectory;
        public InstallerConfig Config { get; set; } = new InstallerConfig();

        // Installation Mode (FreshInstall / Update / Uninstall)
        public InstallMode Mode { get; set; } = InstallMode.FreshInstall;
        public ExistingInstallationInfo ExistingInstallation { get; set; }
        public bool RemoveDataFoldersOnUninstall { get; set; } = false;

        // Selective Update Flags (all true on FreshInstall; user-selectable on Update)
        public bool UpdatePortal { get; set; } = true;
        public bool UpdateApi { get; set; } = true;
        public bool UpdateDatabase { get; set; } = true;
        public bool UpdateDotNetCore { get; set; } = true;
        public HashSet<string> SelectedServicesToUpdate { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public bool ShouldDeployPortal => Mode != InstallMode.Update || UpdatePortal;
        public bool ShouldDeployApi => Mode != InstallMode.Update || UpdateApi;
        public bool ShouldRunDatabaseUpdate => Mode != InstallMode.Update || UpdateDatabase;
        public bool ShouldUpdateDotNetCore => Mode != InstallMode.Update || UpdateDotNetCore;
        public bool ShouldDeployService(string serviceName) =>
            Mode != InstallMode.Update || SelectedServicesToUpdate.Contains(serviceName);

        // Pre-flight & Prerequisites
        public bool PreFlightPassed { get; set; }
        public bool NeedsIis { get; set; }
        public bool NeedsDotNet48 { get; set; }
        public bool NeedsUrlRewrite { get; set; }
        public bool NeedsDotNet8Hosting { get; set; }

        // Drive & Target Folders
        public string SelectedDrive { get; set; } = "C:\\";
        public string RootFolderName { get; set; } = "AtharEnterpriseSuite";
        public string AtharAdminPortalSiteName { get; set; } = "AtharAdminPortalWebSite";
        public string AtharAPISiteName { get; set; } = "AtharAPIWebSite";

        public string RootInstallPath => Path.Combine(SelectedDrive, RootFolderName);
        public string IisRootPath => Path.Combine(SelectedDrive, Config.IisRootFolderName);
        public string IisWwwRootPath => Path.Combine(IisRootPath, Config.IisWwwRootFolderName);
        public string AtharAdminPortalTargetPath => Path.Combine(IisWwwRootPath, Config.AtharAdminPortal.SubFolder);
        public string AtharAPITargetPath => Path.Combine(IisWwwRootPath, Config.AtharAPI.SubFolder);
        public string LogsFolderPath => Path.Combine(RootInstallPath, Config.LogsFolderName);
        public string UpgradeFolderPath => Path.Combine(RootInstallPath, Config.UpgradeFolderName);

        public string GetServiceTargetPath(WindowsServiceConfig svc) =>
            Path.Combine(RootInstallPath, svc.SubFolder);

        // Database Configuration
        public string DbServer { get; set; } = "localhost";
        public int DbPort { get; set; } = 1433;
        public string DbName { get; set; } = "AppDatabase";
        public bool DbUseWindowsAuth { get; set; } = false;
        public string DbUsername { get; set; } = "sa";
        public string DbPassword { get; set; } = string.Empty;
        public bool DbTrustServerCertificate { get; set; } = true;
        public bool RunDatabaseScripts { get; set; } = true;

        // Service Account (used when DbUseWindowsAuth == true for IIS App Pools & Windows Services)
        public string ServiceAccountUsername { get; set; } = string.Empty;
        public string ServiceAccountPassword { get; set; } = string.Empty;
        public bool HasCustomServiceAccount =>
            DbUseWindowsAuth && !string.IsNullOrWhiteSpace(ServiceAccountUsername);

        // IIS & HTTPS Certificate
        public bool UseAutoSelfSignedCert { get; set; } = true;
        public string SelectedCertThumbprint { get; set; } = string.Empty;
        public string SelectedCertStoreName { get; set; } = "My";
        public string ResolvedCertThumbprint { get; set; } = string.Empty;

        // Web Farm / Load Balancer Machine Key (.NET 4.8 Portal)
        public MachineKeyData ImportedMachineKey { get; set; }
        public MachineKeyData AppliedMachineKey { get; set; }

        // Network Endpoints & Two-Server Topology (reflected in web.config & appsettings.json)
        public string ApiFqdn { get; set; } = string.Empty;
        public string BeFqdn { get; set; } = string.Empty;
        public bool IsTwoServerDeployment { get; set; } = false;
        public string OtherServerIp { get; set; } = string.Empty;

        // Execution Output
        public bool InstallationSucceeded { get; set; }
        public SetupLogger Logger { get; set; }
        public string LogFilePath { get; set; } = string.Empty;
        public string SecondaryLogFilePath { get; set; } = string.Empty;
        public List<string> SummaryNotes { get; set; } = new List<string>();

        public void ApplyDefaultsFromConfig()
        {
            RootFolderName = Config.DefaultRootFolder;
            AtharAdminPortalSiteName = Config.AtharAdminPortal.SiteName;
            AtharAPISiteName = Config.AtharAPI.SiteName;
            DbServer = Config.DefaultDatabase.Server;
            DbPort = Config.DefaultDatabase.Port;
            DbName = Config.DefaultDatabase.DatabaseName;
            DbUseWindowsAuth = Config.DefaultDatabase.UseWindowsAuth;
            DbTrustServerCertificate = Config.DefaultDatabase.TrustServerCertificate;
        }

        public void ApplyDetectedInstallation(ExistingInstallationInfo info)
        {
            ExistingInstallation = info;
            if (info == null || !info.IsInstalled)
                return;

            if (!string.IsNullOrWhiteSpace(info.SelectedDrive))
                SelectedDrive = info.SelectedDrive;
            if (!string.IsNullOrWhiteSpace(info.RootFolderName))
                RootFolderName = info.RootFolderName;
            if (!string.IsNullOrWhiteSpace(info.AtharAdminPortalSiteName))
                AtharAdminPortalSiteName = info.AtharAdminPortalSiteName;
            if (!string.IsNullOrWhiteSpace(info.AtharAPISiteName))
                AtharAPISiteName = info.AtharAPISiteName;
            if (!string.IsNullOrWhiteSpace(info.DbServer))
                DbServer = info.DbServer;
            if (info.DbPort > 0)
                DbPort = info.DbPort;
            if (!string.IsNullOrWhiteSpace(info.DbName))
                DbName = info.DbName;
            DbUseWindowsAuth = info.DbUseWindowsAuth;
            if (!string.IsNullOrWhiteSpace(info.ApiFqdn))
                ApiFqdn = info.ApiFqdn;
            if (!string.IsNullOrWhiteSpace(info.BeFqdn))
                BeFqdn = info.BeFqdn;
            IsTwoServerDeployment = info.IsTwoServerDeployment;
            if (!string.IsNullOrWhiteSpace(info.OtherServerIp))
                OtherServerIp = info.OtherServerIp;
        }
    }

    public class CertificateOption
    {
        public string Thumbprint { get; set; }
        public string Subject { get; set; }
        public string FriendlyName { get; set; }
        public DateTime NotAfter { get; set; }
        public string StoreName { get; set; }

        public string DisplayText =>
            string.IsNullOrWhiteSpace(FriendlyName)
                ? $"{Subject} (Expires {NotAfter:yyyy-MM-dd}) [{StoreName}]"
                : $"{FriendlyName} — {Subject} (Expires {NotAfter:yyyy-MM-dd}) [{StoreName}]";

        public override string ToString() => DisplayText;
    }
}
