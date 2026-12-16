using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SetupWizard.Models;

namespace SetupWizard.Services
{
    /// <summary>
    /// DLP server step (installer.config.json "Dlp" section): the data protection certificate that encrypts the key ring,
    /// the agent endpoint + TLS pin written into enrollment tokens, and the one-shot bootstrap (migrations + first admin).
    /// </summary>
    public class DlpConfigurator
    {
        public const string BootstrapOnlySwitch = "--bootstrap-only";

        /// <summary>Reuses the given or newest valid certificate with the configured subject, else creates one and backs it up.</summary>
        public async Task<string> EnsureDataProtectionCertificateAsync(InstallState state, Action<string> log, CancellationToken cancellationToken)
        {
            var cfg = state.Config.Dlp;
            var dlp = state.Dlp;
            string backupDir = Path.Combine(state.RootInstallPath, "Backup");
            string sSubject = Escape(cfg.DataProtectionCertSubject);
            string sThumb = Escape((dlp.DataProtectionThumbprint ?? string.Empty).Replace(" ", string.Empty));
            string sBackupDir = Escape(backupDir);

            string psScript = $@"
$ErrorActionPreference = 'Stop'
$thumb = '{sThumb}'
if ($thumb) {{
    $cert = Get-Item ""Cert:\LocalMachine\My\$thumb"" -ErrorAction SilentlyContinue
    if (-not $cert -or -not $cert.HasPrivateKey) {{ throw ""Data protection certificate $thumb was not found in LocalMachine\My with a private key."" }}
    Write-Output ""Using data protection certificate $thumb.""
}} else {{
    $cert = Get-ChildItem Cert:\LocalMachine\My |
        Where-Object {{ $_.Subject -eq '{sSubject}' -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(30) }} |
        Sort-Object NotAfter -Descending | Select-Object -First 1
    if ($cert) {{
        Write-Output ""Reusing data protection certificate $($cert.Thumbprint).""
    }} else {{
        $cert = New-SelfSignedCertificate -Subject '{sSubject}' -CertStoreLocation 'Cert:\LocalMachine\My' `
            -KeyAlgorithm RSA -KeyLength 3072 -Provider 'Microsoft Software Key Storage Provider' -KeyExportPolicy Exportable `
            -KeyUsage KeyEncipherment, DataEncipherment -Type DocumentEncryptionCert -NotAfter (Get-Date).AddYears({cfg.DataProtectionCertYears})
        Write-Output ""Created data protection certificate $($cert.Thumbprint).""
        if ($env:DLP_PFX_PASSWORD) {{
            New-Item -ItemType Directory -Path '{sBackupDir}' -Force | Out-Null
            icacls '{sBackupDir}' /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' | Out-Null
            $pfx = Join-Path '{sBackupDir}' (""dlp-data-protection-"" + $cert.Thumbprint + "".pfx"")
            $pwd = ConvertTo-SecureString -String $env:DLP_PFX_PASSWORD -AsPlainText -Force
            Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $pwd | Out-Null
            Write-Output ""BACKUP:$pfx""
        }}
    }}
}}
Write-Output ""THUMBPRINT:$($cert.Thumbprint)""
";
            // The PFX password goes to the child process environment only (not its command line, not the log).
            var env = new Dictionary<string, string> { ["DLP_PFX_PASSWORD"] = dlp.DataProtectionBackupPassword ?? string.Empty };
            var res = await ProcessRunner.RunPowerShellAsync(psScript, line => { if (!line.StartsWith("THUMBPRINT:", StringComparison.Ordinal)) log(line); }, cancellationToken, env).ConfigureAwait(false);
            if (res.ExitCode != 0)
                throw new InvalidOperationException($"Data protection certificate setup failed (ExitCode={res.ExitCode}). {res.StandardError}");

            string thumbprint = ReadTagged(res.StandardOutput, "THUMBPRINT:");
            if (string.IsNullOrWhiteSpace(thumbprint))
                throw new InvalidOperationException("Data protection certificate thumbprint could not be read.");

            dlp.ResolvedDataProtectionThumbprint = thumbprint;
            dlp.DataProtectionBackupPath = ReadTagged(res.StandardOutput, "BACKUP:") ?? dlp.DataProtectionBackupPath;
            return thumbprint;
        }

