# SetupWizard — Project Handoff & Context

Use this file to continue development seamlessly on another machine. When opening this repo in a new chat, say:
> *"Read `HANDOFF.md` and continue working on SetupWizard."*

## Overview
A fully offline **DevExpress WinForms (v26.1.6)** Windows Installer Wizard targeting **.NET Framework 4.8** (`net48`).

## Requirements & Architecture
1. **Slide 1 — Pre-flight & Connectivity Check** (`UI/Pages/PreFlightPageControl.cs`, `Services/ConnectivityChecker.cs`)
   - Verifies Administrator rights, 64-bit Windows OS, active network interfaces, optional host:port TCP probe, HTTPS ports `443` & `440`, and local `Prerequisites\` / `Payloads\` folders.
2. **Slide 2 — System Prerequisites** (`UI/Pages/PrerequisitesPageControl.cs`, `Services/PrerequisiteManager.cs`)
   - Detects and silently installs missing prerequisites from `Prerequisites\`:
     - IIS + ASP.NET 4.8 Windows Features (`dism.exe`)
     - .NET Framework 4.8 (`ndp48-x86-x64-allos-enu.exe`)
     - IIS URL Rewrite Module 2.1 (`rewrite_amd64_en-US.msi`)
     - .NET 8.0 Hosting Bundle (`dotnet-hosting-8.0-win.exe` + `WAS`/`W3SVC` restart)
3. **Slide 3 — Target Drive & Folders** (`UI/Pages/DriveSelectionPageControl.cs`)
   - Lists fixed drives with free/total space and previews target paths for:
     - `.NET Framework 4.8` Web App (`<Drive>\<Root>\Net48App`)
     - `.NET Core 8` Web App (`<Drive>\<Root>\Net8App`)
     - `Logs` folder (`<Drive>\<Root>\Logs`)
     - `UpgradeFiles` folder (`<Drive>\<Root>\UpgradeFiles`)
4. **Slide 4 — Database Configuration** (`UI/Pages/DatabaseConfigPageControl.cs`, `Services/SqlConnectionTester.cs`)
   - SQL Server Host, Port, Database Name, SQL Auth vs. Windows Auth, Trust Server Certificate, Run SQL Scripts toggle, and live **Test SQL Server Connection** button.
   - When **Windows Authentication** is selected, prompts for a **Windows Service Account** (`DOMAIN\user` + password) which is applied to:
     - Both IIS Application Pools (`SpecificUser` identity)
     - Both installed `.NET Framework 4.8` Windows Services (`obj=` / `password=` + `SeServiceLogonRight`)
     - NTFS folder permissions on apps, services, `Logs`, and `UpgradeFiles`.
5. **Slide 5 — IIS HTTPS Bindings & SSL Certificate** (`UI/Pages/IisBindingPageControl.cs`, `Services/IisConfigurator.cs`)
   - `.NET Framework 4.8` Web App → **HTTPS Port `443`** (App Pool `v4.0`)
   - `.NET Core 8` Web App → **HTTPS Port `440`** (App Pool No Managed Code)
   - Supports auto-generating a 5-year locally trusted self-signed SSL certificate or choosing an existing certificate from `LocalMachine\My` / `WebHosting`.
   - Opens inbound Windows Firewall rules for TCP `443` and `440`.
6. **Slide 6 — Installation Pipeline** (`UI/Pages/InstallProgressPageControl.cs`)
   - Installs prerequisites → creates `Logs` & `UpgradeFiles` folders → deploys 2 web apps & 2 `.NET Framework 4.8` Windows Services → patches configs (hybrid token replacement + structured fallback) → executes `Payloads\Database\*.sql` (with `GO` batch splitting & token replacement) → configures IIS HTTPS sites → installs 2 Windows Services.
7. **Slide 7 — Completion** (`UI/Pages/CompletionPageControl.cs`)
   - Summary, clickable HTTPS URLs, and Open Log button.

## Web Apps as a List (`installer.config.json` → `WebApps`)
- Any number of IIS sites. Per app: `Key`, `Runtime` (`Net48` | `AspNetCore`), `SiteName`, `AppPoolName`, `SubFolder`, `PayloadName`, `Port`, `ConnectionStringNames`, plus:
  - `RequireClientCertificate`: the SSL binding gets `clientcertnegotiation=enable` (cert asked in the first handshake, works with TLS 1.3) and the site `sslFlags=Ssl,SslNegotiateCert` (requested, not required).
  - `EnableWebSockets`: adds the IIS WebSocket Protocol feature to the prerequisites (SignalR).
  - `UseMachineKey` (Net48 only): static machine key; several Net48 apps share one key on a fresh install.
  - `VirtualDirectories`: `[{ "Name": "ffimages", "Target": "Logs" | "Upgrade" | "<absolute path>" }]`.
- When `WebApps` is missing, the legacy `AtharAdminPortal` (Net48 + machine key + `/ffimages`) and `AtharAPI` (AspNetCore) pair is used, so existing configs work unchanged. Registry receipt names (`{Key}SiteName`, `{Key}Path`) and component-version keys are the same as before.
- Prerequisites are derived from the apps: .NET 4.8 only if a Net48 app exists (`RequireDotNet48` overrides), Hosting Bundle only if an AspNetCore app exists (`AspNetCoreHostingBundleInstaller`, falls back to `DotNet8HostingBundleInstaller`), URL Rewrite unless `RequireUrlRewrite: false`.

## DLP Server Step (`installer.config.json` → `Dlp`, sample `samples/dlp-server.installer.config.json`)
Shown only when the `Dlp` section exists (`UI/Pages/DlpSettingsPageControl.cs`, `Services/DlpConfigurator.cs`). Install step "DLP Server Settings & Database Bootstrap" runs after IIS and before the services:
1. Data protection certificate (encrypts the key ring that protects tenant signing keys): the given thumbprint, else the newest valid `CN=DLP Data Protection` in `LocalMachine\My`, else a new RSA-3072 CNG certificate (20 years) with a PFX backup in `<Root>\Backup` (Administrators/SYSTEM only; move it offline).
2. Read access on its private key for the DLP app pools (or the custom service account).
3. SHA-256 SPKI pin of the SSL certificate (when "pin" is ticked), computed by a small DER reader (net48 has no `ExportSubjectPublicKeyInfo`).
4. Creates the log upload folder (`Dlp.LogUploadPath`, default `<Root>\LogUploads`, or a UNC share) with modify rights for the app pools / service account.
5. Writes `DataProtection:Certificate`, `AgentEndpoint:PublicUrl` / `TlsPins`, `Bootstrap:Mode` into the Admin/Agent `appsettings.json`; `Storage:LogUploads` and `TenantKeys` (HSM via `Dlp.TenantKeyStore=Cng`) into Admin, Agent and Worker; `AgentSecurity:TrustedProxies` into the Agent; IIS `maxAllowedContentLength` into the Agent `web.config`.
6. Runs `Dlp.Api.Admin.exe --bootstrap-only` with `Bootstrap__*` environment variables: EF migrations, roles, and the first on-prem tenant + admin (or SaaS platform operator). The password exists only in that process's environment. On update with an empty password it only migrates.
7. Optional on-prem Windows sign-in: installs IIS Windows Authentication, enables it next to Anonymous on the Admin site, and writes `WindowsAuth` (members of the given AD group become SuperAdmin).
8. Recycles the app pools so the sites pick up the new settings.

Payload layout for the sample: `Payloads\Dlp.Api.Admin`, `Payloads\Dlp.Api.Agent`, `Payloads\Dlp.Worker` (folders or zips of `dotnet publish -c Release -r win-x64`), and `Prerequisites\dotnet-hosting-10.0-win.exe`.

## Supported Placeholder Tokens (`Services/ConfigUpdater.cs`)
Supported in `web.config`, `appsettings.json`, `*.exe.config`, and `Payloads\Database\*.sql`:
- `TO_BE_REPLACED_SERVER`
- `TO_BE_REPLACED_PORT`
- `TO_BE_REPLACED_DB`
- `TO_BE_REPLACED_AUTH` (`Integrated Security=True;` or `User ID=...;Password=...;`)
- `TO_BE_REPLACED_USER` / `TO_BE_REPLACED_PASSWORD`
- `TO_BE_REPLACED_LOGS_PATH` / `TO_BE_REPLACED_UPGRADE_PATH`
- `TO_BE_REPLACED_{Key}_PORT` per web app (e.g. `TO_BE_REPLACED_AtharAPI_PORT`, `TO_BE_REPLACED_DlpAgent_PORT`)
- Tokens are replaced longest first, so a token that prefixes another never breaks it.

## Build & Test
```powershell
dotnet test SetupApplication.sln -c Release
```
- Requires **DevExpress 26.1.6** NuGet packages and **.NET Framework 4.8 Targeting Pack**.
- 50 unit tests in `tests/SetupWizard.Tests` (`SetupWizardTests.cs`, `DlpConfiguratorTests.cs`).
- On Linux (no Windows): `dotnet build` works; run the tests with mono + `xunit.runner.console` (`mono xunit.console.exe SetupWizard.Tests.dll -noshadow`). Four tests assert Windows paths (`D:\inetpub`) and only pass on Windows.
