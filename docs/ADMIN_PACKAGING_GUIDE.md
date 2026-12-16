# SetupWizard — Admin & Release Packaging Guide

This guide is for **Release Engineers / Administrators** who build `SetupWizard.exe`, assemble the offline deployment bundle (`Payloads\` + `Prerequisites\`), configure `installer.config.json`, and ship new versions or incremental patches.

---

## 1. Prerequisites for Building SetupWizard

On the build machine:
- **Windows 10 / 11 or Windows Server** (64-bit)
- **.NET SDK** (for `dotnet build` / `dotnet test`)
- **.NET Framework 4.8 Targeting Pack**
- **DevExpress WinForms v26.1.6** NuGet packages (configured in your NuGet feed / local cache)

Build & run automated tests:
```powershell
dotnet test SetupApplication.sln -c Release
```
The compiled executable and runtime dependencies are output to:
```text
src\SetupWizard\bin\Release\net48\
```

---

## 2. Offline Release Bundle Structure

Distribute the entire `Release\net48\` folder (or zip/ISO of it) with the following layout:

```text
SetupWizard_Release_vX.Y.Z\
├── SetupWizard.exe
├── SetupWizard.exe.config
├── installer.config.json          <-- Release manifest & component versions
├── *.dll                          <-- DevExpress & runtime assemblies
├── Prerequisites\
│   ├── ndp48-x86-x64-allos-enu.exe        (optional if .NET 4.8 is already on target OS)
│   ├── rewrite_amd64_en-US.msi            (IIS URL Rewrite Module 2.1)
│   └── dotnet-hosting-8.0-win.exe         (.NET Core Hosting Bundle — or newer e.g. 9.0)
└── Payloads\
    ├── AtharAdminPortal\                  (or AtharAdminPortal.zip)  [.NET Framework 4.8 Web App]
    │   └── web.config
    ├── AtharAPI\                          (or AtharAPI.zip)          [.NET Core Web App]
    │   └── appsettings.json
    ├── AtharBEService\                    (or AtharBEService.zip)    [.NET 4.8 Windows Service]
    │   ├── AtharBEService.exe
    │   └── AtharBEService.exe.config
    ├── AtharCleanupService\               (or AtharCleanupService.zip) [.NET 4.8 Windows Service]
    │   ├── AtharCleanupService.exe
    │   └── AtharCleanupService.exe.config
    └── Database\
        ├── V1.0.0__init.sql
        └── V1.1.0__add_tables.sql         (ordered alphabetically; tracked in __SetupWizardMigrations)
```

> **Tip:** Each payload inside `Payloads\` can be either an **unpacked folder** (e.g. `Payloads\AtharAPI\`) or a **ZIP archive** (e.g. `Payloads\AtharAPI.zip`).

---

## 3. Preparing Configuration Files (Placeholder Tokens)

`SetupWizard` uses **hybrid configuration patching** (`Services/ConfigUpdater.cs`). You can place tokens anywhere in `web.config`, `appsettings.json`, `*.exe.config`, and `Payloads\Database\*.sql`:

| Token | Replaced With |
|---|---|
| `TO_BE_REPLACED_SERVER` | SQL Server host/IP entered by operator |
| `TO_BE_REPLACED_PORT` | SQL Server port (e.g. `1433`, `62222`) |
| `TO_BE_REPLACED_DB` | Target database name |
| `TO_BE_REPLACED_AUTH` | `Integrated Security=True;` (Windows Auth) or `User ID=...;Password=...;` (SQL Auth) |
| `TO_BE_REPLACED_USER` | SQL username (empty when Windows Auth is used) |
| `TO_BE_REPLACED_PASSWORD` | SQL password (empty when Windows Auth is used) |
| `TO_BE_REPLACED_LOGS_PATH` | `<Drive>\<RootFolder>\Logs` (auto-escaped for JSON) |
| `TO_BE_REPLACED_UPGRADE_PATH` | `<Drive>\<RootFolder>\UpgradeFiles` (auto-escaped for JSON) |
| `TO_BE_REPLACED_AtharAdminPortal_PORT` | Portal HTTPS port (default `443`) |
| `TO_BE_REPLACED_AtharAPI_PORT` | API HTTPS port (default `440`) |

- If a config file does **not** contain DB tokens, `SetupWizard` automatically falls back to structured XML/JSON patching of `<connectionStrings>` / `"ConnectionStrings"` matching `ConnectionStringNames` in `installer.config.json`.
- For `AtharAdminPortal\web.config`, `SetupWizard` automatically generates and writes a static 512-bit `HMACSHA256` / 256-bit `AES` `<machineKey>` on fresh install and **preserves** the existing `<machineKey>` during updates.

---

## 4. Configuring `installer.config.json` & Semantic Versioning

Use **Semantic Versioning** (`Major.Minor.Patch`, e.g., `1.2.0`) for both `ProductVersion` and every individual component:

```json
{
  "ProductName": "Athar Enterprise Suite",
  "ProductVersion": "1.1.0",
  "DefaultRootFolder": "EnterpriseWebSuite",
  "IisRootFolderName": "inetpub",
  "IisWwwRootFolderName": "wwwroot",
  "LogsFolderName": "Logs",
  "UpgradeFolderName": "UpgradeFiles",
  "AtharAdminPortal": {
    "DisplayName": ".NET Framework 4.8 Web Application",
    "Version": "1.0.0",
    "SiteName": "AtharAdminPortalWebSite",
    "AppPoolName": "AtharAdminPortalPool",
    "SubFolder": "AtharAdminPortal",
    "PayloadName": "AtharAdminPortal",
    "Port": 443,
    "UseHttps": true,
    "ConnectionStringNames": [ "DefaultConnection" ]
  },
  "AtharAPI": {
    "DisplayName": ".NET Core 8 Web Application",
    "Version": "1.1.0",
    "SiteName": "AtharAPIWebSite",
    "AppPoolName": "AtharAPIPool",
    "SubFolder": "AtharAPI",
    "PayloadName": "AtharAPI",
    "Port": 440,
    "UseHttps": true,
    "ConnectionStringNames": [ "DefaultConnection" ]
  },
  "WindowsServices": [
    {
      "ServiceName": "AtharBEService",
      "Version": "1.0.0",
      "DisplayName": "Athar BE Service",
      "Description": "Athar BE Windows Service.",
      "SubFolder": "Services\\AtharBEService",
      "PayloadName": "AtharBEService",
      "ExecutableName": "AtharBEService.exe",
      "StartAfterInstall": false,
      "ConnectionStringNames": [ "DefaultConnection" ]
    },
    {
      "ServiceName": "AtharCleanupService",
      "Version": "1.0.0",
      "DisplayName": "Athar Cleanup Service",
      "Description": "Athar Cleanup Windows Service.",
      "SubFolder": "Services\\AtharCleanupService",
      "PayloadName": "AtharCleanupService",
      "ExecutableName": "AtharCleanupService.exe",
      "StartAfterInstall": false,
      "ConnectionStringNames": [ "DefaultConnection" ]
    }
  ],
  "DatabaseScripts": {
    "Version": "1.1.0",
    "FolderName": "Database",
    "TrackMigrationsTable": "__SetupWizardMigrations",
    "Scripts": [],
    "CreateDatabaseIfMissing": true
  },
  "Prerequisites": {
    "FolderName": "Prerequisites",
    "DotNetCoreMinVersion": "8.0.0",
    "DotNet48Installer": "ndp48-x86-x64-allos-enu.exe",
    "UrlRewriteInstaller": "rewrite_amd64_en-US.msi",
    "DotNet8HostingBundleInstaller": "dotnet-hosting-8.0-win.exe"
  }
}
```

---

### 4.1 Web Apps as a List and the DLP Server Bundle
`installer.config.json` may list any number of IIS sites under `WebApps` (see `HANDOFF.md` for every field). Without `WebApps` the legacy `AtharAdminPortal` + `AtharAPI` pair is used unchanged.

For the DLP server, start from `samples/dlp-server.installer.config.json`:

```text
Payloads\Dlp.Api.Admin\      dotnet publish src/Dlp.Api.Admin -c Release -r win-x64   (control panel + Admin API)
Payloads\Dlp.Api.Agent\      dotnet publish src/Dlp.Api.Agent -c Release -r win-x64   (device API, mTLS + SignalR)
Payloads\Dlp.Worker\         dotnet publish src/Dlp.Worker -c Release -r win-x64      (Windows service)
Prerequisites\dotnet-hosting-10.0-win.exe                                              (ASP.NET Core 10 Hosting Bundle)
```

The `Dlp` section adds the "DLP Server Settings" page (on-prem tenant + admin, or SaaS platform operator; agent host name and TLS pin; data protection certificate). Database migrations and the first accounts are applied by `Dlp.Api.Admin.exe --bootstrap-only`, so no SQL scripts are needed. Keep the PFX backup written to `<Root>\Backup` offline: without that certificate the tenant signing keys in the database cannot be decrypted.

Scale-out and storage settings (all in the `Dlp` section, written to every DLP host's `appsettings.json`):

| Key | Effect |
|---|---|
| `LogUploadPath` | Folder for device log uploads. Empty = `<Root>\LogUploads`. With several servers use the same UNC share on each; the wizard grants the app pools / service account modify rights (on a share it only warns if it can't) |
| `LogUploadMaxMegabytes` | Upload limit (default 50); also raises IIS `maxAllowedContentLength` in the Agent site's `web.config` |
| `TrustedProxies` | Load balancer / ARR addresses (IP or CIDR) that terminate TLS and forward the device certificate. Non-empty turns on forwarded-certificate trust for those addresses only |
| `TenantKeyStore`, `CngProvider` | `Cng` + the HSM vendor's KSP name keeps new tenant keys in the HSM (install the vendor client on every server first) |

## 5. How to Release Updates (Zero Recompilation Needed)

You **do not need to recompile `SetupWizard.exe`** when shipping updates to your applications, services, database, or `.NET Core` runtime. Simply update the bundle folder:

### Scenario A — Updating One Web App (e.g., `AtharAPI` only)
1. Replace `Payloads\AtharAPI\` (or `AtharAPI.zip`) with the new published output.
2. In `installer.config.json`, bump `"AtharAPI": { "Version": "1.1.0" }` and `"ProductVersion": "1.1.0"`.
3. When run on an existing server, SetupWizard will **auto-check only `AtharAPI`**, back up v1.0.0 to `UpgradeFiles\Backups\`, stop only `AtharAPIPool`, deploy, and restart it without touching `AtharAdminPortal` or the Windows Services.

### Scenario B — Updating a Windows Service (e.g., `AtharBEService`)
1. Replace `Payloads\AtharBEService\` with the new service binaries.
2. Bump `"Version"` for `AtharBEService` in `installer.config.json` (and `ProductVersion`).

### Scenario C — Adding a Database Migration
1. Name scripts sequentially with a version prefix so alphabetical order equals execution order:
   - `V1.0.0__init.sql`
   - `V1.1.0__add_audit_columns.sql`
   - `V1.2.0__add_indexes.sql`
2. Leave `"Scripts": []` in `installer.config.json` to auto-discover all `*.sql` files in `Payloads\Database\` (or list them explicitly in order).
3. Bump `"DatabaseScripts": { "Version": "1.1.0" }`.
4. `SetupWizard` records each applied script + SHA-256 checksum in `dbo.__SetupWizardMigrations` and automatically skips already-applied scripts on updates.

### Scenario D — Upgrading `.NET Core` (e.g., `.NET 8.0.34` → `.NET 9.0` or newer patch)
1. Download the offline Windows Hosting Bundle installer (e.g., `dotnet-hosting-9.0.0-win.exe`) and place it in `Prerequisites\`.
2. In `installer.config.json`, update:
   ```json
   "Prerequisites": {
     "DotNetCoreMinVersion": "9.0.0",
     "DotNet8HostingBundleInstaller": "dotnet-hosting-9.0.0-win.exe"
   }
   ```
3. On target servers, SetupWizard detects that the installed runtime is below `9.0.0`, auto-checks `.NET Core Hosting Bundle`, installs it silently, and restarts IIS (`WAS`/`W3SVC`).

---

## 6. Packaging Into a Single Standalone `.exe` Installer

To distribute the entire suite (`SetupWizard.exe`, DevExpress DLLs, `installer.config.json`, `Prerequisites\`, and `Payloads\`) as **one standalone `.exe` file**, run:

```powershell
.\scripts\Build-SingleFileInstaller.ps1
```

- Output: `dist\<ProductName>_Setup_v<ProductVersion>.exe` (e.g., `dist\EnterpriseWebSuite_Setup_v1.0.0.exe`).
- **Zero-Recompile Repacking**: After updating `Payloads\`, `Prerequisites\`, or `installer.config.json` in `src\SetupWizard\bin\Release\net48\`, re-pack without recompiling C# code:
  ```powershell
  .\scripts\Build-SingleFileInstaller.ps1 -SkipBuild
  ```
- When launched on a target server, the single `.exe` displays an extraction progress bar, unpacks to `%TEMP%`, launches `SetupWizard.exe` (saving `SetupLogs\` right next to the single `.exe`), and automatically cleans up `%TEMP%` on exit.

---

## 7. Release Checklist

- [ ] Run `dotnet test SetupApplication.sln -c Release` (all tests passing).
- [ ] Verify all payloads exist in `Payloads\` (`AtharAdminPortal`, `AtharAPI`, `AtharBEService`, `AtharCleanupService`, `Database\*.sql`).
- [ ] Verify offline installers exist in `Prerequisites\` (`rewrite_amd64_en-US.msi`, `dotnet-hosting-*-win.exe`, and `ndp48-*.exe` if needed).
- [ ] Bump `ProductVersion` and changed component `Version` fields in `installer.config.json`.
- [ ] Test a fresh install and an incremental update on a staging VM and inspect `SetupLogs\setup_*_SUCCESS.log`.