        /// <summary>Lets the DLP app pools and service accounts read the certificate's CNG private key file.</summary>
        public async Task GrantPrivateKeyReadAsync(InstallState state, Action<string> log, CancellationToken cancellationToken)
        {
            var identities = GetKeyReaders(state);
            if (identities.Count == 0) return;

            string psScript = $@"
$ErrorActionPreference = 'Stop'
$cert = Get-Item 'Cert:\LocalMachine\My\{Escape(state.Dlp.ResolvedDataProtectionThumbprint)}'
$rsa = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
$name = $rsa.Key.UniqueName
$path = Join-Path $env:ProgramData ""Microsoft\Crypto\Keys\$name""
if (-not (Test-Path $path)) {{ $path = Join-Path $env:ProgramData ""Microsoft\Crypto\RSA\MachineKeys\$name"" }}
foreach ($g in @({string.Join(", ", identities.Select(i => $"'{Escape(i)}'"))})) {{
    icacls $path /grant ""$($g):R"" | Out-Null
    Write-Output ""Granted read on the data protection key to $g.""
}}
";
            var res = await ProcessRunner.RunPowerShellAsync(psScript, log, cancellationToken).ConfigureAwait(false);
            if (res.ExitCode != 0)
                throw new InvalidOperationException($"Could not grant access to the data protection private key (ExitCode={res.ExitCode}). {res.StandardError}");
        }

        public static List<string> GetKeyReaders(InstallState state)
        {
            var readers = new List<string>();
            if (state.HasCustomServiceAccount)
            {
                // App pools and services all run as the custom account.
                readers.Add(state.ServiceAccountUsername);
                return readers;
            }

            foreach (var app in DlpApps(state))
                readers.Add($"IIS AppPool\\{app.AppPoolName}");
            // Services without a custom account run as LocalSystem, which can already read machine keys.
            return readers.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Pin of the HTTPS certificate devices see on the Agent site, or null when pinning is off.</summary>
        public string ComputeServerPin(InstallState state, Action<string> log)
        {
            if (!state.Dlp.PinServerCertificate) return null;

            string storeName = state.UseAutoSelfSignedCert || string.IsNullOrWhiteSpace(state.SelectedCertStoreName) ? "My" : state.SelectedCertStoreName;
            using (var store = new X509Store(storeName, StoreLocation.LocalMachine))
            {
                store.Open(OpenFlags.ReadOnly);
                var cert = store.Certificates.Find(X509FindType.FindByThumbprint, state.ResolvedCertThumbprint, validOnly: false)
                    .OfType<X509Certificate2>().FirstOrDefault()
                    ?? throw new InvalidOperationException($"SSL certificate {state.ResolvedCertThumbprint} was not found in LocalMachine\\{storeName}.");
                string pin = ComputeSpkiPin(cert.RawData);
                log($"Server TLS pin (SHA-256 of the SSL certificate public key): {pin}");
                return pin;
            }
        }

        /// <summary>Base64 SHA-256 of the DER SubjectPublicKeyInfo (same as the server's ServerPin / HPKP pin-sha256).</summary>
        public static string ComputeSpkiPin(byte[] certificateDer)
        {
            byte[] spki = ExtractSubjectPublicKeyInfo(certificateDer);
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(spki));
        }

