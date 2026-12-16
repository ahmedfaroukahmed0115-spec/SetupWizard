using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Principal;
using System.Threading.Tasks;
using SetupWizard.Models;

namespace SetupWizard.Services
{
    public class ConnectivityChecker
    {
        public async Task<List<CheckItem>> RunPreFlightChecksAsync(
            InstallState state,
            string probeHost = null,
            int probePort = 1433)
        {
            var results = new List<CheckItem>();

            // 1. Administrator Privileges
            bool isAdmin = IsAdministrator();
            results.Add(new CheckItem
            {
                Key = "Admin",
                Category = "System",
                Name = "Administrator Privileges",
                Status = isAdmin ? CheckStatus.Passed : CheckStatus.Failed,
                Details = isAdmin
                    ? "Running with elevated Administrator privileges."
                    : "Please restart the installer as Administrator (required for IIS & prerequisites).",
                IsBlocking = !isAdmin
            });

            // 2. 64-bit Windows Check
            bool is64Bit = Environment.Is64BitOperatingSystem;
            results.Add(new CheckItem
            {
                Key = "OS",
                Category = "System",
                Name = "Windows 64-bit OS",
                Status = is64Bit ? CheckStatus.Passed : CheckStatus.Failed,
                Details = $"{Environment.OSVersion.VersionString} ({(is64Bit ? "x64" : "x86")})",
                IsBlocking = !is64Bit
            });

            // 3. Network Interface / Connectivity
            var activeNics = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                         && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                         && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .ToList();

            bool hasNetwork = activeNics.Any();
            string nicSummary = hasNetwork
                ? $"{activeNics.Count} active adapter(s): {string.Join(", ", activeNics.Take(2).Select(n => n.Name))}"
                : "No active network adapter detected (offline local deployment still possible).";

            results.Add(new CheckItem
            {
                Key = "Network",
                Category = "Connectivity",
                Name = "Network Interface Status",
                Status = hasNetwork ? CheckStatus.Passed : CheckStatus.Warning,
                Details = nicSummary,
                IsBlocking = false
            });

            // 4. Optional Host:Port TCP Connectivity Probe (e.g. SQL Server or internal server)
            if (!string.IsNullOrWhiteSpace(probeHost))
            {
                var probe = await TestTcpConnectivityAsync(probeHost.Trim(), probePort, 3000).ConfigureAwait(false);
                results.Add(new CheckItem
                {
                    Key = "TcpProbe",
                    Category = "Connectivity",
                    Name = $"TCP Connectivity ({probeHost.Trim()}:{probePort})",
                    Status = probe.Success ? CheckStatus.Passed : CheckStatus.Warning,
                    Details = probe.Message,
                    IsBlocking = false
                });
            }

            // 5. IIS Ports Availability
            foreach (var app in state.Config.Apps)
                results.Add(CheckPortStatus(app.Port, app.DisplayName ?? app.Key));

            // 6. Offline Payloads Folder Check
            string payloadsDir = Path.Combine(state.BaseDirectory, state.Config.PayloadsFolderName);
            var missingApps = state.Config.Apps.Where(a => !HasPayload(payloadsDir, a.PayloadName)).ToList();

            results.Add(new CheckItem
            {
                Key = "Payloads",
                Category = "Offline Bundle",
                Name = $"Application Payloads ({string.Join(", ", state.Config.Apps.Select(a => a.DisplayName ?? a.Key))})",
                Status = missingApps.Count == 0 ? CheckStatus.Passed : CheckStatus.Failed,
                Details = missingApps.Count == 0
                    ? $"Found all {state.Config.Apps.Count} web application payload(s) in {payloadsDir}"
                    : $"Missing payload(s) in {payloadsDir}: {string.Join(", ", missingApps.Select(a => a.PayloadName))}.",
                IsBlocking = missingApps.Count > 0
            });

            // 7. Windows Services & Database Scripts Payloads Check
            int foundServices = state.Config.WindowsServices.Count(s => HasPayload(payloadsDir, s.PayloadName));
            string dbScriptsDir = Path.Combine(payloadsDir, state.Config.DatabaseScripts.FolderName);
            bool hasSqlScripts = Directory.Exists(dbScriptsDir) && Directory.GetFiles(dbScriptsDir, "*.sql").Any();

            results.Add(new CheckItem
            {
                Key = "ServicesAndSql",
                Category = "Offline Bundle",
                Name = "Windows Services & SQL Scripts",
                Status = (foundServices == state.Config.WindowsServices.Count && hasSqlScripts)
                    ? CheckStatus.Passed
                    : CheckStatus.Warning,
                Details = $"Service payloads found: {foundServices}/{state.Config.WindowsServices.Count}; SQL scripts in '{state.Config.DatabaseScripts.FolderName}': {(hasSqlScripts ? "Found" : "Not found")}.",
                IsBlocking = false
            });

            // 8. Offline Prerequisites Folder Check
            string prereqDir = Path.Combine(state.BaseDirectory, state.Config.Prerequisites.FolderName);
            var prereqs = state.Config.Prerequisites;
            var expected = new List<KeyValuePair<string, string>>();
            if (prereqs.RequireUrlRewrite) expected.Add(new KeyValuePair<string, string>("URL Rewrite", prereqs.UrlRewriteInstaller));
            if (state.Config.NeedsAspNetCoreHosting) expected.Add(new KeyValuePair<string, string>("ASP.NET Core Hosting Bundle", prereqs.HostingBundleInstaller));
            var found = expected.Select(e => new { e.Key, Found = File.Exists(Path.Combine(prereqDir, e.Value ?? string.Empty)) }).ToList();
            bool allFound = found.All(f => f.Found);

            results.Add(new CheckItem
            {
                Key = "PrereqBundle",
                Category = "Offline Bundle",
                Name = "Offline Prerequisite Installers",
                Status = allFound ? CheckStatus.Passed : CheckStatus.Warning,
                Details = allFound
                    ? $"Found {string.Join(" & ", found.Select(f => f.Key))} in {prereqDir}"
                    : $"In {prereqDir}: {string.Join(", ", found.Select(f => $"{f.Key}={(f.Found ? "Found" : "Missing")}"))}. Only required if not already installed on this machine.",
                IsBlocking = false
            });

            return results;
        }

