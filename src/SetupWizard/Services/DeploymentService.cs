using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;

namespace SetupWizard.Services
{
    public class DeploymentService
    {
        public async Task DeployPayloadAsync(
            string payloadsDir,
            string payloadName,
            string targetDirectory,
            Action<string> log,
            CancellationToken cancellationToken = default)
        {
            string sourceFolder = Path.Combine(payloadsDir, payloadName);
            string sourceZip = Path.Combine(payloadsDir, payloadName + ".zip");

            if (!Directory.Exists(sourceFolder) && !File.Exists(sourceZip))
            {
                throw new FileNotFoundException(
                    $"Payload '{payloadName}' not found as folder ({sourceFolder}) or archive ({sourceZip}).");
            }

            Directory.CreateDirectory(targetDirectory);

            if (Directory.Exists(sourceFolder))
            {
                log($"Copying '{payloadName}' from {sourceFolder} to {targetDirectory}...");
                await Task.Run(() => CopyDirectoryRecursive(sourceFolder, targetDirectory, cancellationToken), cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                log($"Extracting '{payloadName}.zip' to {targetDirectory}...");
                await Task.Run(() => ExtractZipOverwrite(sourceZip, targetDirectory, cancellationToken), cancellationToken)
                    .ConfigureAwait(false);
            }

            log($"Payload '{payloadName}' deployed to {targetDirectory}.");
        }

        /// <summary>
        /// Creates a timestamped backup copy of an existing component folder inside
        /// &lt;UpgradeFiles&gt;\Backups\&lt;componentName&gt;_v&lt;oldVersion&gt;_&lt;timestamp&gt;\ before an update overwrites it.
        /// </summary>
        public async Task<string> BackupDirectoryAsync(
            string sourceDir,
            string upgradeFilesRoot,
            string componentName,
            string oldVersion,
            Action<string> log,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
                return null;

            string safeVer = string.IsNullOrWhiteSpace(oldVersion) ? "unknown" : oldVersion.Trim();
            string backupFolderName = $"{componentName}_v{safeVer}_{DateTime.Now:yyyyMMdd_HHmmss}";
            string backupDest = Path.Combine(upgradeFilesRoot, "Backups", backupFolderName);

            log($"Backing up existing '{componentName}' (v{safeVer}) to {backupDest}...");
            await Task.Run(() => CopyDirectoryRecursive(sourceDir, backupDest, cancellationToken), cancellationToken)
                .ConfigureAwait(false);

            return backupDest;
        }

        /// <summary>
        /// Restores a previously backed-up component directory back to its target location during rollback.
        /// </summary>
        public async Task RestoreBackupAsync(
            string backupDir,
            string targetDir,
            Action<string> log,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(backupDir) || !Directory.Exists(backupDir))
                return;

            log($"Restoring backup from {backupDir} -> {targetDir}...");
            await Task.Run(() =>
            {
                if (Directory.Exists(targetDir))
                {
                    try
                    {
                        Directory.Delete(targetDir, recursive: true);
                    }
                    catch
                    {
                        // Fall back to overwrite copy if any file handle lingers
                    }
                }
                CopyDirectoryRecursive(backupDir, targetDir, cancellationToken);
            }, cancellationToken).ConfigureAwait(false);

            log($"Restored {targetDir} from backup.");
        }

        public async Task GrantIisPermissionsAsync(
            string targetDirectory,
            Action<string> log,
            CancellationToken cancellationToken = default,
            string additionalServiceAccount = null,
            bool grantModify = false)
        {
            string rights = grantModify ? "M" : "RX";
            log($"Granting IIS_IUSRS ({rights}) permissions on {targetDirectory}...");
            var res = await ProcessRunner.RunAsync(
                "icacls.exe",
                $"\"{targetDirectory}\" /grant \"IIS_IUSRS:(OI)(CI){rights}\" /T /C /Q",
                log,
                cancellationToken).ConfigureAwait(false);

            if (res.ExitCode != 0)
            {
                log($"[WARN] icacls returned exit code {res.ExitCode} for IIS_IUSRS on {targetDirectory}.");
            }

            if (!string.IsNullOrWhiteSpace(additionalServiceAccount))
            {
                log($"Granting '{additionalServiceAccount}' ({rights}) permissions on {targetDirectory}...");
                var svcRes = await ProcessRunner.RunAsync(
                    "icacls.exe",
                    $"\"{targetDirectory}\" /grant \"{additionalServiceAccount}:(OI)(CI){rights}\" /T /C /Q",
                    log,
                    cancellationToken).ConfigureAwait(false);

                if (svcRes.ExitCode != 0)
                {
                    log($"[WARN] icacls returned exit code {svcRes.ExitCode} for '{additionalServiceAccount}' on {targetDirectory}.");
                }
            }
        }

        public async Task EnsureSupportFoldersAsync(
            string logsFolderPath,
            string upgradeFolderPath,
            string serviceAccountUser,
            Action<string> log,
            CancellationToken cancellationToken = default)
        {
            Directory.CreateDirectory(logsFolderPath);
            log($"Created/verified Logs folder: {logsFolderPath}");
            await GrantIisPermissionsAsync(logsFolderPath, log, cancellationToken, serviceAccountUser, grantModify: true).ConfigureAwait(false);

            Directory.CreateDirectory(upgradeFolderPath);
            log($"Created/verified Upgrade Files folder: {upgradeFolderPath}");
            await GrantIisPermissionsAsync(upgradeFolderPath, log, cancellationToken, serviceAccountUser, grantModify: true).ConfigureAwait(false);
        }

        private static void CopyDirectoryRecursive(string sourceDir, string destDir, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(destDir);

            foreach (string file in Directory.GetFiles(sourceDir))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string destFile = Path.Combine(destDir, Path.GetFileName(file));
                File.Copy(file, destFile, overwrite: true);
            }

            foreach (string subDir in Directory.GetDirectories(sourceDir))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string destSubDir = Path.Combine(destDir, Path.GetFileName(subDir));
                CopyDirectoryRecursive(subDir, destSubDir, cancellationToken);
            }
        }

        private static void ExtractZipOverwrite(string zipPath, string destDir, CancellationToken cancellationToken)
        {
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string destinationPath = Path.GetFullPath(Path.Combine(destDir, entry.FullName));
                    string normalizedDestDir = Path.GetFullPath(destDir);
                    if (!normalizedDestDir.EndsWith(Path.DirectorySeparatorChar.ToString()))
                    {
                        normalizedDestDir += Path.DirectorySeparatorChar;
                    }

                    if (!destinationPath.StartsWith(normalizedDestDir, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new IOException($"Zip entry '{entry.FullName}' attempted path traversal.");
                    }

                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(destinationPath);
                    }
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath));
                        entry.ExtractToFile(destinationPath, overwrite: true);
                    }
                }
            }
        }
    }
}
