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

            // Configure .NET Core 8 Website (HTTPS Port 440)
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

            // Configure Windows Firewall inbound rules for both HTTPS ports
            await EnsureFirewallRuleAsync(state.AtharAdminPortalSiteName, state.Config.AtharAdminPortal.Port, log, cancellationToken).ConfigureAwait(false);
            await EnsureFirewallRuleAsync(state.AtharAPISiteName, state.Config.AtharAPI.Port, log, cancellationToken).ConfigureAwait(false);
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
New-Website -Name '{sSite}' -PhysicalPath '{sPath}' -ApplicationPool '{sPool}' -Port {port} -Protocol 'https' -IPAddress '*' -Force | Out-Null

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
    }
}
