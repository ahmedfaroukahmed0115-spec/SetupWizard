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

## Supported Placeholder Tokens (`Services/ConfigUpdater.cs`)
Supported in `web.config`, `appsettings.json`, `*.exe.config`, and `Payloads\Database\*.sql`:
- `TO_BE_REPLACED_SERVER`
- `TO_BE_REPLACED_PORT`
- `TO_BE_REPLACED_DB`
- `TO_BE_REPLACED_AUTH` (`Integrated Security=True;` or `User ID=...;Password=...;`)
- `TO_BE_REPLACED_USER` / `TO_BE_REPLACED_PASSWORD`
- `TO_BE_REPLACED_LOGS_PATH` / `TO_BE_REPLACED_UPGRADE_PATH`
- `TO_BE_REPLACED_NET48_PORT` / `TO_BE_REPLACED_NET8_PORT`

## Build & Test
```powershell
dotnet test SetupApplication.sln -c Release
```
- Requires **DevExpress 26.1.6** NuGet packages and **.NET Framework 4.8 Targeting Pack**.
- Currently **10/10 unit tests passing** in `tests/SetupWizard.Tests/SetupWizardTests.cs`.