        /// <summary>Certificate ::= SEQ { tbs SEQ { [0] version?, serial, sigAlg, issuer, validity, subject, spki, ... }, ... }.</summary>
        public static byte[] ExtractSubjectPublicKeyInfo(byte[] der)
        {
            int pos = 0;
            ReadHeader(der, ref pos, 0x30, out _);              // Certificate
            ReadHeader(der, ref pos, 0x30, out _);              // TBSCertificate
            if (der[pos] == 0xA0) Skip(der, ref pos);           // [0] version
            for (int i = 0; i < 5; i++) Skip(der, ref pos);     // serial, signature, issuer, validity, subject

            int start = pos;
            ReadHeader(der, ref pos, 0x30, out int length);     // SubjectPublicKeyInfo
            int end = pos + length;
            var spki = new byte[end - start];
            Buffer.BlockCopy(der, start, spki, 0, spki.Length);
            return spki;
        }

        private static void ReadHeader(byte[] der, ref int pos, byte expectedTag, out int length)
        {
            if (pos >= der.Length || der[pos] != expectedTag)
                throw new CryptographicException($"Unexpected DER tag at offset {pos}.");
            pos++;
            length = ReadLength(der, ref pos);
        }

        private static void Skip(byte[] der, ref int pos)
        {
            pos++; // tag (single-byte tags only, as in X.509)
            int length = ReadLength(der, ref pos);
            pos += length;
        }

        private static int ReadLength(byte[] der, ref int pos)
        {
            int first = der[pos++];
            if (first < 0x80) return first;
            int count = first & 0x7F;
            if (count == 0 || count > 4) throw new CryptographicException("Unsupported DER length.");
            int length = 0;
            for (int i = 0; i < count; i++) length = (length << 8) | der[pos++];
            if (length < 0 || pos + length > der.Length) throw new CryptographicException("DER length exceeds the data.");
            return length;
        }

        public static string ResolveLogUploadPath(InstallState state) =>
            string.IsNullOrWhiteSpace(state.Config.Dlp.LogUploadPath)
                ? Path.Combine(state.RootInstallPath, "LogUploads")
                : state.Config.Dlp.LogUploadPath.Trim();

        /// <summary>Creates the log upload folder (local or UNC) and gives the app pools / service accounts modify rights.</summary>
        public async Task EnsureLogUploadFolderAsync(InstallState state, Action<string> log, CancellationToken cancellationToken)
        {
            string path = ResolveLogUploadPath(state);
            var writers = GetKeyReaders(state);
            string psScript = $@"
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Path '{Escape(path)}' -Force | Out-Null
foreach ($g in @({string.Join(", ", writers.Select(i => $"'{Escape(i)}'"))})) {{
    icacls '{Escape(path)}' /grant ""$($g):(OI)(CI)M"" | Out-Null
    Write-Output ""Granted modify on the log upload folder to $g.""
}}
";
            var res = await ProcessRunner.RunPowerShellAsync(psScript, log, cancellationToken).ConfigureAwait(false);
            if (res.ExitCode != 0)
            {
                if (path.StartsWith(@"\\", StringComparison.Ordinal))
                    log($"[WARN] Could not prepare the log upload share {path}. Grant the app pool and service accounts modify rights on it manually. {res.StandardError}");
                else
                    throw new InvalidOperationException($"Could not prepare the log upload folder {path} (ExitCode={res.ExitCode}). {res.StandardError}");
            }
        }

        /// <summary>IIS request limit on the Agent site so log uploads up to the configured size get through.</summary>
        public static void SetRequestLimit(string webConfigPath, long maxBytes, Action<string> log)
        {
            if (!File.Exists(webConfigPath))
            {
                log($"[WARN] {webConfigPath} not found; IIS keeps its default 30 MB request limit.");
                return;
            }
            var doc = System.Xml.Linq.XDocument.Load(webConfigPath);
            var root = doc.Root;
            var location = root.Element("location");
            var parent = location ?? root;
            var limits = Ensure(Ensure(Ensure(Ensure(parent, "system.webServer"), "security"), "requestFiltering"), "requestLimits");
            limits.SetAttributeValue("maxAllowedContentLength", Math.Min(maxBytes + 1024 * 1024, uint.MaxValue));
            doc.Save(webConfigPath);
            log($"Set maxAllowedContentLength in {webConfigPath}.");
        }

