using System;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using SetupWizard.Models;

namespace SetupWizard.Services
{
    public class WindowsServiceManager
    {
        public async Task GrantLogOnAsServiceRightAsync(
            string accountName,
            Action<string> log,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(accountName))
                return;

            log($"Ensuring 'Log on as a service' right (SeServiceLogonRight) for '{accountName}'...");
            string safeAccount = accountName.Replace("'", "''");
            string psScript = $@"
$ErrorActionPreference = 'Stop'
$account = '{safeAccount}'
$ntAccount = New-Object System.Security.Principal.NTAccount($account)
$sid = $ntAccount.Translate([System.Security.Principal.SecurityIdentifier]).Value

$tmpInf = Join-Path $env:TEMP ""secpol_$([guid]::NewGuid().ToString('N')).inf""
$tmpDb  = Join-Path $env:TEMP ""secpol_$([guid]::NewGuid().ToString('N')).sdb""
try {{
    secedit /export /cfg $tmpInf | Out-Null
    $content = Get-Content $tmpInf -Raw
    if ($content -match '(?m)^SeServiceLogonRight\s*=\s*(.*)$') {{
        $existing = $matches[1].Trim()
        if ($existing -notlike ""*$sid*"") {{
            $updated = if ([string]::IsNullOrWhiteSpace($existing)) {{ ""*$sid"" }} else {{ ""$existing,*$sid"" }}
            $content = $content -replace '(?m)^SeServiceLogonRight\s*=\s*.*$', ""SeServiceLogonRight = $updated""
        }}
    }} else {{
        $content = $content -replace '\[Privilege Rights\]', ""[Privilege Rights]`r`nSeServiceLogonRight = *$sid""
    }}
    Set-Content -Path $tmpInf -Value $content -Encoding Unicode
    secedit /configure /db $tmpDb /cfg $tmpInf /areas USER_RIGHTS | Out-Null
    Write-Output ""Granted SeServiceLogonRight to $account ($sid).""
}} finally {{
    Remove-Item $tmpInf, $tmpDb -Force -ErrorAction SilentlyContinue
}}
";
            var res = await ProcessRunner.RunPowerShellAsync(psScript, log, cancellationToken).ConfigureAwait(false);
            if (res.ExitCode != 0)
            {
                log($"[WARN] Could not grant SeServiceLogonRight automatically (ExitCode={res.ExitCode}). Ensure '{accountName}' has Log on as a service rights.");
            }
        }

