using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SetupWizard.Models;

namespace SetupWizard.Services
{
    public class PrerequisiteManager
    {
        private static readonly string[] RequiredIisFeatures =
        {
            "IIS-WebServerRole",
            "IIS-WebServer",
            "IIS-CommonHttpFeatures",
            "IIS-HttpErrors",
            "IIS-StaticContent",
            "IIS-DefaultDocument",
            "IIS-HttpRedirect",
            "IIS-ApplicationDevelopment",
            "IIS-NetFxExtensibility45",
            "IIS-ASPNET45",
            "IIS-ISAPIExtensions",
            "IIS-ISAPIFilter",
            "IIS-WebSockets",
            "IIS-Security",
            "IIS-RequestFiltering",
            "IIS-Performance",
            "IIS-HttpCompressionStatic",
            "IIS-HttpCompressionDynamic",
            "IIS-ManagementConsole"
        };

        public Task<List<CheckItem>> ScanPrerequisitesAsync(InstallState state)
        {
            return Task.Run(() =>
            {
                var items = new List<CheckItem>();

                bool iisOk = IsIisAndAspNet48Installed(out string iisDetail);
                state.NeedsIis = !iisOk;
                items.Add(new CheckItem
                {
                    Key = "IIS",
                    Category = "Web Server",
                    Name = "IIS & ASP.NET 4.8 Components",
                    Status = iisOk ? CheckStatus.Installed : CheckStatus.MissingWillInstall,
                    Details = iisDetail
                });

                if (state.Config.NeedsWebSockets)
                {
                    bool wsOk = IsIisWebSocketsInstalled(out string wsDetail);
                    state.NeedsWebSockets = !wsOk;
                    items.Add(new CheckItem
                    {
                        Key = "WebSockets",
                        Category = "Web Server",
                        Name = "IIS WebSocket Protocol",
                        Status = wsOk ? CheckStatus.Installed : CheckStatus.MissingWillInstall,
                        Details = wsDetail
                    });
                }

                bool net48Ok = !state.Config.NeedsDotNet48 || IsDotNet48Installed(out _);
                state.NeedsDotNet48 = !net48Ok;
                if (state.Config.NeedsDotNet48)
                {
                    IsDotNet48Installed(out string net48Detail);
                    items.Add(new CheckItem
                {
                    Key = "DotNet48",
                    Category = "Runtime",
                    Name = ".NET Framework 4.8",
                    Status = net48Ok ? CheckStatus.Installed : CheckStatus.MissingWillInstall,
                    Details = net48Detail
                });
                }

                bool rewriteOk = !state.Config.Prerequisites.RequireUrlRewrite || IsUrlRewriteInstalled(out _);
                state.NeedsUrlRewrite = !rewriteOk;
                if (state.Config.Prerequisites.RequireUrlRewrite)
                {
                    IsUrlRewriteInstalled(out string rewriteDetail);
                    items.Add(new CheckItem
                {
                    Key = "UrlRewrite",
                    Category = "IIS Module",
                    Name = "IIS URL Rewrite Module 2.1",
                    Status = rewriteOk ? CheckStatus.Installed : CheckStatus.MissingWillInstall,
                    Details = rewriteDetail
                });
                }

                if (!state.Config.NeedsAspNetCoreHosting)
                {
                    state.NeedsAspNetCoreHosting = false;
                    return items;
                }

                string minCoreVersion = state.Config.Prerequisites.DotNetCoreMinVersion ?? "8.0.0";
                bool hostingOk = IsDotNetCoreHostingBundleInstalled(minCoreVersion, out _, out string hostingDetail);
                state.NeedsAspNetCoreHosting = !hostingOk;
                items.Add(new CheckItem
                {
                    Key = "AspNetCoreHosting",
                    Category = "Runtime",
                    Name = $"ASP.NET Core Hosting Bundle (>= {minCoreVersion})",
                    Status = hostingOk ? CheckStatus.Installed : CheckStatus.MissingWillInstall,
                    Details = hostingDetail
                });

                return items;
            });
        }