        private static System.Xml.Linq.XElement Ensure(System.Xml.Linq.XElement parent, string name)
        {
            var e = parent.Element(name);
            if (e == null) parent.Add(e = new System.Xml.Linq.XElement(name));
            return e;
        }

        /// <summary>Writes the DLP settings into the Admin, Agent and Worker appsettings.json (connection strings are handled earlier).</summary>
        public void WriteAppSettings(InstallState state, Action<string> log)
        {
            var cfg = state.Config.Dlp;
            string agentUrl = BuildAgentPublicUrl(state);
            var pins = string.IsNullOrWhiteSpace(state.Dlp.ServerPin) ? new string[0] : new[] { state.Dlp.ServerPin };

            foreach (var app in DlpApps(state))
            {
                string path = Path.Combine(state.GetWebAppTargetPath(app), "appsettings.json");
                bool isAdmin = string.Equals(app.Key, cfg.AdminWebAppKey, StringComparison.OrdinalIgnoreCase);
                bool isAgent = string.Equals(app.Key, cfg.AgentWebAppKey, StringComparison.OrdinalIgnoreCase);
                PatchJson(path, root =>
                {
                    SetDataProtection(root, state.Dlp.ResolvedDataProtectionThumbprint);
                    SetSharedSettings(root, state);
                    if (isAgent)
                    {
                        var proxies = cfg.TrustedProxies.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).ToArray();
                        SetPath(root, proxies.Length > 0, "AgentSecurity", "TrustForwardedClientCertificateHeader");
                        SetPath(root, new JArray(proxies), "AgentSecurity", "TrustedProxies");
                    }
                    SetPath(root, new JArray(pins), "AgentEndpoint", "TlsPins");
                    SetPath(root, agentUrl, "AgentEndpoint", "PublicUrl");
                    if (isAdmin)
                    {
                        SetPath(root, state.Dlp.EnableWindowsSignIn, "WindowsAuth", "Enabled");
                        if (state.Dlp.EnableWindowsSignIn)
                            SetPath(root, new JObject { ["SuperAdmin"] = new JArray(state.Dlp.WindowsAdminGroup.Trim()) }, "WindowsAuth", "RoleGroups");
                        SetPath(root, state.Dlp.Mode, "Bootstrap", "Mode");
                        // Accounts are created by the one-shot bootstrap run; nothing about them stays in the file.
                        SetPath(root, JValue.CreateNull(), "Bootstrap", "Tenant");
                        SetPath(root, JValue.CreateNull(), "Bootstrap", "PlatformOperator");
                    }
                }, log);
            }

            foreach (var svc in DlpServices(state))
            {
                string path = Path.Combine(state.GetServiceTargetPath(svc), "appsettings.json");
                PatchJson(path, root =>
                {
                    SetDataProtection(root, state.Dlp.ResolvedDataProtectionThumbprint);
                    SetSharedSettings(root, state);
                }, log);
            }

            var agentApp = state.Config.FindApp(cfg.AgentWebAppKey);
            if (agentApp != null)
                SetRequestLimit(Path.Combine(state.GetWebAppTargetPath(agentApp), "web.config"), (long)cfg.LogUploadMaxMegabytes * 1024 * 1024, log);
        }

        /// <summary>Settings every DLP host needs to agree on: log upload store and tenant key store.</summary>
        private static void SetSharedSettings(JObject root, InstallState state)
        {
            var cfg = state.Config.Dlp;
            SetPath(root, ResolveLogUploadPath(state), "Storage", "LogUploads", "Path");
            SetPath(root, (long)cfg.LogUploadMaxMegabytes * 1024 * 1024, "Storage", "LogUploads", "MaxBytes");
            bool cng = string.Equals(cfg.TenantKeyStore, "Cng", StringComparison.OrdinalIgnoreCase);
            SetPath(root, cng ? "Cng" : "DataProtection", "TenantKeys", "Store");
            if (cng) SetPath(root, cfg.CngProvider, "TenantKeys", "CngProvider");
        }