        public static bool IsValidFqdn(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;

            string trimmed = value.Trim();
            if (trimmed.Length > 253 || trimmed.Contains("://") || trimmed.Contains("/") || trimmed.Contains(" "))
                return false;

            // Must contain at least one dot (FQDN, e.g. api.company.local) and not be a raw IP address
            if (!trimmed.Contains(".") || IPAddress.TryParse(trimmed, out _))
                return false;

            string[] labels = trimmed.Split('.');
            if (labels.Length < 2)
                return false;

            foreach (string label in labels)
            {
                if (string.IsNullOrEmpty(label) || label.Length > 63)
                    return false;
                if (label.StartsWith("-") || label.EndsWith("-"))
                    return false;
                if (!label.All(c => char.IsLetterOrDigit(c) || c == '-'))
                    return false;
            }

            // TLD label must not be all numeric
            string tld = labels[labels.Length - 1];
            if (tld.Length < 2 || tld.All(char.IsDigit))
                return false;

            return true;
        }

        public static bool IsValidIpAddress(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;

            string trimmed = value.Trim();
            if (!IPAddress.TryParse(trimmed, out IPAddress parsed))
                return false;

            // Ensure IPv4 has 4 octets (avoid shorthand like "10.1" which IPAddress.TryParse accepts)
            if (parsed.AddressFamily == AddressFamily.InterNetwork && trimmed.Split('.').Length != 4)
                return false;

            return true;
        }

        public static bool IsAdministrator()
        {
            using (var identity = WindowsIdentity.GetCurrent())
            {
                var principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        public static bool HasPayload(string payloadsDir, string payloadName)
        {
            if (string.IsNullOrWhiteSpace(payloadsDir) || string.IsNullOrWhiteSpace(payloadName))
                return false;

            string folderPath = Path.Combine(payloadsDir, payloadName);
            string zipPath = Path.Combine(payloadsDir, payloadName + ".zip");
            return Directory.Exists(folderPath) || File.Exists(zipPath);
        }

        public static async Task<(bool Success, string Message)> TestTcpConnectivityAsync(string host, int port, int timeoutMs)
        {
            try
            {
                using (var client = new TcpClient())
                {
                    var connectTask = client.ConnectAsync(host, port);
                    _ = connectTask.ContinueWith(
                        t => { var _ = t.Exception; },
                        TaskContinuationOptions.OnlyOnFaulted);

                    var timeoutTask = Task.Delay(timeoutMs);
                    var completed = await Task.WhenAny(connectTask, timeoutTask).ConfigureAwait(false);
                    if (completed == connectTask)
                    {
                        await connectTask.ConfigureAwait(false);
                        if (client.Connected)
                        {
                            return (true, $"Successfully connected to {host}:{port}.");
                        }
                    }
                    return (false, $"Connection to {host}:{port} timed out after {timeoutMs}ms.");
                }
            }
            catch (Exception ex)
            {
                return (false, $"Could not reach {host}:{port}: {ex.Message}");
            }
        }

        private static CheckItem CheckPortStatus(int port, string appLabel)
        {
            bool inUse = false;
            try
            {
                var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                inUse = listeners.Any(ep => ep.Port == port);
            }
            catch
            {
                // Ignore query issues
            }

            return new CheckItem
            {
                Key = $"Port_{port}",
                Category = "Connectivity",
                Name = $"HTTPS Port {port} ({appLabel})",
                Status = inUse ? CheckStatus.Warning : CheckStatus.Passed,
                Details = inUse
                    ? $"Port {port} is currently in use (IIS binding will be updated or replaced during setup)."
                    : $"Port {port} is available.",
                IsBlocking = false
            };
        }
    }
}
