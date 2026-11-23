# SampleNet48WindowsService

A .NET Framework 4.8 (`net48`) Windows Service that connects to SQL Server using `System.Data.SqlClient` and periodically writes heartbeat records to `dbo.ServiceLogs`.

## Configuration

Edit `App.config` (or `SampleNet48WindowsService.exe.config` after build):

- `DefaultConnection`: SQL Server connection string (defaults to `.\SQLEXPRESS`, database `SampleWindowsServiceDb`, Windows Authentication).
- `PollIntervalSeconds`: Interval between database heartbeat writes (default `10`).
- `AutoCreateDatabase`: Automatically creates the database and `dbo.ServiceLogs` table on startup if missing (default `true`).

> **Note:** When running as a Windows Service under `LocalSystem`, ensure `NT AUTHORITY\SYSTEM` has login/permissions in SQL Server, or configure the service account / SQL Authentication in `DefaultConnection`.

## Running Locally (Console Mode)

Run interactively for debugging:

```powershell
.\SampleNet48WindowsService.exe --console
```

Run a single database connectivity check and exit:

```powershell
.\SampleNet48WindowsService.exe --run-once
```

## Installing as a Windows Service (Run PowerShell as Administrator)

Using `sc.exe`:

```powershell
sc.exe create SampleNet48WindowsService binPath= "E:\SetupApplication\src\SampleNet48WindowsService\bin\Release\net48\SampleNet48WindowsService.exe" start= auto
sc.exe start SampleNet48WindowsService
```

Or using .NET Framework `InstallUtil.exe`:

```powershell
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\InstallUtil.exe "E:\SetupApplication\src\SampleNet48WindowsService\bin\Release\net48\SampleNet48WindowsService.exe"
Start-Service SampleNet48WindowsService
```

## Uninstalling

```powershell
Stop-Service SampleNet48WindowsService -ErrorAction SilentlyContinue
sc.exe delete SampleNet48WindowsService
```
