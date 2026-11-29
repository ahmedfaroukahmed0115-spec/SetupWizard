# SetupWizard — User & Deployment Guide

This guide is for **System Administrators / Deployment Engineers** installing, updating, or uninstalling the **Athar Enterprise Suite** (`AtharAdminPortal`, `AtharAPI`, `AtharBEService`, `AtharCleanupService`, and Database) on a Windows server using `SetupWizard.exe`.

---

## 1. Before You Begin

Ensure the target server meets the following requirements:
- **64-bit Windows Server** (2016 / 2019 / 2022) or Windows 10/11 Pro/Enterprise.
- **Local Administrator** privileges (SetupWizard automatically requests UAC elevation).
- **SQL Server** instance reachable from the target server (local or remote), with either:
  - SQL Server Authentication credentials (`sa` or a login with `db_owner` / `CREATE DATABASE` rights), **or**
  - A Windows Domain Service Account (`DOMAIN\svc_account` + password) if using Windows Authentication.
- **HTTPS Ports**: Ensure TCP ports **443** (`.NET 4.8` Portal) and **440** (`.NET Core` API) are available.
- **Offline Package**: Copy the complete release folder (containing `SetupWizard.exe`, `installer.config.json`, `Payloads\`, and `Prerequisites\`) to a local folder on the server.

---

## 2. Fresh Installation (Step-by-Step)

Double-click **`SetupWizard.exe`** (approve the Administrator UAC prompt).

### Step 1 of 6 — Pre-flight & Connectivity Check
- Automatically verifies:
  - Administrator privileges & 64-bit OS
  - Active network interfaces
  - TCP reachability to SQL Server (you can enter your SQL host & port and click **Run Checks**)
  - Port availability for HTTPS `443` and `440`
  - Presence of offline `Payloads\` and `Prerequisites\` folders
- Resolve any **Failed** (red) items before clicking **Next**. (**Warning** items in orange are informational and do not block setup.)

### Step 2 of 6 — System Prerequisites
- Scans for:
  - IIS + ASP.NET 4.8 Windows Features
  - .NET Framework 4.8
  - IIS URL Rewrite Module 2.1
  - .NET Core Hosting Bundle (minimum version defined in `installer.config.json`)
- Any component shown as **Missing (Will Install)** will be installed silently from `Prerequisites\` during Step 6. Click **Next**.

### Step 3 of 6 — Select Installation Drive
- Choose the **Target Drive** from the dropdown list (click **Refresh Drives** if you mounted a new disk).
- Enter the **Installation Root Folder** name (e.g., `EnterpriseWebSuite` or `Athar`).
- Verify the live deployment path preview:
  - **IIS WWW Root Folder**: `<Drive>\inetpub\wwwroot`
  - **.NET Framework 4.8 App (Port 443)**: `<Drive>\inetpub\wwwroot\AtharAdminPortal`
  - **.NET Core App (Port 440)**: `<Drive>\inetpub\wwwroot\AtharAPI`
  - **Logs Folder**: `<Drive>\<Root>\Logs` *(also exposed as `/ffimages` virtual directory in IIS)*
  - **Upgrade Files Folder**: `<Drive>\<Root>\UpgradeFiles`
  - **Windows Services**: `<Drive>\<Root>\Services\AtharBEService` & `AtharCleanupService`
- Click **Next**.

### Step 4 of 6 — Database Configuration
- Enter **SQL Server Host**, **Port** (e.g., `1433` or custom port), and **Database Name**.
- Choose **SQL Server Authentication** (username + password) or **Windows Authentication**:
  - When **Windows Authentication** is selected, enter the **Windows Service Account** (`DOMAIN\username` and password). SetupWizard will automatically grant `SeServiceLogonRight`, assign this account to both IIS Application Pools and both Windows Services, and grant NTFS folder permissions.
- Check **Run Database SQL Scripts** to create/migrate the database schema automatically.
- Click **Test SQL Server Connection** to verify connectivity before clicking **Next**.

### Step 5 of 6 — IIS HTTPS Bindings & SSL Certificate
- Review the website names and HTTPS ports (`443` and `440`).
- Choose SSL Certificate mode:
  - **Auto-generate a Self-Signed SSL Certificate** (5-year validity, trusted locally on the server), **or**
  - **Use an existing SSL Certificate** from `LocalMachine\My` or `WebHosting` (click **Refresh Certificates** if you just imported one).
- Click **Next** to begin installation.

### Step 6 of 6 — Installing & Configuring
SetupWizard runs 7 automated steps with real-time progress and logging:
1. Installs missing prerequisites (IIS, .NET 4.8, URL Rewrite, .NET Core Hosting Bundle).
2. Creates `Logs` & `UpgradeFiles` folders, deploys both web apps into `<Drive>\inetpub\wwwroot\`, deploys both Windows Services, and sets NTFS permissions.
3. Replaces placeholder tokens in `web.config`, `appsettings.json`, and `*.exe.config`, and configures a static `<machineKey>` (`AES` / `HMACSHA256`) for `AtharAdminPortal`.
4. Creates the database (if missing) and executes unapplied SQL migrations (tracked in `dbo.__SetupWizardMigrations`).
5. Moves IIS folders (`wwwroot`, `logs`, `temp`, `history`) to the selected drive, creates both HTTPS websites, binds SSL, adds the `/ffimages` virtual directory pointing to `Logs`, and opens Windows Firewall ports `443` & `440`.
6. Registers the Windows Services (`AtharBEService`, `AtharCleanupService`).
7. Saves the installation receipt (`installed_manifest.json` + Registry) and finalizes the setup log.

### Step 7 — Setup Complete
- Review the summary and click the Quick Launch links to test:
  - `https://localhost:443` (`.NET Framework 4.8` Portal)
  - `https://localhost:440` (`.NET Core` API)
- Click **Open Setup Log File** or **Open Setup Logs Folder** to inspect the full log.

---

## 3. Updating or Repairing an Existing Installation

When you run a newer (or same-version) `SetupWizard.exe` on a server that already has the suite installed, it automatically opens the **Existing Installation Detected** page:

1. Select **Update / Repair**.
2. Review the **Components to Update / Repair** table:
   - Any component with a newer package version is **automatically checked** and marked **`Upgrade Available`**.
   - Up-to-date components are unchecked (you can check any component manually to force a repair/redeploy).
3. Click **Next** through the pre-filled configuration pages (your previous drive, root folder, site names, and DB settings are pre-loaded).
4. During Step 6, SetupWizard will:
   - Stop **only** the selected IIS sites/App Pools and Windows Services.
   - Create a timestamped backup of each updated component inside `<Drive>\<Root>\UpgradeFiles\Backups\`.
   - Deploy and patch only the selected components (preserving `AtharAdminPortal`'s existing static `<machineKey>`).
   - Execute only **new** SQL migration scripts not yet recorded in `dbo.__SetupWizardMigrations`.
   - Upgrade the `.NET Core` Hosting Bundle if selected or below `DotNetCoreMinVersion`.

---

## 4. Uninstalling the Application

1. Run `SetupWizard.exe` on the installed server.
2. On the **Existing Installation Detected** page, select **Uninstall**.
3. *(Optional)* Check **Also delete Logs and UpgradeFiles folders during uninstall** if you want to remove logs and backup files (leave unchecked to preserve them).
4. Click **Next** and confirm the prompt.
5. SetupWizard will stop and remove the Windows Services, remove both IIS websites, SSL bindings, App Pools, and firewall rules, delete deployed application/service folders, and remove the installation receipt.

---

## 5. Logs & Troubleshooting

### Where Setup Logs Are Saved
- **Primary location**: `<SetupWizardFolder>\SetupLogs\` (falls back to `C:\ProgramData\SetupWizard\Logs\` if run from read-only media).
- **Secondary copy**: `<Drive>\<Root>\Logs\` (copied automatically once installation finishes).
- **Filename convention**:
  - `setup_yyyyMMdd_HHmmss_SUCCESS.log` — Completed cleanly.
  - `setup_yyyyMMdd_HHmmss_FAILED.log` — Stopped due to an error; includes exact **Failed Step**, **Reason**, **Next Action**, and full stack trace.
  - `setup_yyyyMMdd_HHmmss_CANCELLED.log` — Cancelled or closed before completion.

### Common Troubleshooting Checks
| Issue | What to Check |
|---|---|
| **Pre-flight Admin check fails** | Right-click `SetupWizard.exe` → **Run as Administrator**. |
| **SQL Connection Test fails** | Verify SQL Server is running, TCP/IP is enabled in SQL Server Configuration Manager, firewall allows the SQL port, and credentials/Windows Service Account have access. |
| **IIS site fails to start on 443 / 440** | Check if another IIS site or process is bound to port 443 or 440 (`netstat -ano \| findstr :443`). |
| **Need to roll back an update** | Previous component binaries are saved in `<Drive>\<Root>\UpgradeFiles\Backups\<Component>_v<OldVersion>_<timestamp>\`. |
| **Check installed component versions** | Open `<Drive>\<Root>\installed_manifest.json` in Notepad. |
