using System;
using System.Collections.Generic;
using System.IO;

namespace SetupWizard.Models
{
    public class InstallState
    {
        public string BaseDirectory { get; set; } = AppDomain.CurrentDomain.BaseDirectory;
        public InstallerConfig Config { get; set; } = new InstallerConfig();

        // Pre-flight & Prerequisites
        public bool PreFlightPassed { get; set; }
        public bool NeedsIis { get; set; }
        public bool NeedsDotNet48 { get; set; }
        public bool NeedsUrlRewrite { get; set; }
        public bool NeedsDotNet8Hosting { get; set; }

        // Drive & Target Folders
        public string SelectedDrive { get; set; } = "C:\\";
        public string RootFolderName { get; set; } = "EnterpriseWebSuite";
        public string Net48SiteName { get; set; } = "Net48WebSite";
        public string Net8SiteName { get; set; } = "Net8WebSite";

        public string RootInstallPath => Path.Combine(SelectedDrive, RootFolderName);
        public string Net48TargetPath => Path.Combine(RootInstallPath, Config.Net48App.SubFolder);
        public string Net8TargetPath => Path.Combine(RootInstallPath, Config.Net8App.SubFolder);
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

        // Execution Output
        public bool InstallationSucceeded { get; set; }
        public string LogFilePath { get; set; } = string.Empty;
        public List<string> SummaryNotes { get; set; } = new List<string>();

        public void ApplyDefaultsFromConfig()
        {
            RootFolderName = Config.DefaultRootFolder;
            Net48SiteName = Config.Net48App.SiteName;
            Net8SiteName = Config.Net8App.SiteName;
            DbServer = Config.DefaultDatabase.Server;
            DbPort = Config.DefaultDatabase.Port;
            DbName = Config.DefaultDatabase.DatabaseName;
            DbUseWindowsAuth = Config.DefaultDatabase.UseWindowsAuth;
            DbTrustServerCertificate = Config.DefaultDatabase.TrustServerCertificate;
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
