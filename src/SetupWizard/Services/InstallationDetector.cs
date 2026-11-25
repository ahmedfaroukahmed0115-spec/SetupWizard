using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Xml.Linq;
using Microsoft.Win32;
using SetupWizard.Models;

namespace SetupWizard.Services
{
    public enum InstallMode
    {
        FreshInstall,
        Update,
        Uninstall
    }

    public class ExistingInstallationInfo
    {
        public bool IsInstalled { get; set; }
        public string InstalledVersion { get; set; } = string.Empty;
        public string InstalledAt { get; set; } = string.Empty;
        public string SelectedDrive { get; set; } = string.Empty;
        public string RootFolderName { get; set; } = string.Empty;
        public string AtharAdminPortalSiteName { get; set; } = string.Empty;
        public string AtharAPISiteName { get; set; } = string.Empty;
        public string AtharAdminPortalPath { get; set; } = string.Empty;
        public string AtharAPIPath { get; set; } = string.Empty;
        public string LogsFolderPath { get; set; } = string.Empty;
        public string UpgradeFolderPath { get; set; } = string.Empty;
        public string DbServer { get; set; } = string.Empty;
        public int DbPort { get; set; }
        public string DbName { get; set; } = string.Empty;
        public bool DbUseWindowsAuth { get; set; }
        public List<string> DetectedComponents { get; set; } = new List<string>();
    }

    public static class InstallationDetector
    {
        private const string RegistryRoot = @"SOFTWARE\SetupWizard";

        public static string GetRegistrySubKeyPath(string productName)
        {
            string safeName = string.IsNullOrWhiteSpace(productName) ? "EnterpriseWebSuite" : productName.Trim();
            return $@"{RegistryRoot}\{safeName}";
        }

        /// <summary>
        /// Detects whether the suite is already installed by checking:
        /// 1. Saved registry receipt (HKLM\SOFTWARE\SetupWizard\&lt;ProductName&gt;)
        /// 2. Live IIS sites in applicationHost.config
        /// 3. Installed Windows Services matching InstallerConfig.WindowsServices
        /// </summary>
        public static ExistingInstallationInfo Detect(InstallerConfig config, string registryOverridePath = null)
        {
            var info = new ExistingInstallationInfo();
            string subKeyPath = registryOverridePath ?? GetRegistrySubKeyPath(config.ProductName);

            // 1. Check registry receipt
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(subKeyPath, writable: false))
                {
                    if (key != null)
                    {
                        info.IsInstalled = true;
                        info.InstalledVersion = key.GetValue("InstalledVersion") as string ?? string.Empty;
                        info.InstalledAt = key.GetValue("InstalledAt") as string ?? string.Empty;
                        info.SelectedDrive = key.GetValue("SelectedDrive") as string ?? string.Empty;
                        info.RootFolderName = key.GetValue("RootFolderName") as string ?? string.Empty;
                        info.AtharAdminPortalSiteName = key.GetValue("AtharAdminPortalSiteName") as string ?? config.AtharAdminPortal.SiteName;
                        info.AtharAPISiteName = key.GetValue("AtharAPISiteName") as string ?? config.AtharAPI.SiteName;
                        info.AtharAdminPortalPath = key.GetValue("AtharAdminPortalPath") as string ?? string.Empty;
                        info.AtharAPIPath = key.GetValue("AtharAPIPath") as string ?? string.Empty;
                        info.LogsFolderPath = key.GetValue("LogsFolderPath") as string ?? string.Empty;
                        info.UpgradeFolderPath = key.GetValue("UpgradeFolderPath") as string ?? string.Empty;
                        info.DbServer = key.GetValue("DbServer") as string ?? string.Empty;
                        info.DbName = key.GetValue("DbName") as string ?? string.Empty;
                        if (int.TryParse(key.GetValue("DbPort")?.ToString(), out int port))
                        {
                            info.DbPort = port;
                        }
                        if (bool.TryParse(key.GetValue("DbUseWindowsAuth")?.ToString(), out bool winAuth))
                        {
                            info.DbUseWindowsAuth = winAuth;
                        }

                        info.DetectedComponents.Add($"Installation Receipt (v{(string.IsNullOrWhiteSpace(info.InstalledVersion) ? "unknown" : info.InstalledVersion)})");
                    }
                }
            }
            catch
            {
                // Non-fatal if registry is inaccessible
            }

            // 2. Check live IIS sites via applicationHost.config (fast, no PowerShell needed)
            var iisSites = ReadIisSitesFromConfig();
            string portalSiteName = string.IsNullOrWhiteSpace(info.AtharAdminPortalSiteName)
                ? config.AtharAdminPortal.SiteName
                : info.AtharAdminPortalSiteName;
            string apiSiteName = string.IsNullOrWhiteSpace(info.AtharAPISiteName)
                ? config.AtharAPI.SiteName
                : info.AtharAPISiteName;

