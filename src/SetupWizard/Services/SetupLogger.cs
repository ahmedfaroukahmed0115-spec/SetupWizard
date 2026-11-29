using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SetupWizard.Services
{
    public enum SetupOutcome
    {
        Success,
        Failed,
        Cancelled
    }

    /// <summary>
    /// Thread-safe, real-time setup logger that writes a live log file from wizard startup
    /// and finalizes it with a _SUCCESS, _FAILED, or _CANCELLED suffix (plus an optional copy
    /// into the deployment's target Logs folder).
    /// </summary>
    public class SetupLogger
    {
        private readonly object _syncLock = new object();
        private readonly DateTime _startedAt;
        private readonly string _timestamp;
        private bool _isFinalized;

        public string LogDirectory { get; private set; }
        public string CurrentLogPath { get; private set; }
        public string SecondaryLogPath { get; private set; }
        public bool IsFinalized => _isFinalized;

        public SetupLogger(string preferredBaseDirectory = null, string overrideLogDirectory = null)
        {
            _startedAt = DateTime.Now;
            _timestamp = _startedAt.ToString("yyyyMMdd_HHmmss");
            LogDirectory = ResolveWritableLogDirectory(preferredBaseDirectory, overrideLogDirectory);
            CurrentLogPath = Path.Combine(LogDirectory, $"setup_{_timestamp}.log");

            WriteHeader();
        }

        private static string ResolveWritableLogDirectory(string preferredBaseDirectory, string overrideLogDirectory)
        {
            var candidates = new List<string>();

            if (!string.IsNullOrWhiteSpace(overrideLogDirectory))
            {
                candidates.Add(overrideLogDirectory);
            }

            if (!string.IsNullOrWhiteSpace(preferredBaseDirectory))
            {
                candidates.Add(Path.Combine(preferredBaseDirectory, "SetupLogs"));
            }

            candidates.Add(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "SetupWizard",
                "Logs"));

            candidates.Add(Path.Combine(Path.GetTempPath(), "SetupWizard", "Logs"));

            foreach (string dir in candidates)
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    string probe = Path.Combine(dir, $".write_test_{Guid.NewGuid():N}.tmp");
                    File.WriteAllText(probe, "ok");
                    File.Delete(probe);
                    return dir;
                }
                catch
                {
                    // Try next candidate
                }
            }

            return Path.GetTempPath();
        }

        private void WriteHeader()
        {
            var sb = new StringBuilder();
            sb.AppendLine("========================================================================");
            sb.AppendLine($"SetupWizard Log Started : {_startedAt:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"Machine                 : {Environment.MachineName}");
            sb.AppendLine($"OS Version              : {Environment.OSVersion} (64-bit OS: {Environment.Is64BitOperatingSystem})");
            sb.AppendLine($"User                    : {Environment.UserDomainName}\\{Environment.UserName}");
            sb.AppendLine($"Base Directory          : {AppDomain.CurrentDomain.BaseDirectory}");
            sb.AppendLine($"Log File                : {CurrentLogPath}");
            sb.AppendLine("========================================================================");

            WriteRaw(sb.ToString());
        }

        public void Info(string message) => WriteLine("INFO", message);
        public void Warn(string message) => WriteLine("WARN", message);
        public void Error(string message, Exception ex = null)
        {
            if (ex != null)
            {
                WriteLine("ERROR", $"{message}{Environment.NewLine}{ex}");
            }
            else
            {
                WriteLine("ERROR", message);
            }
        }

        public void WriteLine(string level, string message)
        {
            string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}{Environment.NewLine}";
            WriteRaw(line);
        }

        private void WriteRaw(string text)
        {
            lock (_syncLock)
            {
                try
                {
                    File.AppendAllText(CurrentLogPath, text, Encoding.UTF8);
                }
                catch
                {
                    // Never crash the installer because of log I/O failure
                }
            }
        }

        /// <summary>
        /// Writes a final summary footer, renames the log file with _SUCCESS / _FAILED / _CANCELLED,
        /// and optionally copies it into <paramref name="secondaryDirectory"/> (e.g. target Logs folder).
        /// </summary>
        public string Finalize(
            SetupOutcome outcome,
            string secondaryDirectory = null,
            IEnumerable<string> summaryLines = null,
            Exception fatalException = null)
        {
            lock (_syncLock)
            {
                if (_isFinalized)
                {
                    return CurrentLogPath;
                }

                DateTime finishedAt = DateTime.Now;
                TimeSpan elapsed = finishedAt - _startedAt;
                string suffix = outcome.ToString().ToUpperInvariant();

                var sb = new StringBuilder();
                sb.AppendLine();
                sb.AppendLine("========================================================================");
                sb.AppendLine($"SETUP OUTCOME  : {suffix}");
                sb.AppendLine($"Finished At    : {finishedAt:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine($"Duration       : {elapsed:hh\\:mm\\:ss}");

                if (summaryLines != null)
                {
                    sb.AppendLine("--- Summary ---");
                    foreach (string line in summaryLines)
                    {
                        sb.AppendLine($"  {line}");
                    }
                }

                if (fatalException != null)
                {
                    sb.AppendLine("--- Fatal Exception ---");
                    sb.AppendLine(fatalException.ToString());
                }

                sb.AppendLine("========================================================================");

                try
                {
                    File.AppendAllText(CurrentLogPath, sb.ToString(), Encoding.UTF8);
                }
                catch
                {
                    // Ignore write errors
                }

                // Rename file to include _SUCCESS / _FAILED / _CANCELLED
                string finalizedPath = Path.Combine(LogDirectory, $"setup_{_timestamp}_{suffix}.log");
                try
                {
                    if (!string.Equals(CurrentLogPath, finalizedPath, StringComparison.OrdinalIgnoreCase) &&
                        File.Exists(CurrentLogPath))
                    {
                        if (File.Exists(finalizedPath))
                        {
                            File.Delete(finalizedPath);
                        }
                        File.Move(CurrentLogPath, finalizedPath);
                        CurrentLogPath = finalizedPath;
                    }
                }
                catch
                {
                    // Keep CurrentLogPath if rename fails
                }

                // Copy finalized log into target Logs folder if available
                if (!string.IsNullOrWhiteSpace(secondaryDirectory))
                {
                    try
                    {
                        if (Directory.Exists(secondaryDirectory))
                        {
                            string copyPath = Path.Combine(secondaryDirectory, Path.GetFileName(CurrentLogPath));
                            if (!string.Equals(CurrentLogPath, copyPath, StringComparison.OrdinalIgnoreCase))
                            {
                                File.Copy(CurrentLogPath, copyPath, overwrite: true);
                                SecondaryLogPath = copyPath;
                            }
                        }
                    }
                    catch
                    {
                        // Ignore secondary copy errors
                    }
                }

                _isFinalized = true;
                return CurrentLogPath;
            }
        }
    }
}