        public async Task InstallOrUpdateServiceAsync(
            WindowsServiceConfig serviceConfig,
            string targetDirectory,
            string serviceAccountUser,
            string serviceAccountPassword,
            Action<string> log,
            CancellationToken cancellationToken = default)
        {
            string exePath = Path.Combine(targetDirectory, serviceConfig.ExecutableName);
            if (!File.Exists(exePath))
            {
                log($"[WARN] Service executable not found at '{exePath}'. Skipping Windows Service registration for '{serviceConfig.ServiceName}' (place your published service executable in Payloads\\{serviceConfig.PayloadName}).");
                return;
            }

            // 1. Stop and delete existing service if present
            bool exists = ServiceController.GetServices()
                .Any(s => string.Equals(s.ServiceName, serviceConfig.ServiceName, StringComparison.OrdinalIgnoreCase));

            if (exists)
            {
                log($"Existing Windows Service '{serviceConfig.ServiceName}' detected. Stopping and replacing...");
                await StopServiceIfRunningAsync(serviceConfig.ServiceName, log).ConfigureAwait(false);
                await ProcessRunner.RunAsync("sc.exe", $"delete \"{serviceConfig.ServiceName}\"", log, cancellationToken).ConfigureAwait(false);
                await Task.Delay(1500, cancellationToken).ConfigureAwait(false);
            }

            // 2. Create service
            string createArgs = $"create \"{serviceConfig.ServiceName}\" binPath= \"\\\"{exePath}\\\"\" DisplayName= \"{serviceConfig.DisplayName}\" start= auto";
            if (!string.IsNullOrWhiteSpace(serviceAccountUser))
            {
                createArgs += $" obj= \"{serviceAccountUser}\" password= \"{serviceAccountPassword ?? string.Empty}\"";
            }

            log($"Installing Windows Service '{serviceConfig.ServiceName}' ({exePath})...");
            var createRes = await ProcessRunner.RunAsync("sc.exe", createArgs, log, cancellationToken).ConfigureAwait(false);
            if (createRes.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Failed to create Windows Service '{serviceConfig.ServiceName}' (ExitCode={createRes.ExitCode}).");
            }

            // 3. Description & failure recovery
            if (!string.IsNullOrWhiteSpace(serviceConfig.Description))
            {
                await ProcessRunner.RunAsync(
                    "sc.exe",
                    $"description \"{serviceConfig.ServiceName}\" \"{serviceConfig.Description}\"",
                    log,
                    cancellationToken).ConfigureAwait(false);
            }

            await ProcessRunner.RunAsync(
                "sc.exe",
                $"failure \"{serviceConfig.ServiceName}\" reset= 86400 actions= restart/60000/restart/60000/restart/60000",
                log,
                cancellationToken).ConfigureAwait(false);

            // 4. Start service if configured
            if (serviceConfig.StartAfterInstall)
            {
                log($"Starting Windows Service '{serviceConfig.ServiceName}'...");
                var startRes = await ProcessRunner.RunAsync("sc.exe", $"start \"{serviceConfig.ServiceName}\"", log, cancellationToken).ConfigureAwait(false);
                if (startRes.ExitCode != 0)
                {
                    log($"[WARN] Service '{serviceConfig.ServiceName}' was installed but failed to start immediately (ExitCode={startRes.ExitCode}).");
                }
            }
            else
            {
                log($"Windows Service '{serviceConfig.ServiceName}' installed successfully (StartAfterInstall=false).");
            }
        }

        public async Task StopAndRemoveServiceAsync(
            string serviceName,
            Action<string> log,
            CancellationToken cancellationToken = default)
        {
            bool exists = ServiceController.GetServices()
                .Any(s => string.Equals(s.ServiceName, serviceName, StringComparison.OrdinalIgnoreCase));

            if (!exists)
            {
                log($"Windows Service '{serviceName}' is not installed. Skipping.");
                return;
            }

            log($"Stopping and removing Windows Service '{serviceName}'...");
            await StopServiceIfRunningAsync(serviceName, log).ConfigureAwait(false);
            var delRes = await ProcessRunner.RunAsync("sc.exe", $"delete \"{serviceName}\"", log, cancellationToken).ConfigureAwait(false);
            if (delRes.ExitCode != 0 && delRes.ExitCode != 1060)
            {
                log($"[WARN] sc.exe delete '{serviceName}' exited with code {delRes.ExitCode}.");
            }
            else
            {
                log($"Windows Service '{serviceName}' removed.");
            }
            await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
        }

        public Task StopServiceIfExistsAsync(string serviceName, Action<string> log)
        {
            bool exists = ServiceController.GetServices()
                .Any(s => string.Equals(s.ServiceName, serviceName, StringComparison.OrdinalIgnoreCase));
            if (!exists)
                return Task.CompletedTask;

            log($"Stopping Windows Service '{serviceName}' before update...");
            return StopServiceIfRunningAsync(serviceName, log);
        }

        private static Task StopServiceIfRunningAsync(string serviceName, Action<string> log)
        {
            return Task.Run(() =>
            {
                try
                {
                    using (var sc = new ServiceController(serviceName))
                    {
                        if (sc.Status != ServiceControllerStatus.Stopped && sc.Status != ServiceControllerStatus.StopPending)
                        {
                            sc.Stop();
                        }
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                    }
                }
                catch (Exception ex)
                {
                    log($"[WARN] Could not cleanly stop service '{serviceName}': {ex.Message}");
                }
            });
        }
    }
}