            if (iisSites.TryGetValue(portalSiteName, out string portalPath))
            {
                info.IsInstalled = true;
                info.AtharAdminPortalSiteName = portalSiteName;
                if (string.IsNullOrWhiteSpace(info.AtharAdminPortalPath))
                    info.AtharAdminPortalPath = portalPath;
                if (string.IsNullOrWhiteSpace(info.SelectedDrive) && !string.IsNullOrWhiteSpace(portalPath))
                    info.SelectedDrive = Path.GetPathRoot(portalPath);
                info.DetectedComponents.Add($"IIS Website: {portalSiteName} ({portalPath})");
            }

            if (iisSites.TryGetValue(apiSiteName, out string apiPath))
            {
                info.IsInstalled = true;
                info.AtharAPISiteName = apiSiteName;
                if (string.IsNullOrWhiteSpace(info.AtharAPIPath))
                    info.AtharAPIPath = apiPath;
                if (string.IsNullOrWhiteSpace(info.SelectedDrive) && !string.IsNullOrWhiteSpace(apiPath))
                    info.SelectedDrive = Path.GetPathRoot(apiPath);
                info.DetectedComponents.Add($"IIS Website: {apiSiteName} ({apiPath})");
            }

            // 3. Check installed Windows Services
            try
            {
                var installedServices = new HashSet<string>(
                    ServiceController.GetServices().Select(s => s.ServiceName),
                    StringComparer.OrdinalIgnoreCase);

                foreach (var svc in config.WindowsServices)
                {
                    if (installedServices.Contains(svc.ServiceName))
                    {
                        info.IsInstalled = true;
                        info.DetectedComponents.Add($"Windows Service: {svc.ServiceName}");
                    }
                }
            }
            catch
            {
                // Ignore service query errors
            }

            return info;
        }

        public static void SaveReceipt(InstallState state, Action<string> log = null, string registryOverridePath = null)
        {
            string subKeyPath = registryOverridePath ?? GetRegistrySubKeyPath(state.Config.ProductName);
            using (var key = Registry.LocalMachine.CreateSubKey(subKeyPath))
            {
                if (key == null)
                    return;

                key.SetValue("InstalledVersion", state.Config.ProductVersion ?? "1.0.0");
                key.SetValue("InstalledAt", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                key.SetValue("SelectedDrive", state.SelectedDrive ?? string.Empty);
                key.SetValue("RootFolderName", state.RootFolderName ?? string.Empty);
                key.SetValue("AtharAdminPortalSiteName", state.AtharAdminPortalSiteName ?? string.Empty);
                key.SetValue("AtharAPISiteName", state.AtharAPISiteName ?? string.Empty);
                key.SetValue("AtharAdminPortalPath", state.AtharAdminPortalTargetPath ?? string.Empty);
                key.SetValue("AtharAPIPath", state.AtharAPITargetPath ?? string.Empty);
                key.SetValue("LogsFolderPath", state.LogsFolderPath ?? string.Empty);
                key.SetValue("UpgradeFolderPath", state.UpgradeFolderPath ?? string.Empty);
                key.SetValue("DbServer", state.DbServer ?? string.Empty);
                key.SetValue("DbPort", state.DbPort.ToString());
                key.SetValue("DbName", state.DbName ?? string.Empty);
                key.SetValue("DbUseWindowsAuth", state.DbUseWindowsAuth.ToString());
            }

            log?.Invoke($"Saved installation receipt to HKLM\\{subKeyPath}.");
        }

        public static void RemoveReceipt(string productName, Action<string> log = null, string registryOverridePath = null)
        {
            string subKeyPath = registryOverridePath ?? GetRegistrySubKeyPath(productName);
            try
            {
                Registry.LocalMachine.DeleteSubKeyTree(subKeyPath, throwOnMissingSubKey: false);
                log?.Invoke($"Removed installation receipt HKLM\\{subKeyPath}.");
            }
            catch (Exception ex)
            {
                log?.Invoke($"[WARN] Could not remove installation receipt HKLM\\{subKeyPath}: {ex.Message}");
            }
        }

        private static Dictionary<string, string> ReadIisSitesFromConfig()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string appHostPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    @"inetsrv\config\applicationHost.config");

                if (!File.Exists(appHostPath))
                    return result;

                var doc = XDocument.Load(appHostPath);
                var sites = doc.Descendants("sites").Elements("site");
                foreach (var site in sites)
                {
                    string name = (string)site.Attribute("name");
                    if (string.IsNullOrWhiteSpace(name))
                        continue;

                    string physPath = site
                        .Elements("application")
                        .FirstOrDefault(a => (string)a.Attribute("path") == "/")
                        ?.Elements("virtualDirectory")
                        .FirstOrDefault(v => (string)v.Attribute("path") == "/")
                        ?.Attribute("physicalPath")?.Value ?? string.Empty;

                    result[name] = Environment.ExpandEnvironmentVariables(physPath);
                }
            }
            catch
            {
                // IIS not installed or config unreadable
            }
            return result;
        }
    }
}
