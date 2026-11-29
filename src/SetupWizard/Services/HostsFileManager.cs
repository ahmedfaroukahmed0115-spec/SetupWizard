using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SetupWizard.Services
{
    /// <summary>
    /// Safely reads, updates, restores, and cleans up entries in the Windows hosts file
    /// (C:\Windows\System32\drivers\etc\hosts) for two-server / load-balanced deployments.
    /// </summary>
    public static class HostsFileManager
    {
        private const string ManagedMarker = "# Managed by SetupWizard";

        public static string DefaultHostsFilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "drivers",
            "etc",
            "hosts");

        /// <summary>
        /// Upserts an IP -> hostname mapping in the Windows hosts file and returns the original
        /// file contents (for rollback). If an active mapping for <paramref name="hostName"/> already
        /// exists, it is updated in place; otherwise a new line is appended.
        /// </summary>
        public static string UpsertHostEntry(
            string ipAddress,
            string hostName,
            Action<string> log = null,
            string hostsFilePath = null)
        {
            if (string.IsNullOrWhiteSpace(ipAddress) || string.IsNullOrWhiteSpace(hostName))
                throw new ArgumentException("Both IP address and hostname are required to update the hosts file.");

            string path = string.IsNullOrWhiteSpace(hostsFilePath) ? DefaultHostsFilePath : hostsFilePath;
            string cleanIp = ipAddress.Trim();
            string cleanHost = hostName.Trim();

            string originalContent = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : string.Empty;
            var lines = File.Exists(path)
                ? File.ReadAllLines(path, Encoding.UTF8).ToList()
                : new List<string>();

            string newEntry = $"{cleanIp}\t{cleanHost}\t{ManagedMarker}";
            bool updated = false;

            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i];
                string trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("#", StringComparison.Ordinal))
                    continue;

                // Strip inline comment before splitting tokens
                int commentIdx = trimmed.IndexOf('#');
                string activePart = commentIdx >= 0 ? trimmed.Substring(0, commentIdx).Trim() : trimmed;
                string[] parts = activePart.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

                if (parts.Length >= 2 &&
                    parts.Skip(1).Any(h => string.Equals(h, cleanHost, StringComparison.OrdinalIgnoreCase)))
                {
                    if (parts.Length == 2)
                    {
                        lines[i] = newEntry;
                    }
                    else
                    {
                        // Preserve other host aliases on the same line, remove cleanHost, and append dedicated line below
                        var remainingHosts = parts.Skip(1)
                            .Where(h => !string.Equals(h, cleanHost, StringComparison.OrdinalIgnoreCase))
                            .ToList();
                        lines[i] = $"{parts[0]}\t{string.Join(" ", remainingHosts)}";
                        lines.Insert(i + 1, newEntry);
                    }
                    updated = true;
                    break;
                }
            }

            if (!updated)
            {
                lines.Add(newEntry);
            }

            WriteHostsSafe(path, string.Join(Environment.NewLine, lines) + Environment.NewLine);
            log?.Invoke($"{(updated ? "Updated" : "Added")} hosts file mapping: {cleanIp} -> {cleanHost} ({path}).");
            return originalContent;
        }

        public static void RestoreContent(string originalContent, Action<string> log = null, string hostsFilePath = null)
        {
            string path = string.IsNullOrWhiteSpace(hostsFilePath) ? DefaultHostsFilePath : hostsFilePath;
            WriteHostsSafe(path, originalContent ?? string.Empty);
            log?.Invoke($"Restored Windows hosts file ({path}).");
        }

        public static bool RemoveManagedEntry(string hostName, Action<string> log = null, string hostsFilePath = null)
        {
            if (string.IsNullOrWhiteSpace(hostName))
                return false;

            string path = string.IsNullOrWhiteSpace(hostsFilePath) ? DefaultHostsFilePath : hostsFilePath;
            if (!File.Exists(path))
                return false;

            string cleanHost = hostName.Trim();
            var lines = File.ReadAllLines(path, Encoding.UTF8).ToList();
            int removed = lines.RemoveAll(line =>
                line.IndexOf(ManagedMarker, StringComparison.OrdinalIgnoreCase) >= 0 &&
                line.IndexOf(cleanHost, StringComparison.OrdinalIgnoreCase) >= 0);

            if (removed > 0)
            {
                WriteHostsSafe(path, string.Join(Environment.NewLine, lines) + Environment.NewLine);
                log?.Invoke($"Removed {removed} SetupWizard hosts file entry for '{cleanHost}'.");
                return true;
            }

            return false;
        }

        private static void WriteHostsSafe(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            bool wasReadOnly = false;
            if (File.Exists(path))
            {
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                {
                    wasReadOnly = true;
                    File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
                }
            }

            try
            {
                File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            finally
            {
                if (wasReadOnly && File.Exists(path))
                {
                    File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
                }
            }
        }
    }
}
