using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using SetupWizard.Models;

namespace SetupWizard.Services
{
    public class IisConfigurator
    {
        public List<CertificateOption> GetAvailableCertificates()
        {
            var results = new List<CertificateOption>();
            var storeNames = new[] { "My", "WebHosting" };

            foreach (string storeName in storeNames)
            {
                try
                {
                    using (var store = new X509Store(storeName, StoreLocation.LocalMachine))
                    {
                        store.Open(OpenFlags.ReadOnly);
                        foreach (var cert in store.Certificates)
                        {
                            if (!cert.HasPrivateKey || cert.NotAfter <= DateTime.Now)
                                continue;

                            if (results.Any(r => string.Equals(r.Thumbprint, cert.Thumbprint, StringComparison.OrdinalIgnoreCase)))
                                continue;

                            results.Add(new CertificateOption
                            {
                                Thumbprint = cert.Thumbprint,
                                Subject = cert.Subject,
                                FriendlyName = cert.FriendlyName,
                                NotAfter = cert.NotAfter,
                                StoreName = storeName
                            });
                        }
                    }
                }
                catch
                {
                    // Store may not exist on older/non-IIS machines yet
                }
            }

            return results.OrderByDescending(c => c.NotAfter).ToList();
        }

        public async Task<string> EnsureSelfSignedCertificateAsync(
            string friendlyName,
            Action<string> log,
            CancellationToken cancellationToken)
        {
            log($"Generating self-signed SSL certificate '{friendlyName}' in LocalMachine\\My...");

            string safeFriendly = EscapePsSingleQuotes(friendlyName);
            string psScript = $@"
$ErrorActionPreference = 'Stop'
$dnsNames = @('localhost', $env:COMPUTERNAME)
$cert = New-SelfSignedCertificate -DnsName $dnsNames -CertStoreLocation 'Cert:\LocalMachine\My' -FriendlyName '{safeFriendly}' -NotAfter (Get-Date).AddYears(5)
# Also trust locally in Root store so browser tests on localhost work smoothly
$rootStore = New-Object System.Security.Cryptography.X509Certificates.X509Store('Root', 'LocalMachine')
$rootStore.Open('ReadWrite')
$rootStore.Add($cert)
$rootStore.Close()
Write-Output ""THUMBPRINT:$($cert.Thumbprint)""
";

            var res = await ProcessRunner.RunPowerShellAsync(psScript, log, cancellationToken).ConfigureAwait(false);
            if (res.ExitCode != 0)
            {
                throw new InvalidOperationException($"Failed to create self-signed SSL certificate (ExitCode={res.ExitCode}). {res.StandardError}");
            }

            string thumbprintLine = res.StandardOutput
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(l => l.StartsWith("THUMBPRINT:", StringComparison.OrdinalIgnoreCase));

            if (string.IsNullOrWhiteSpace(thumbprintLine))
            {
                throw new InvalidOperationException("Self-signed certificate was created but thumbprint could not be parsed.");
            }

            string thumbprint = thumbprintLine.Substring("THUMBPRINT:".Length).Trim();
            log($"Self-signed certificate created. Thumbprint: {thumbprint}");
            return thumbprint;
        }

