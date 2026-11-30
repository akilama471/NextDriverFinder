using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NextDriverFinder.Infrastructure
{
    public class ProcessExecutionResult
    {
        public int ExitCode { get; set; }
        public string StandardOutput { get; set; }
        public string StandardError { get; set; }
        public bool TimedOut { get; set; }
    }

    public static class ProcessRunner
    {
        public static async Task<ProcessExecutionResult> RunAsync(
            string fileName,
            string arguments,
            int timeoutMs = 300000,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var stdout = new StringBuilder();
            var stderr = new StringBuilder();

            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments ?? string.Empty,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using (var process = new Process { StartInfo = psi, EnableRaisingEvents = true })
            {
                var tcs = new TaskCompletionSource<int>();

                process.OutputDataReceived += (s, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
                process.ErrorDataReceived += (s, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };
                process.Exited += (s, e) => tcs.TrySetResult(process.ExitCode);

                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                using (cancellationToken.Register(() =>
                {
                    try { if (!process.HasExited) process.Kill(); } catch { }
                    tcs.TrySetCanceled();
                }))
                {
                    var delayTask = Task.Delay(timeoutMs, cancellationToken);
                    var completed = await Task.WhenAny(tcs.Task, delayTask).ConfigureAwait(false);
                    if (completed == delayTask)
                    {
                        try { if (!process.HasExited) process.Kill(); } catch { }
                        return new ProcessExecutionResult
                        {
                            ExitCode = -1,
                            StandardOutput = stdout.ToString(),
                            StandardError = stderr.ToString() + "\nProcess timed out.",
                            TimedOut = true
                        };
                    }

                    int exitCode = await tcs.Task.ConfigureAwait(false);
                    return new ProcessExecutionResult
                    {
                        ExitCode = exitCode,
                        StandardOutput = stdout.ToString(),
                        StandardError = stderr.ToString(),
                        TimedOut = false
                    };
                }
            }
        }
    }
}