        public static string BuildAgentPublicUrl(InstallState state)
        {
            var agentApp = state.Config.FindApp(state.Config.Dlp.AgentWebAppKey);
            int port = agentApp?.Port ?? 443;
            string host = ResolveAgentHost(state);
            return port == 443 ? $"https://{host}/" : $"https://{host}:{port}/";
        }

        public static string ResolveAgentHost(InstallState state)
        {
            if (!string.IsNullOrWhiteSpace(state.Dlp.AgentHostName)) return state.Dlp.AgentHostName.Trim();
            if (!string.IsNullOrWhiteSpace(state.ApiFqdn)) return state.ApiFqdn.Trim();
            try { return System.Net.Dns.GetHostEntry(string.Empty).HostName; }
            catch { return Environment.MachineName; }
        }

        /// <summary>IIS Windows Authentication next to Anonymous on the Admin site (the app decides where it is used).</summary>
        public async Task ConfigureWindowsSignInAsync(InstallState state, Action<string> log, CancellationToken cancellationToken)
        {
            var adminApp = state.Config.FindApp(state.Config.Dlp.AdminWebAppKey);
            if (adminApp == null) return;
            string site = Escape(state.GetSiteName(adminApp));
            bool enable = state.Dlp.EnableWindowsSignIn;

            string psScript = enable ? $@"
$ErrorActionPreference = 'Stop'
$feature = Get-WindowsOptionalFeature -Online -FeatureName IIS-WindowsAuthentication
if ($feature.State -ne 'Enabled') {{
    Enable-WindowsOptionalFeature -Online -FeatureName IIS-WindowsAuthentication -All -NoRestart | Out-Null
    Write-Output 'Installed IIS Windows Authentication.'
}}
Import-Module WebAdministration
Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Location '{site}' -Filter 'system.webServer/security/authentication/windowsAuthentication' -Name 'enabled' -Value $true
Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Location '{site}' -Filter 'system.webServer/security/authentication/anonymousAuthentication' -Name 'enabled' -Value $true
Write-Output ""Windows Authentication enabled on '{site}'.""
" : $@"
Import-Module WebAdministration -ErrorAction SilentlyContinue
if (Get-Command Set-WebConfigurationProperty -ErrorAction SilentlyContinue) {{
    Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Location '{site}' -Filter 'system.webServer/security/authentication/windowsAuthentication' -Name 'enabled' -Value $false -ErrorAction SilentlyContinue
}}
";
            var res = await ProcessRunner.RunPowerShellAsync(psScript, log, cancellationToken).ConfigureAwait(false);
            if (enable && res.ExitCode != 0)
                throw new InvalidOperationException($"Could not enable Windows Authentication on the Admin site (ExitCode={res.ExitCode}). {res.StandardError}");
        }

        /// <summary>Runs "Dlp.Api.Admin.exe --bootstrap-only": migrations, roles, then the first tenant/admin or platform operator.</summary>
        public async Task RunBootstrapAsync(InstallState state, Action<string> log, CancellationToken cancellationToken)
        {
            var adminApp = state.Config.FindApp(state.Config.Dlp.AdminWebAppKey)
                ?? throw new InvalidOperationException($"Web app '{state.Config.Dlp.AdminWebAppKey}' (Dlp.AdminWebAppKey) is not configured.");
            string dir = state.GetWebAppTargetPath(adminApp);
            string exe = Path.Combine(dir, state.Config.Dlp.BootstrapExecutable);
            if (!File.Exists(exe))
                throw new FileNotFoundException($"Bootstrap executable not found: {exe}");

            log($"Running database bootstrap: {exe} {BootstrapOnlySwitch}");
            var res = await ProcessRunner.RunAsync(exe, BootstrapOnlySwitch, log, cancellationToken, BuildBootstrapEnvironment(state), dir).ConfigureAwait(false);
            if (res.ExitCode != 0)
                throw new InvalidOperationException($"Database bootstrap failed (ExitCode={res.ExitCode}). See the log above.");
        }