        public async Task ConfigureIisSitesAsync(
            InstallState state,
            Action<string> log,
            CancellationToken cancellationToken)
        {
            if (state.Mode == InstallMode.Update && !state.ShouldDeployPortal && !state.ShouldDeployApi)
            {
                log("Neither web application was selected for update. Skipping IIS site reconfiguration.");
                return;
            }

            // Point IIS folders (wwwroot, logs, temp, history) to the selected drive
            await ConfigureIisFoldersOnDriveAsync(state, log, cancellationToken).ConfigureAwait(false);

            string thumbprint = state.UseAutoSelfSignedCert
                ? await EnsureSelfSignedCertificateAsync(state.Config.SelfSignedCertFriendlyName, log, cancellationToken).ConfigureAwait(false)
                : state.SelectedCertThumbprint;

            if (string.IsNullOrWhiteSpace(thumbprint))
            {
                throw new InvalidOperationException("No SSL certificate thumbprint is available for HTTPS bindings.");
            }

            state.ResolvedCertThumbprint = thumbprint;
            string certStore = state.UseAutoSelfSignedCert ? "My" : (string.IsNullOrWhiteSpace(state.SelectedCertStoreName) ? "My" : state.SelectedCertStoreName);

            string serviceUser = state.HasCustomServiceAccount ? state.ServiceAccountUsername : null;
            string servicePass = state.HasCustomServiceAccount ? state.ServiceAccountPassword : null;

            // Configure .NET Framework 4.8 Website (HTTPS Port 443)
            if (state.ShouldDeployPortal)
            {
                await CreateOrUpdateHttpsSiteAsync(
                    siteName: state.AtharAdminPortalSiteName,
                    appPoolName: state.Config.AtharAdminPortal.AppPoolName,
                    managedRuntimeVersion: "v4.0",
                    physicalPath: state.AtharAdminPortalTargetPath,
                    port: state.Config.AtharAdminPortal.Port,
                    certThumbprint: thumbprint,
                    certStoreName: certStore,
                    serviceAccountUser: serviceUser,
                    serviceAccountPassword: servicePass,
                    log: log,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                // Create 'ffimages' virtual directory in .NET Framework 4.8 portal pointing to Logs folder
                await EnsureVirtualDirectoryAsync(
                    siteName: state.AtharAdminPortalSiteName,
                    virtualDirectoryName: "ffimages",
                    physicalPath: state.LogsFolderPath,
                    log: log,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                await EnsureFirewallRuleAsync(state.AtharAdminPortalSiteName, state.Config.AtharAdminPortal.Port, log, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                log("Skipping IIS reconfiguration for AtharAdminPortal (not selected for update).");
            }

            // Configure .NET Core 8 Website (HTTPS Port 440)
            if (state.ShouldDeployApi)
            {
                await CreateOrUpdateHttpsSiteAsync(
                    siteName: state.AtharAPISiteName,
                    appPoolName: state.Config.AtharAPI.AppPoolName,
                    managedRuntimeVersion: "",
                    physicalPath: state.AtharAPITargetPath,
                    port: state.Config.AtharAPI.Port,
                    certThumbprint: thumbprint,
                    certStoreName: certStore,
                    serviceAccountUser: serviceUser,
                    serviceAccountPassword: servicePass,
                    log: log,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                await EnsureFirewallRuleAsync(state.AtharAPISiteName, state.Config.AtharAPI.Port, log, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                log("Skipping IIS reconfiguration for AtharAPI (not selected for update).");
            }
        }

        public async Task ConfigureIisFoldersOnDriveAsync(
            InstallState state,
            Action<string> log,
            CancellationToken cancellationToken)
        {
            string iisRoot = state.IisRootPath;
            string wwwRoot = state.IisWwwRootPath;
            string logsDir = System.IO.Path.Combine(iisRoot, "logs", "LogFiles");
            string failedReqDir = System.IO.Path.Combine(iisRoot, "logs", "FailedReqLogFiles");
            string tempCompressedDir = System.IO.Path.Combine(iisRoot, "temp", "IIS Temporary Compressed Files");
            string historyDir = System.IO.Path.Combine(iisRoot, "history");

            log($"Configuring IIS folders on selected drive: {iisRoot}");

            string sWwwRoot = EscapePsSingleQuotes(wwwRoot);
            string sLogs = EscapePsSingleQuotes(logsDir);
            string sFailedReq = EscapePsSingleQuotes(failedReqDir);
            string sTemp = EscapePsSingleQuotes(tempCompressedDir);
            string sHistory = EscapePsSingleQuotes(historyDir);

            string psScript = $@"
$ErrorActionPreference = 'Stop'
Import-Module WebAdministration

$folders = @('{sWwwRoot}', '{sLogs}', '{sFailedReq}', '{sTemp}', '{sHistory}')
foreach ($f in $folders) {{
    if (-not (Test-Path $f)) {{
        New-Item -ItemType Directory -Path $f -Force | Out-Null
    }}
}}

# Update IIS registry PathWWWRoot so IIS defaults to the selected drive
$inetStpKey = 'HKLM:\SOFTWARE\Microsoft\InetStp'
if (Test-Path $inetStpKey) {{
    Set-ItemProperty -Path $inetStpKey -Name 'PathWWWRoot' -Value '{sWwwRoot}'
    Write-Output ""Updated IIS PathWWWRoot registry key to '{sWwwRoot}'.""
}}

# Point IIS default log, failed request log, compression temp, and config history folders to the selected drive
Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter 'system.applicationHost/log/centralBinaryLogFile' -Name 'directory' -Value '{sLogs}'
Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter 'system.applicationHost/log/centralW3CLogFile' -Name 'directory' -Value '{sLogs}'
Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter 'system.applicationHost/sites/siteDefaults/logFile' -Name 'directory' -Value '{sLogs}'
Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter 'system.applicationHost/sites/siteDefaults/traceFailedRequestsLogging' -Name 'directory' -Value '{sFailedReq}'
Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter 'system.webServer/httpCompression' -Name 'directory' -Value '{sTemp}'
Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter 'system.applicationHost/configHistory' -Name 'path' -Value '{sHistory}'

# Update Default Web Site physical path if it exists so it uses the selected drive wwwroot
if (Test-Path 'IIS:\Sites\Default Web Site') {{
    Set-ItemProperty 'IIS:\Sites\Default Web Site' -Name physicalPath -Value '{sWwwRoot}'
    Write-Output ""Updated Default Web Site physical path to '{sWwwRoot}'.""
}}

# Grant IIS_IUSRS permissions on the IIS folders on the selected drive
icacls '{sWwwRoot}' /grant 'IIS_IUSRS:(OI)(CI)RX' /T /C /Q | Out-Null
icacls '{sTemp}' /grant 'IIS_IUSRS:(OI)(CI)M' /T /C /Q | Out-Null
Write-Output ""IIS folders configured successfully under '{EscapePsSingleQuotes(iisRoot)}'."";
";

            var res = await ProcessRunner.RunPowerShellAsync(psScript, log, cancellationToken).ConfigureAwait(false);
            if (res.ExitCode != 0)
            {
                throw new InvalidOperationException($"Failed to configure IIS folders on drive '{state.SelectedDrive}' (ExitCode={res.ExitCode}). {res.StandardError}");
            }
        }

        private static async Task CreateOrUpdateHttpsSiteAsync(
            string siteName,
            string appPoolName,
            string managedRuntimeVersion,
            string physicalPath,
            int port,
            string certThumbprint,
            string certStoreName,
            string serviceAccountUser,
            string serviceAccountPassword,
            Action<string> log,
            CancellationToken cancellationToken)
        {
            log($"Configuring IIS HTTPS site '{siteName}' on port {port} -> {physicalPath}...");

            string sSite = EscapePsSingleQuotes(siteName);
            string sPool = EscapePsSingleQuotes(appPoolName);
            string sRuntime = EscapePsSingleQuotes(managedRuntimeVersion);
            string sPath = EscapePsSingleQuotes(physicalPath);
            string sThumb = EscapePsSingleQuotes(certThumbprint);
            string sStore = EscapePsSingleQuotes(certStoreName);
            string sUser = EscapePsSingleQuotes(serviceAccountUser);
            string sPass = EscapePsSingleQuotes(serviceAccountPassword);

            string identityScript = !string.IsNullOrWhiteSpace(serviceAccountUser)
                ? $@"
Write-Output ""Setting App Pool '{sPool}' identity to Service Account '{sUser}'...""
Set-ItemProperty ""IIS:\AppPools\{sPool}"" -Name processModel.identityType -Value 3
Set-ItemProperty ""IIS:\AppPools\{sPool}"" -Name processModel.userName -Value '{sUser}'
Set-ItemProperty ""IIS:\AppPools\{sPool}"" -Name processModel.password -Value '{sPass}'
Set-ItemProperty ""IIS:\AppPools\{sPool}"" -Name processModel.loadUserProfile -Value $true
"
                : $@"
Set-ItemProperty ""IIS:\AppPools\{sPool}"" -Name processModel.identityType -Value 4
";

            string psScript = $@"
$ErrorActionPreference = 'Stop'
Import-Module WebAdministration

# 1. Create or update App Pool
if (Test-Path ""IIS:\AppPools\{sPool}"") {{
    Write-Output ""Updating existing App Pool '{sPool}'...""
}} else {{
    Write-Output ""Creating App Pool '{sPool}'...""
    New-WebAppPool -Name '{sPool}' | Out-Null
}}
Set-ItemProperty ""IIS:\AppPools\{sPool}"" -Name managedRuntimeVersion -Value '{sRuntime}'
Set-ItemProperty ""IIS:\AppPools\{sPool}"" -Name managedPipelineMode -Value 0
Set-ItemProperty ""IIS:\AppPools\{sPool}"" -Name startMode -Value 'AlwaysRunning'
{identityScript}

# 2. Create or recreate Website
if (Test-Path ""IIS:\Sites\{sSite}"") {{
    Write-Output ""Removing existing site '{sSite}' to apply clean HTTPS binding...""
    Remove-Website -Name '{sSite}'
}}

Write-Output ""Creating Website '{sSite}' on HTTPS port {port}...""
New-Website -Name '{sSite}' -PhysicalPath '{sPath}' -ApplicationPool '{sPool}' -Port {port} -IPAddress '*' -Ssl -Force | Out-Null

# 3. Bind SSL Certificate to 0.0.0.0:{port}
$sslPath = ""IIS:\SslBindings\0.0.0.0!{port}""
if (Test-Path $sslPath) {{
    Remove-Item -Path $sslPath -Force
}}
$cert = Get-Item ""Cert:\LocalMachine\{sStore}\{sThumb}""
New-Item -Path $sslPath -Value $cert -Force | Out-Null

Start-WebAppPool -Name '{sPool}' -ErrorAction SilentlyContinue
Start-Website -Name '{sSite}'
Write-Output ""Website '{sSite}' is running on https://localhost:{port}""
";

            var res = await ProcessRunner.RunPowerShellAsync(psScript, log, cancellationToken).ConfigureAwait(false);
            if (res.ExitCode != 0)
            {
                throw new InvalidOperationException($"IIS configuration failed for site '{siteName}' (ExitCode={res.ExitCode}). {res.StandardError}");
            }
        }

        private static async Task EnsureVirtualDirectoryAsync(
            string siteName,
            string virtualDirectoryName,
            string physicalPath,
            Action<string> log,
            CancellationToken cancellationToken)
        {
            log($"Configuring IIS virtual directory '/{virtualDirectoryName}' on site '{siteName}' -> {physicalPath}...");

            string sSite = EscapePsSingleQuotes(siteName);
            string sVdir = EscapePsSingleQuotes(virtualDirectoryName);
            string sPath = EscapePsSingleQuotes(physicalPath);

            string psScript = $@"
$ErrorActionPreference = 'Stop'
Import-Module WebAdministration

if (-not (Test-Path '{sPath}')) {{
    New-Item -ItemType Directory -Path '{sPath}' -Force | Out-Null
}}

$vdirPath = ""IIS:\Sites\{sSite}\{sVdir}""
if (Test-Path $vdirPath) {{
    Set-ItemProperty -Path $vdirPath -Name physicalPath -Value '{sPath}'
    Write-Output ""Updated virtual directory '/{sVdir}' on site '{sSite}' -> '{sPath}'.""
}} else {{
    New-WebVirtualDirectory -Site '{sSite}' -Name '{sVdir}' -PhysicalPath '{sPath}' | Out-Null
    Write-Output ""Created virtual directory '/{sVdir}' on site '{sSite}' -> '{sPath}'.""
}}
";

            var res = await ProcessRunner.RunPowerShellAsync(psScript, log, cancellationToken).ConfigureAwait(false);
            if (res.ExitCode != 0)
            {
                throw new InvalidOperationException($"Failed to configure IIS virtual directory '/{virtualDirectoryName}' on site '{siteName}' (ExitCode={res.ExitCode}). {res.StandardError}");
            }
        }

        private static async Task EnsureFirewallRuleAsync(string siteName, int port, Action<string> log, CancellationToken cancellationToken)
        {
            string ruleName = $"SetupWizard HTTPS {siteName} (TCP {port})";
            log($"Ensuring Windows Firewall inbound rule for TCP port {port}...");

            string sRule = EscapePsSingleQuotes(ruleName);
            string psScript = $@"
$existing = Get-NetFirewallRule -DisplayName '{sRule}' -ErrorAction SilentlyContinue
if (-not $existing) {{
    New-NetFirewallRule -DisplayName '{sRule}' -Direction Inbound -Protocol TCP -LocalPort {port} -Action Allow | Out-Null
    Write-Output ""Firewall rule created for TCP {port}.""
}} else {{
    Write-Output ""Firewall rule already exists for TCP {port}.""
}}
";
            var res = await ProcessRunner.RunPowerShellAsync(psScript, log, cancellationToken).ConfigureAwait(false);
            if (res.ExitCode != 0)
            {
                log($"[WARN] Could not configure firewall rule for port {port}: {res.StandardError}");
            }
        }

        private static string EscapePsSingleQuotes(string input)
        {
            return (input ?? string.Empty).Replace("'", "''");
        }

        public async Task StopSitesAndAppPoolsAsync(
            InstallState state,
            Action<string> log,
            CancellationToken cancellationToken)
        {
            var sites = new List<string>();
            var pools = new List<string>();

            if (state.ShouldDeployPortal)
            {
                sites.Add(EscapePsSingleQuotes(state.AtharAdminPortalSiteName));
                pools.Add(EscapePsSingleQuotes(state.Config.AtharAdminPortal.AppPoolName));
            }
            if (state.ShouldDeployApi)
            {
                sites.Add(EscapePsSingleQuotes(state.AtharAPISiteName));
                pools.Add(EscapePsSingleQuotes(state.Config.AtharAPI.AppPoolName));
            }

            if (sites.Count == 0 && pools.Count == 0)
                return;

            string sitesLiteral = string.Join(", ", sites.Select(s => $"'{s}'"));
            string poolsLiteral = string.Join(", ", pools.Select(p => $"'{p}'"));

            log("Stopping selected IIS sites and application pools before updating files...");
            string psScript = $@"
Import-Module WebAdministration -ErrorAction SilentlyContinue
foreach ($site in @({sitesLiteral})) {{
    if (-not [string]::IsNullOrWhiteSpace($site) -and (Test-Path ""IIS:\Sites\$site"")) {{
        Stop-Website -Name $site -ErrorAction SilentlyContinue
        Write-Output ""Stopped IIS Website '$site'.""
    }}
}}
foreach ($pool in @({poolsLiteral})) {{
    if (-not [string]::IsNullOrWhiteSpace($pool) -and (Test-Path ""IIS:\AppPools\$pool"")) {{
        Stop-WebAppPool -Name $pool -ErrorAction SilentlyContinue
        Write-Output ""Stopped IIS App Pool '$pool'.""
    }}
}}
Start-Sleep -Seconds 2
";
            await ProcessRunner.RunPowerShellAsync(psScript, log, cancellationToken).ConfigureAwait(false);
        }

        public async Task StartSitesAndAppPoolsAsync(
            InstallState state,
            Action<string> log,
            CancellationToken cancellationToken)
        {
            var sites = new List<string>();
            var pools = new List<string>();

            if (state.ShouldDeployPortal)
            {
                sites.Add(EscapePsSingleQuotes(state.AtharAdminPortalSiteName));
                pools.Add(EscapePsSingleQuotes(state.Config.AtharAdminPortal.AppPoolName));
            }
            if (state.ShouldDeployApi)
            {
                sites.Add(EscapePsSingleQuotes(state.AtharAPISiteName));
                pools.Add(EscapePsSingleQuotes(state.Config.AtharAPI.AppPoolName));
            }

            if (sites.Count == 0 && pools.Count == 0)
                return;

            string sitesLiteral = string.Join(", ", sites.Select(s => $"'{s}'"));
            string poolsLiteral = string.Join(", ", pools.Select(p => $"'{p}'"));

            string psScript = $@"
Import-Module WebAdministration -ErrorAction SilentlyContinue
foreach ($pool in @({poolsLiteral})) {{
    if (-not [string]::IsNullOrWhiteSpace($pool) -and (Test-Path ""IIS:\AppPools\$pool"")) {{
        Start-WebAppPool -Name $pool -ErrorAction SilentlyContinue
        Write-Output ""Restarted IIS App Pool '$pool'.""
    }}
}}
foreach ($site in @({sitesLiteral})) {{
    if (-not [string]::IsNullOrWhiteSpace($site) -and (Test-Path ""IIS:\Sites\$site"")) {{
        Start-Website -Name $site -ErrorAction SilentlyContinue
        Write-Output ""Restarted IIS Website '$site'.""
    }}
}}
";
            await ProcessRunner.RunPowerShellAsync(psScript, log, cancellationToken).ConfigureAwait(false);
        }

        public async Task RemoveIisSitesAndAppPoolsAsync(
            InstallState state,
            Action<string> log,
            CancellationToken cancellationToken)
        {
            string sSite1 = EscapePsSingleQuotes(state.AtharAdminPortalSiteName);
            string sSite2 = EscapePsSingleQuotes(state.AtharAPISiteName);
            string sPool1 = EscapePsSingleQuotes(state.Config.AtharAdminPortal.AppPoolName);
            string sPool2 = EscapePsSingleQuotes(state.Config.AtharAPI.AppPoolName);
            int port1 = state.Config.AtharAdminPortal.Port;
            int port2 = state.Config.AtharAPI.Port;
            string rule1 = EscapePsSingleQuotes($"SetupWizard HTTPS {state.AtharAdminPortalSiteName} (TCP {port1})");
            string rule2 = EscapePsSingleQuotes($"SetupWizard HTTPS {state.AtharAPISiteName} (TCP {port2})");

            log("Removing IIS websites, application pools, SSL bindings, and firewall rules...");
            string psScript = $@"
$ErrorActionPreference = 'Continue'
Import-Module WebAdministration -ErrorAction SilentlyContinue

foreach ($site in @('{sSite1}', '{sSite2}')) {{
    if (-not [string]::IsNullOrWhiteSpace($site) -and (Test-Path ""IIS:\Sites\$site"")) {{
        Stop-Website -Name $site -ErrorAction SilentlyContinue
        Remove-Website -Name $site
        Write-Output ""Removed IIS Website '$site'.""
    }}
}}

foreach ($port in @({port1}, {port2})) {{
    $sslPath = ""IIS:\SslBindings\0.0.0.0!$port""
    if (Test-Path $sslPath) {{
        Remove-Item -Path $sslPath -Force -ErrorAction SilentlyContinue
        Write-Output ""Removed SSL binding on port $port.""
    }}
}}

foreach ($pool in @('{sPool1}', '{sPool2}')) {{
    if (-not [string]::IsNullOrWhiteSpace($pool) -and (Test-Path ""IIS:\AppPools\$pool"")) {{
        Stop-WebAppPool -Name $pool -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 1
        Remove-WebAppPool -Name $pool
        Write-Output ""Removed IIS App Pool '$pool'.""
    }}
}}

foreach ($rule in @('{rule1}', '{rule2}')) {{
    $existing = Get-NetFirewallRule -DisplayName $rule -ErrorAction SilentlyContinue
    if ($existing) {{
        Remove-NetFirewallRule -DisplayName $rule -ErrorAction SilentlyContinue
        Write-Output ""Removed Firewall rule '$rule'.""
    }}
}}
";
            var res = await ProcessRunner.RunPowerShellAsync(psScript, log, cancellationToken).ConfigureAwait(false);
            if (res.ExitCode != 0)
            {
                log($"[WARN] IIS cleanup returned ExitCode={res.ExitCode}: {res.StandardError}");
            }
        }
    }
}
