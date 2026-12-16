using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        public HashSet<string> SelectedWebAppsToUpdate { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public bool UpdateDatabase { get; set; } = true;
        public bool UpdateDotNetCore { get; set; } = true;
        public HashSet<string> SelectedServicesToUpdate { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public bool ShouldDeployWebApp(WebAppConfig app) =>
            Mode != InstallMode.Update || SelectedWebAppsToUpdate.Contains(app.Key);
        public bool AnyWebAppToDeploy => Config.Apps.Any(ShouldDeployWebApp);
        public bool ShouldRunDatabaseUpdate => Mode != InstallMode.Update || UpdateDatabase;
        public bool ShouldUpdateDotNetCore => Mode != InstallMode.Update || UpdateDotNetCore;
        public bool ShouldDeployService(string serviceName) =>
            Mode != InstallMode.Update || SelectedServicesToUpdate.Contains(serviceName);

        // Pre-flight & Prerequisites
        public bool PreFlightPassed { get; set; }
        public bool NeedsIis { get; set; }
        public bool NeedsDotNet48 { get; set; }
        public bool NeedsUrlRewrite { get; set; }
        public bool NeedsAspNetCoreHosting { get; set; }
        public bool NeedsWebSockets { get; set; }

        // Drive & Target Folders
        public string SelectedDrive { get; set; } = "C:\\";
        public string RootFolderName { get; set; } = "AtharEnterpriseSuite";

        /// <summary>IIS site name per web app key (editable on the IIS page; defaults from config, or from the existing installation).</summary>
        public Dictionary<string, string> SiteNames { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string GetSiteName(WebAppConfig app) =>
            SiteNames.TryGetValue(app.Key, out string name) && !string.IsNullOrWhiteSpace(name) ? name : app.SiteName;

        public string RootInstallPath => Path.Combine(SelectedDrive, RootFolderName);
        public string IisRootPath => Path.Combine(SelectedDrive, Config.IisRootFolderName);
        public string IisWwwRootPath => Path.Combine(IisRootPath, Config.IisWwwRootFolderName);
        public string GetWebAppTargetPath(WebAppConfig app) => Path.Combine(IisWwwRootPath, app.SubFolder);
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

        // DLP server (only when Config.Dlp is set)
        public DlpSettings Dlp { get; set; } = new DlpSettings();

        // Execution Output
        public bool InstallationSucceeded { get; set; }
        public SetupLogger Logger { get; set; }
        public string LogFilePath { get; set; } = string.Empty;
        public string SecondaryLogFilePath { get; set; } = string.Empty;
        public List<string> SummaryNotes { get; set; } = new List<string>();

        public void ApplyDefaultsFromConfig()
        {
            RootFolderName = Config.DefaultRootFolder;
            SiteNames.Clear();
            foreach (var app in Config.Apps)
                SiteNames[app.Key] = app.SiteName;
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
            foreach (var kvp in info.SiteNames)
            {
                if (!string.IsNullOrWhiteSpace(kvp.Value))
                    SiteNames[kvp.Key] = kvp.Value;
            }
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

    public class DlpSettings
    {
        /// <summary>"OnPrem" (one customer tenant + its admin) or "Saas" (platform operator; tenants are created in the panel).</summary>
        public string Mode { get; set; } = "OnPrem";

        public string TenantName { get; set; } = string.Empty;
        public string TenantSubdomain { get; set; } = string.Empty;
        public string AdminUserName { get; set; } = "admin";
        public string AdminEmail { get; set; } = string.Empty;

        /// <summary>Only passed to the bootstrap process environment; never written to disk.</summary>
        public string AdminPassword { get; set; } = string.Empty;

        /// <summary>Host name devices use for the Agent API; must be in the SSL certificate. Empty = this computer's FQDN.</summary>
        public string AgentHostName { get; set; } = string.Empty;

        /// <summary>Write the SSL certificate's key pin into enrollment tokens (needed when devices don't trust its CA).</summary>
        public bool PinServerCertificate { get; set; } = true;

        /// <summary>On-prem: Windows sign-in to the control panel (IIS Windows Authentication on the Admin site).</summary>
        public bool EnableWindowsSignIn { get; set; }

        /// <summary>AD group whose members become SuperAdmin (DOMAIN\Group or SID).</summary>
        public string WindowsAdminGroup { get; set; } = string.Empty;

        /// <summary>Existing data protection certificate (LocalMachine\My). Empty = create one.</summary>
        public string DataProtectionThumbprint { get; set; } = string.Empty;

        /// <summary>Password for the PFX backup of a newly created data protection certificate.</summary>
        public string DataProtectionBackupPassword { get; set; } = string.Empty;

        public bool IsSaas => string.Equals(Mode, "Saas", StringComparison.OrdinalIgnoreCase);

        /// <summary>Returns an error message, or null. On update the admin password may stay empty (migrations only).</summary>
        public string Validate(bool isUpdate)
        {
            bool createAccounts = !isUpdate || !string.IsNullOrEmpty(AdminPassword);
            if (createAccounts)
            {
                if (!IsSaas && string.IsNullOrWhiteSpace(TenantName))
                    return "Enter the organization (tenant) name.";
                if (!IsSaas && !string.IsNullOrWhiteSpace(TenantSubdomain) &&
                    !System.Text.RegularExpressions.Regex.IsMatch(TenantSubdomain.Trim(), "^[a-zA-Z0-9]([a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?$"))
                    return "The tenant code may contain letters, digits and '-' only (max 63 characters).";
                if (string.IsNullOrWhiteSpace(AdminUserName))
                    return "Enter the administrator user name.";
                if (string.IsNullOrWhiteSpace(AdminEmail) || !AdminEmail.Contains("@"))
                    return "Enter a valid administrator e-mail address.";
                if ((AdminPassword ?? string.Empty).Length < 12)
                    return "The administrator password must be at least 12 characters.";
            }

            if (EnableWindowsSignIn && IsSaas)
                return "Windows sign-in is only available on-premises.";
            if (EnableWindowsSignIn && string.IsNullOrWhiteSpace(WindowsAdminGroup))
                return "Enter the AD group whose members administer the control panel (e.g. CORP\\DLP-Admins).";

            if (!string.IsNullOrWhiteSpace(AgentHostName) && Uri.CheckHostName(AgentHostName.Trim()) == UriHostNameType.Unknown)
                return "The agent host name is not a valid DNS name or IP address.";

            if (!isUpdate && string.IsNullOrWhiteSpace(DataProtectionThumbprint) && (DataProtectionBackupPassword ?? string.Empty).Length < 12)
                return "Enter a backup password (at least 12 characters) for the new data protection certificate.";

            return null;
        }

        // Results
        public string ResolvedDataProtectionThumbprint { get; set; } = string.Empty;
        public string ServerPin { get; set; } = string.Empty;
        public string DataProtectionBackupPath { get; set; } = string.Empty;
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
