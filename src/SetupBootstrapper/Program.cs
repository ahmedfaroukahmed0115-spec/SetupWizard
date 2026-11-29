using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace SetupBootstrapper
{
    internal static class Program
    {
        [STAThread]
        private static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string selfExePath = Process.GetCurrentProcess().MainModule?.FileName
                ?? typeof(Program).Assembly.Location;
            string originalDir = Path.GetDirectoryName(selfExePath) ?? Environment.CurrentDirectory;
            string logDir = Path.Combine(originalDir, "SetupLogs");

            string extractDir = Path.Combine(
                Path.GetTempPath(),
                $"SetupWizard_Run_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N").Substring(0, 8)}");

            try
            {
                using (var form = new ExtractProgressForm(selfExePath, extractDir))
                {
                    Application.Run(form);

                    if (!form.ExtractionSucceeded)
                    {
                        MessageBox.Show(
                            $"Failed to extract installer package:\n\n{form.ExtractionError?.Message}",
                            "Installer Extraction Error",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                        return 1;
                    }
                }

                string wizardExe = Path.Combine(extractDir, "SetupWizard.exe");
                if (!File.Exists(wizardExe))
                {
                    MessageBox.Show(
                        $"Extracted package is missing SetupWizard.exe.\nFolder: {extractDir}",
                        "Installer Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return 2;
                }

                var psi = new ProcessStartInfo
                {
                    FileName = wizardExe,
                    Arguments = $"--log-dir \"{logDir}\"",
                    WorkingDirectory = extractDir,
                    UseShellExecute = false
                };

                using (var proc = Process.Start(psi))
                {
                    if (proc != null)
                    {
                        proc.WaitForExit();
                        return proc.ExitCode;
                    }
                }

                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Unexpected error launching SetupWizard:\n\n{ex.Message}",
                    "Installer Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return 1;
            }
            finally
            {
                try
                {
                    if (Directory.Exists(extractDir))
                    {
                        Directory.Delete(extractDir, recursive: true);
                    }
                }
                catch
                {
                    // Best-effort cleanup of temp folder
                }
            }
        }
    }
}