        public static bool IsDotNet48Installed(out string details)
        {
            try
            {
                using (var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32)
                    .OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                {
                    if (key != null && key.GetValue("Release") is int release)
                    {
                        if (release >= 528040)
                        {
                            details = $".NET Framework 4.8+ detected (Release {release}).";
                            return true;
                        }
                        details = $"Older .NET Framework detected (Release {release}). 4.8 (528040+) required.";
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                details = $"Registry check error: {ex.Message}";
                return false;
            }

            details = ".NET Framework 4.8 not detected.";
            return false;
        }

        public static bool IsIisAndAspNet48Installed(out string details)
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\InetStp\Components"))
                {
                    if (key == null)
                    {
                        details = "IIS is not installed on this machine.";
                        return false;
                    }

                    bool hasW3svc = Convert.ToInt32(key.GetValue("W3SVC", 0)) == 1;
                    bool hasAspNet45 = Convert.ToInt32(key.GetValue("ASPNET45", 0)) == 1;
                    bool hasStatic = Convert.ToInt32(key.GetValue("StaticContent", 0)) == 1;
                    bool hasMgmt = Convert.ToInt32(key.GetValue("ManagementConsole", 0)) == 1;

                    if (hasW3svc && hasAspNet45 && hasStatic)
                    {
                        details = hasMgmt
                            ? "IIS and ASP.NET 4.5/4.8 components are installed."
                            : "IIS and ASP.NET 4.5/4.8 installed (Management Console missing; will enable).";
                        return hasMgmt;
                    }

                    details = $"IIS partially installed (W3SVC={hasW3svc}, ASPNET45={hasAspNet45}, StaticContent={hasStatic}). Missing features will be enabled via DISM.";
                    return false;
                }
            }
            catch (Exception ex)
            {
                details = $"IIS check error: {ex.Message}";
                return false;
            }
        }

        public static bool IsIisWebSocketsInstalled(out string details)
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\InetStp\Components"))
            {
                bool ok = key != null && Convert.ToInt32(key.GetValue("WebSockets", 0)) == 1;
                details = ok ? "Installed." : "IIS WebSocket Protocol is not enabled (needed for real-time agent connections).";
                return ok;
            }
        }

        public static bool IsUrlRewriteInstalled(out string details)
        {
            string dllPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "inetsrv",
                "rewrite.dll");

            if (File.Exists(dllPath))
            {
                details = $"Installed ({dllPath}).";
                return true;
            }

            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\IIS Extensions\URL Rewrite"))
            {
                if (key != null)
                {
                    var version = key.GetValue("Version")?.ToString() ?? "2.x";
                    details = $"Installed (Registry version {version}).";
                    return true;
                }
            }

