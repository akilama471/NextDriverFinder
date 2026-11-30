using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace NextDriverFinder.Infrastructure
{
    public enum LogLevel
    {
        Info,
        Warning,
        Error,
        Security
    }

    public class LogEntry
    {
        public DateTime Timestamp { get; set; }
        public LogLevel Level { get; set; }
        public string Category { get; set; }
        public string Message { get; set; }
        public string Formatted => $"[{Timestamp:yyyy-MM-dd HH:mm:ss}] [{Level}] [{Category}] {Message}";
    }

    public sealed class LoggingService
    {
        private static readonly Lazy<LoggingService> _instance = new Lazy<LoggingService>(() => new LoggingService());
        public static LoggingService Instance => _instance.Value;

        private readonly object _fileLock = new object();
        private readonly ConcurrentQueue<LogEntry> _recentEntries = new ConcurrentQueue<LogEntry>();
        private const int MaxRecentEntries = 500;
        private const long MaxLogFileSizeBytes = 5 * 1024 * 1024; // 5 MB rotation

        public string LogDirectory { get; }

        public event Action<LogEntry> EntryAdded;

        private LoggingService()
        {
            LogDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NextDriverFinder",
                "Logs");
            Directory.CreateDirectory(LogDirectory);
        }

        public void Info(string category, string message) => Write(LogLevel.Info, category, message);
        public void Warn(string category, string message) => Write(LogLevel.Warning, category, message);
        public void Error(string category, string message, Exception ex = null)
        {
            var full = ex == null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}";
            Write(LogLevel.Error, category, full);
        }
        public void Security(string category, string message) => Write(LogLevel.Security, category, message);

        private void Write(LogLevel level, string category, string message)
        {
            var entry = new LogEntry
            {
                Timestamp = DateTime.Now,
                Level = level,
                Category = category ?? "General",
                Message = message ?? string.Empty
            };

            _recentEntries.Enqueue(entry);
            while (_recentEntries.Count > MaxRecentEntries && _recentEntries.TryDequeue(out _)) { }

            try
            {
                lock (_fileLock)
                {
                    var logPath = GetCurrentLogPath();
                    File.AppendAllText(logPath, entry.Formatted + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch
            {
                // Never crash caller due to logging I/O error
            }

            EntryAdded?.Invoke(entry);
        }

        private string GetCurrentLogPath()
        {
            var baseName = $"app_{DateTime.Now:yyyyMMdd}.log";
            var path = Path.Combine(LogDirectory, baseName);
            if (File.Exists(path) && new FileInfo(path).Length >= MaxLogFileSizeBytes)
            {
                var rotated = Path.Combine(LogDirectory, $"app_{DateTime.Now:yyyyMMdd_HHmmss}.log");
                File.Move(path, rotated);
            }
            return path;
        }

        public IReadOnlyList<LogEntry> GetRecentEntries() => _recentEntries.ToArray().Reverse().ToList();

        public string ExportDiagnosticReport(string destinationPath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("NextDriverFinder Diagnostic Report");
            sb.AppendLine($"Generated: {DateTime.Now:O}");
            sb.AppendLine(new string('=', 60));
            foreach (var entry in _recentEntries.ToArray())
            {
                sb.AppendLine(entry.Formatted);
            }
            File.WriteAllText(destinationPath, sb.ToString(), Encoding.UTF8);
            return destinationPath;
        }
    }
}