        /// <summary>Bootstrap__* variables for the bootstrap process only (the password never touches disk).</summary>
        public static Dictionary<string, string> BuildBootstrapEnvironment(InstallState state)
        {
            var dlp = state.Dlp;
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Bootstrap__Mode"] = dlp.Mode,
                ["Bootstrap__ApplyMigrations"] = "true"
            };
            if (string.IsNullOrEmpty(dlp.AdminPassword))
                return env; // update: migrations only

            if (string.Equals(dlp.Mode, "Saas", StringComparison.OrdinalIgnoreCase))
            {
                env["Bootstrap__PlatformOperator__UserName"] = dlp.AdminUserName;
                env["Bootstrap__PlatformOperator__Email"] = dlp.AdminEmail;
                env["Bootstrap__PlatformOperator__Password"] = dlp.AdminPassword;
            }
            else
            {
                env["Bootstrap__Tenant__Name"] = dlp.TenantName;
                env["Bootstrap__Tenant__Subdomain"] = string.IsNullOrWhiteSpace(dlp.TenantSubdomain) ? "default" : dlp.TenantSubdomain;
                env["Bootstrap__Tenant__Admin__UserName"] = dlp.AdminUserName;
                env["Bootstrap__Tenant__Admin__Email"] = dlp.AdminEmail;
                env["Bootstrap__Tenant__Admin__Password"] = dlp.AdminPassword;
            }
            return env;
        }

        private static IEnumerable<WebAppConfig> DlpApps(InstallState state)
        {
            var cfg = state.Config.Dlp;
            return new[] { cfg.AdminWebAppKey, cfg.AgentWebAppKey }
                .Select(state.Config.FindApp)
                .Where(a => a != null);
        }

        private static IEnumerable<WindowsServiceConfig> DlpServices(InstallState state) =>
            state.Config.WindowsServices.Where(s => state.Config.Dlp.ServiceNames.Contains(s.ServiceName, StringComparer.OrdinalIgnoreCase));

        private static void SetDataProtection(JObject root, string thumbprint)
        {
            SetPath(root, thumbprint, "DataProtection", "Certificate", "Thumbprint");
            SetPath(root, "LocalMachine", "DataProtection", "Certificate", "StoreLocation");
            SetPath(root, "My", "DataProtection", "Certificate", "StoreName");
        }

        public static void SetPath(JObject root, JToken value, params string[] path)
        {
            JObject node = root;
            for (int i = 0; i < path.Length - 1; i++)
            {
                if (!(node[path[i]] is JObject child))
                {
                    child = new JObject();
                    node[path[i]] = child;
                }
                node = child;
            }
            node[path[path.Length - 1]] = value;
        }

        public static void PatchJson(string path, Action<JObject> patch, Action<string> log)
        {
            if (!File.Exists(path))
            {
                log($"[WARN] {path} not found; DLP settings not written.");
                return;
            }
            var root = JObject.Parse(File.ReadAllText(path));
            patch(root);
            File.WriteAllText(path, root.ToString(Formatting.Indented));
            log($"Wrote DLP settings to {path}.");
        }

        private static string ReadTagged(string output, string tag) =>
            (output ?? string.Empty)
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(l => l.StartsWith(tag, StringComparison.Ordinal))
                .Select(l => l.Substring(tag.Length).Trim())
                .LastOrDefault();

        private static string Escape(string input) => (input ?? string.Empty).Replace("'", "''");
    }
}