            details = "IIS URL Rewrite Module is not installed.";
            return false;
        }

        public static bool IsDotNet8HostingBundleInstalled(out string details)
        {
            return IsDotNetCoreHostingBundleInstalled("8.0.0", out _, out details);
        }

        public static bool IsDotNetCoreHostingBundleInstalled(
            string minVersion,
            out string installedVersion,
            out string details)
        {
            installedVersion = null;
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string ancmPath = Path.Combine(programFiles, "IIS", "Asp.Net Core Module", "V2", "aspnetcorev2.dll");
            string aspNetSharedDir = Path.Combine(programFiles, "dotnet", "shared", "Microsoft.AspNetCore.App");

            bool hasAncm = File.Exists(ancmPath);
            var minParsed = VersionComparer.ParseOrDefault(minVersion);

            if (Directory.Exists(aspNetSharedDir))
            {
                var versions = Directory.GetDirectories(aspNetSharedDir)
                    .Select(Path.GetFileName)
                    .Where(v => !string.IsNullOrWhiteSpace(v))
                    .Select(v => new { Raw = v, Parsed = VersionComparer.ParseOrDefault(v) })
                    .Where(x => x.Parsed.Major == minParsed.Major || x.Parsed >= minParsed)
                    .OrderByDescending(x => x.Parsed)
                    .ToList();

                // Prefer highest version matching the target major version, otherwise highest overall >= minVersion
                var sameMajor = versions.FirstOrDefault(x => x.Parsed.Major == minParsed.Major);
                var best = sameMajor ?? versions.FirstOrDefault();
                installedVersion = best?.Raw;
            }

            bool versionOk = installedVersion != null && VersionComparer.IsVersionSatisfied(installedVersion, minVersion);

            if (hasAncm && versionOk)
            {
                details = $"Installed (ASP.NET Core {installedVersion} + ANCM V2).";
                return true;
            }

            details = $"Required >= {minVersion}. Found: ANCM V2={(hasAncm ? "Found" : "Missing")}, ASP.NET Core Runtime={(installedVersion ?? "Missing")}.";
            return false;
        }

        public async Task InstallMissingPrerequisitesAsync(
            InstallState state,
            Action<string> log,
            CancellationToken cancellationToken)
        {
            string prereqDir = Path.Combine(state.BaseDirectory, state.Config.Prerequisites.FolderName);

            // 1. .NET Framework 4.8 (if missing)
            if (state.NeedsDotNet48)
            {
                string installer = Path.Combine(prereqDir, state.Config.Prerequisites.DotNet48Installer);
                if (!File.Exists(installer))
                {
                    throw new FileNotFoundException(
                        $".NET Framework 4.8 is missing and offline installer was not found at: {installer}");
                }

                log("Installing .NET Framework 4.8 silently...");
                var res = await ProcessRunner.RunAsync(installer, "/q /norestart", log, cancellationToken).ConfigureAwait(false);
                if (res.ExitCode != 0 && res.ExitCode != 3010 && res.ExitCode != 1641)
                {
                    throw new InvalidOperationException($".NET Framework 4.8 installer exited with code {res.ExitCode}.");
                }
                log($".NET Framework 4.8 installation completed (ExitCode={res.ExitCode}).");
            }
            else
            {
                log(".NET Framework 4.8 is already installed. Skipping.");
            }

            // 2. IIS & ASP.NET 4.8 Windows Features via DISM (+ WebSocket Protocol when an app needs it)
            if (state.NeedsIis || state.NeedsWebSockets)
            {
                log("Enabling IIS and required Windows Features via DISM...");
                var features = state.NeedsIis ? RequiredIisFeatures.ToList() : new List<string> { "IIS-WebServerRole", "IIS-WebServer" };
                if (state.Config.NeedsWebSockets) features.Add("IIS-WebSockets");
                string featureArgs = string.Join(" ", features.Distinct(StringComparer.OrdinalIgnoreCase).Select(f => $"/FeatureName:{f}"));
                string dismArgs = $"/Online /Enable-Feature {featureArgs} /All /NoRestart";

                var res = await ProcessRunner.RunAsync("dism.exe", dismArgs, log, cancellationToken).ConfigureAwait(false);
                if (res.ExitCode != 0 && res.ExitCode != 3010)
                {
                    throw new InvalidOperationException($"DISM failed enabling IIS features (ExitCode={res.ExitCode}).");
                }
                log($"IIS & ASP.NET 4.8 features enabled (ExitCode={res.ExitCode}).");
            }
            else
            {
                log("IIS & ASP.NET 4.8 features are already installed. Skipping.");
            }

            // 3. IIS URL Rewrite Module 2.1
            if (state.NeedsUrlRewrite)
            {
                string msiPath = Path.Combine(prereqDir, state.Config.Prerequisites.UrlRewriteInstaller);
                if (!File.Exists(msiPath))
                {
                    throw new FileNotFoundException(
                        $"IIS URL Rewrite Module is missing and offline MSI was not found at: {msiPath}");
                }

                log($"Installing IIS URL Rewrite Module from {msiPath}...");
                var res = await ProcessRunner.RunAsync(
                    "msiexec.exe",
                    $"/i \"{msiPath}\" /qn /norestart",
                    log,
                    cancellationToken).ConfigureAwait(false);

                if (res.ExitCode != 0 && res.ExitCode != 3010)
                {
                    throw new InvalidOperationException($"URL Rewrite MSI failed with exit code {res.ExitCode}.");
                }
                log($"IIS URL Rewrite Module installed (ExitCode={res.ExitCode}).");
            }
            else
            {
                log("IIS URL Rewrite Module is already installed. Skipping.");
            }

            // 4. .NET Core Hosting Bundle (fresh install if missing, or update if selected / below min version)
            bool installCoreHosting = state.Config.NeedsAspNetCoreHosting &&
                (state.NeedsAspNetCoreHosting || (state.Mode == InstallMode.Update && state.UpdateDotNetCore));
            if (installCoreHosting)
            {
                string hostingExe = Path.Combine(prereqDir, state.Config.Prerequisites.HostingBundleInstaller);
                if (!File.Exists(hostingExe))
                {
                    throw new FileNotFoundException(
                        $".NET Core Hosting Bundle (>= {state.Config.Prerequisites.DotNetCoreMinVersion}) is required and offline installer was not found at: {hostingExe}");
                }

                log($"Installing .NET Core Hosting Bundle from {hostingExe}...");
                var res = await ProcessRunner.RunAsync(
                    hostingExe,
                    "/install /quiet /norestart",
                    log,
                    cancellationToken).ConfigureAwait(false);

                if (res.ExitCode != 0 && res.ExitCode != 3010)
                {
                    throw new InvalidOperationException($".NET Core Hosting Bundle installer failed with exit code {res.ExitCode}.");
                }

                log("Restarting IIS (WAS / W3SVC) so ASP.NET Core Module V2 is loaded...");
                await ProcessRunner.RunAsync("net.exe", "stop was /y", log, cancellationToken).ConfigureAwait(false);
                await ProcessRunner.RunAsync("net.exe", "start w3svc", log, cancellationToken).ConfigureAwait(false);
                log(".NET Core Hosting Bundle installed and IIS restarted.");
            }
            else
            {
                log($".NET Core Hosting Bundle (>= {state.Config.Prerequisites.DotNetCoreMinVersion}) is already installed. Skipping.");
            }
        }
    }
}
