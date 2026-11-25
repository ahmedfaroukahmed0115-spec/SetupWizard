using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SetupWizard.Services
{
    public class ProcessResult
    {
        public int ExitCode { get; set; }
        public string StandardOutput { get; set; }
        public string StandardError { get; set; }
    }

    public static class ProcessRunner
    {
        public static async Task<ProcessResult> RunAsync(
            string fileName,
            string arguments,
            Action<string> onOutput = null,
            CancellationToken cancellationToken = default)
        {
            var stdout = new StringBuilder();
            var stderr = new StringBuilder();

            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using (var process = new Process { StartInfo = psi, EnableRaisingEvents = true })
            {
                var tcs = new TaskCompletionSource<int>();

                process.OutputDataReceived += (s, e) =>
                {
                    if (e.Data != null)
                    {
                        stdout.AppendLine(e.Data);
                        onOutput?.Invoke(e.Data);
                    }
                };

                process.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data != null)
                    {
                        stderr.AppendLine(e.Data);
                        onOutput?.Invoke("[ERR] " + e.Data);
                    }
                };

                process.Exited += (s, e) => tcs.TrySetResult(process.ExitCode);

                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                using (cancellationToken.Register(() =>
                {
                    try
                    {
                        if (!process.HasExited)
                        {
                            process.Kill();
                        }
                    }
                    catch
                    {
                        // Ignore race condition on exit
                    }
                    tcs.TrySetCanceled();
                }))
                {
                    int exitCode = await tcs.Task.ConfigureAwait(false);
                    process.WaitForExit();

                    return new ProcessResult
                    {
                        ExitCode = exitCode,
                        StandardOutput = stdout.ToString(),
                        StandardError = stderr.ToString()
                    };
                }
            }
        }

        public static Task<ProcessResult> RunPowerShellAsync(
            string script,
            Action<string> onOutput = null,
            CancellationToken cancellationToken = default)
        {
            string fullScript = "$ProgressPreference = 'SilentlyContinue'\r\n" + script;
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(fullScript));
            return RunAsync(
                "powershell.exe",
                $"-NoProfile -NonInteractive -OutputFormat Text -ExecutionPolicy Bypass -EncodedCommand {encoded}",
                onOutput,
                cancellationToken);
        }
    }
}
