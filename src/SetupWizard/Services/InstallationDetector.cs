using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Xml.Linq;
using Microsoft.Win32;
using Newtonsoft.Json;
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
        public string ApiFqdn { get; set; } = string.Empty;
        public string BeFqdn { get; set; } = string.Empty;
        public bool IsTwoServerDeployment { get; set; }
        public string OtherServerIp { get; set; } = string.Empty;
        public Dictionary<string, string> ComponentVersions { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<string> DetectedComponents { get; set; } = new List<string>();
    }

    public static class InstallationDetector
    {
        private const string RegistryRoot = @"SOFTWARE\SetupWizard";
        private const string ArpUninstallRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

        public static string GetRegistrySubKeyPath(string productName)
        {
            string safeName = string.IsNullOrWhiteSpace(productName) ? "AtharEnterpriseSuite" : productName.Trim();
            return $@"{RegistryRoot}\{safeName}";
        }

        public static string GetArpSubKeyPath(string productName)
        {
            string safeName = string.IsNullOrWhiteSpace(productName) ? "AtharEnterpriseSuite" : productName.Trim();
            return $@"{ArpUninstallRoot}\{safeName}";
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
                        info.ApiFqdn = key.GetValue("ApiFqdn") as string ?? string.Empty;
                        info.BeFqdn = key.GetValue("BeFqdn") as string ?? string.Empty;
                        if (bool.TryParse(key.GetValue("IsTwoServerDeployment")?.ToString(), out bool twoSrv))
                        {
                            info.IsTwoServerDeployment = twoSrv;
                        }
                        info.OtherServerIp = key.GetValue("OtherServerIp") as string ?? string.Empty;

                        info.DetectedComponents.Add($"Installation Receipt (v{(string.IsNullOrWhiteSpace(info.InstalledVersion) ? "unknown" : info.InstalledVersion)})");

                        using (var compKey = key.OpenSubKey("ComponentVersions", writable: false))
                        {
                            if (compKey != null)
                            {
                                foreach (string valueName in compKey.GetValueNames())
                                {
                                    string ver = compKey.GetValue(valueName) as string;
                                    if (!string.IsNullOrWhiteSpace(ver))
                                    {
                                        info.ComponentVersions[valueName] = ver;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // Non-fatal if registry is inaccessible
            }

            // Also merge component versions from installed_manifest.json if present
            try
            {
                if (!string.IsNullOrWhiteSpace(info.SelectedDrive) && !string.IsNullOrWhiteSpace(info.RootFolderName))
                {
                    string manifestPath = Path.Combine(info.SelectedDrive, info.RootFolderName, "installed_manifest.json");
                    if (File.Exists(manifestPath))
                    {
                        var manifest = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(manifestPath));
                        if (manifest != null)
                        {
                            foreach (var kvp in manifest)
                            {
                                if (!info.ComponentVersions.ContainsKey(kvp.Key) && !string.IsNullOrWhiteSpace(kvp.Value))
                                {
                                    info.ComponentVersions[kvp.Key] = kvp.Value;
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore manifest read errors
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

            // Merge previously installed component versions with newly updated component versions
            var versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (state.ExistingInstallation?.ComponentVersions != null)
            {
                foreach (var kvp in state.ExistingInstallation.ComponentVersions)
                {
                    versions[kvp.Key] = kvp.Value;
                }
            }

            if (state.ShouldDeployPortal)
                versions["AtharAdminPortal"] = state.Config.AtharAdminPortal.Version ?? state.Config.ProductVersion;
            if (state.ShouldDeployApi)
                versions["AtharAPI"] = state.Config.AtharAPI.Version ?? state.Config.ProductVersion;
            if (state.ShouldRunDatabaseUpdate)
                versions["Database"] = state.Config.DatabaseScripts.Version ?? state.Config.ProductVersion;

            foreach (var svc in state.Config.WindowsServices)
            {
                if (state.ShouldDeployService(svc.ServiceName))
                {
                    versions[svc.ServiceName] = svc.Version ?? state.Config.ProductVersion;
                }
            }

            if (PrerequisiteManager.IsDotNetCoreHostingBundleInstalled(
                state.Config.Prerequisites.DotNetCoreMinVersion ?? "8.0.0",
                out string installedCoreVer,
                out _))
            {
                versions["DotNetCoreHosting"] = installedCoreVer ?? state.Config.Prerequisites.DotNetCoreMinVersion;
            }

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
                key.SetValue("ApiFqdn", state.ApiFqdn ?? string.Empty);
                key.SetValue("BeFqdn", state.BeFqdn ?? string.Empty);
                key.SetValue("IsTwoServerDeployment", state.IsTwoServerDeployment.ToString());
                key.SetValue("OtherServerIp", state.IsTwoServerDeployment ? (state.OtherServerIp ?? string.Empty) : string.Empty);

                using (var compKey = key.CreateSubKey("ComponentVersions"))
                {
                    if (compKey != null)
                    {
                        foreach (var kvp in versions)
                        {
                            compKey.SetValue(kvp.Key, kvp.Value ?? "1.0.0");
                        }
                    }
                }
            }

            // Also write human-readable installed_manifest.json in RootInstallPath
            string iconFilePath = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(state.RootInstallPath))
                {
                    Directory.CreateDirectory(state.RootInstallPath);
                    string manifestPath = Path.Combine(state.RootInstallPath, "installed_manifest.json");
                    File.WriteAllText(manifestPath, JsonConvert.SerializeObject(versions, Formatting.Indented));

                    // Save app icon into RootInstallPath so Control Panel -> Programs and Features displays the Sirar icon
                    iconFilePath = Path.Combine(state.RootInstallPath, "sirarLogo.ico");
                    using (var iconStream = typeof(InstallationDetector).Assembly.GetManifestResourceStream("SetupWizard.Assets.sirarLogo.ico"))
                    {
                        if (iconStream != null)
                        {
                            using (var fs = File.Create(iconFilePath))
                            {
                                iconStream.CopyTo(fs);
                            }
                        }
                    }
                }
            }
            catch
            {
                // Non-fatal
            }

            // Register in Windows Control Panel -> Programs and Features (64-bit Uninstall registry)
            if (string.IsNullOrWhiteSpace(registryOverridePath))
            {
                RegisterInControlPanel(state, iconFilePath, log);
            }

            log?.Invoke($"Saved installation receipt & component versions to HKLM\\{subKeyPath}.");
        }

        private static void RegisterInControlPanel(InstallState state, string iconFilePath, Action<string> log)
        {
            try
            {
                string arpPath = GetArpSubKeyPath(state.Config.ProductName);
                string exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName
                    ?? Path.Combine(state.BaseDirectory, "SetupWizard.exe");

                int estimatedKb = ComputeEstimatedSizeKb(
                    state.AtharAdminPortalTargetPath,
                    state.AtharAPITargetPath,
                    state.RootInstallPath);

                using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var arpKey = baseKey.CreateSubKey(arpPath))
                {
                    if (arpKey == null) return;

                    arpKey.SetValue("DisplayName", state.Config.ProductName ?? "Athar Enterprise Suite");
                    arpKey.SetValue("DisplayVersion", state.Config.ProductVersion ?? "1.0.0");
                    arpKey.SetValue("Publisher", "sirar by stc");
                    arpKey.SetValue("InstallLocation", state.RootInstallPath ?? string.Empty);
                    arpKey.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                    arpKey.SetValue("DisplayIcon", !string.IsNullOrWhiteSpace(iconFilePath) && File.Exists(iconFilePath) ? iconFilePath : exePath);
                    arpKey.SetValue("UninstallString", $"\"{exePath}\" --uninstall");
                    arpKey.SetValue("ModifyPath", $"\"{exePath}\"");
                    arpKey.SetValue("EstimatedSize", Math.Max(1024, estimatedKb), RegistryValueKind.DWord);
                    arpKey.SetValue("NoModify", 0, RegistryValueKind.DWord);
                    arpKey.SetValue("NoRepair", 0, RegistryValueKind.DWord);
                }

                log?.Invoke($"Registered '{state.Config.ProductName}' in Windows Control Panel -> Programs and Features.");
            }
            catch (Exception ex)
            {
                log?.Invoke($"[WARN] Could not register in Control Panel Programs and Features: {ex.Message}");
            }
        }

        private static int ComputeEstimatedSizeKb(params string[] dirs)
        {
            long totalBytes = 0;
            foreach (string dir in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
                try
                {
                    foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        try { totalBytes += new FileInfo(file).Length; } catch { }
                    }
                }
                catch { }
            }
            return (int)Math.Min(int.MaxValue, totalBytes / 1024);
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

            if (string.IsNullOrWhiteSpace(registryOverridePath))
            {
                try
                {
                    string arpPath = GetArpSubKeyPath(productName);
                    using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    {
                        baseKey.DeleteSubKeyTree(arpPath, throwOnMissingSubKey: false);
                    }
                    log?.Invoke($"Removed '{productName}' from Windows Control Panel -> Programs and Features.");
                }
                catch (Exception ex)
                {
                    log?.Invoke($"[WARN] Could not remove Control Panel entry: {ex.Message}");
                }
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
