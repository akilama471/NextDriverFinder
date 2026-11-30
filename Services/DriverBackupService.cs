using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using NextDriverFinder.Infrastructure;
using NextDriverFinder.Models;

namespace NextDriverFinder.Services
{
    public class DriverBackupService
    {
        public async Task<BackupPackageInfo> CreateBackupAsync(
            string backupRoot,
            OsEnvironmentInfo osInfo,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            string backupName = $"DriverBackup_{DateTime.Now:yyyyMMdd_HHmmss}";
            string targetDir = Path.Combine(backupRoot, backupName);
            Directory.CreateDirectory(targetDir);

            try
            {
                string pnpUtil = DriverInstallationService.ResolvePnPUtilPath();

                ProcessExecutionResult res;
                if (osInfo != null && osInfo.MajorVersion >= 10)
                {
                    res = await ProcessRunner.RunAsync(pnpUtil, $"/export-driver * \"{targetDir}\"", 600000, cancellationToken).ConfigureAwait(false);
                }
                else if (osInfo != null && osInfo.MajorVersion == 6 && osInfo.MinorVersion >= 2)
                {
                    string dism = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "dism.exe");
                    res = await ProcessRunner.RunAsync(dism, $"/Online /Export-Driver /Destination:\"{targetDir}\"", 600000, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    // Windows 7 SP1 fallback: copy third-party oem*.inf folders from DriverStore\FileRepository
                    res = await Task.Run(() => ExportDriverStoreWin7(targetDir, cancellationToken), cancellationToken).ConfigureAwait(false);
                }

                cancellationToken.ThrowIfCancellationRequested();

                if (res.ExitCode != 0)
                {
                    LoggingService.Instance.Warn("Backup", $"Driver backup completed with exit code {res.ExitCode}: {res.StandardError}");
                }

                var infCount = Directory.EnumerateFiles(targetDir, "*.inf", SearchOption.AllDirectories).Count();
                long totalBytes = Directory.EnumerateFiles(targetDir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);

                string osLabel = !string.IsNullOrWhiteSpace(osInfo?.FriendlyName)
                    ? $"{osInfo.FriendlyName} ({osInfo.OsArchitecture})"
                    : $"{Environment.OSVersion.VersionString}";

                var info = new BackupPackageInfo
                {
                    BackupName = backupName,
                    BackupPath = targetDir,
                    CreatedAt = DateTime.Now,
                    OsVersion = osLabel,
                    DriverCount = infCount,
                    TotalSizeBytes = totalBytes
                };

                File.WriteAllText(Path.Combine(targetDir, "backup_manifest.json"), JsonConvert.SerializeObject(info, Formatting.Indented));
                LoggingService.Instance.Info("Backup", $"Created backup '{backupName}' with {infCount} drivers ({totalBytes / (1024.0 * 1024.0):F1} MB).");
                return info;
            }
            catch (OperationCanceledException)
            {
                LoggingService.Instance.Warn("Backup", $"Driver backup '{backupName}' aborted by user. Cleaning up partial directory.");
                try { if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true); } catch { }
                throw;
            }
        }

        public void DeleteBackup(BackupPackageInfo backup)
        {
            if (backup == null || string.IsNullOrWhiteSpace(backup.BackupPath)) return;
            if (Directory.Exists(backup.BackupPath))
            {
                Directory.Delete(backup.BackupPath, true);
                LoggingService.Instance.Info("Backup", $"Deleted backup '{backup.BackupName}' at '{backup.BackupPath}'.");
            }
        }

        public List<BackupPackageInfo> ListBackups(string backupRoot)
        {
            var list = new List<BackupPackageInfo>();
            if (string.IsNullOrWhiteSpace(backupRoot) || !Directory.Exists(backupRoot))
                return list;

            foreach (var dir in Directory.EnumerateDirectories(backupRoot))
            {
                string manifest = Path.Combine(dir, "backup_manifest.json");
                if (File.Exists(manifest))
                {
                    try
                    {
                        var info = JsonConvert.DeserializeObject<BackupPackageInfo>(File.ReadAllText(manifest));
                        if (info != null) list.Add(info);
                        continue;
                    }
                    catch { }
                }

                int infCount = Directory.EnumerateFiles(dir, "*.inf", SearchOption.AllDirectories).Count();
                list.Add(new BackupPackageInfo
                {
                    BackupName = Path.GetFileName(dir),
                    BackupPath = dir,
                    CreatedAt = Directory.GetCreationTime(dir),
                    OsVersion = "Legacy / No Manifest",
                    DriverCount = infCount
                });
            }

            return list.OrderByDescending(b => b.CreatedAt).ToList();
        }

        public async Task<InstallationRecord> RestoreBackupAsync(
            BackupPackageInfo backup,
            OsEnvironmentInfo osInfo = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var record = new InstallationRecord
            {
                ItemType = "BackupRestore",
                ItemName = backup.BackupName,
                Command = $"pnputil.exe /add-driver \"{backup.BackupPath}\\*.inf\" /subdirs /install"
            };

            string pnpUtil = DriverInstallationService.ResolvePnPUtilPath();
            if (osInfo != null && osInfo.MajorVersion < 10)
            {
                var infFiles = Directory.EnumerateFiles(backup.BackupPath, "*.inf", SearchOption.AllDirectories).ToList();
                int okCount = 0;
                bool reboot = false;
                foreach (var inf in infFiles)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var res = await ProcessRunner.RunAsync(pnpUtil, $"-i -a \"{inf}\"", 120000, cancellationToken).ConfigureAwait(false);
                    if (res.ExitCode == 0 || res.ExitCode == 3010) okCount++;
                    if (res.ExitCode == 3010) reboot = true;
                }
                record.ExitCode = okCount > 0 ? 0 : 1;
                record.Success = okCount > 0;
                record.RebootRequired = reboot;
                record.OutputSummary = $"Restored {okCount}/{infFiles.Count} INF packages.";
            }
            else
            {
                var res = await ProcessRunner.RunAsync(pnpUtil, $"/add-driver \"{Path.Combine(backup.BackupPath, "*.inf")}\" /subdirs /install", 600000, cancellationToken).ConfigureAwait(false);
                record.ExitCode = res.ExitCode;
                record.Success = res.ExitCode == 0 || res.ExitCode == 3010;
                record.RebootRequired = res.ExitCode == 3010;
                record.OutputSummary = string.IsNullOrWhiteSpace(res.StandardOutput) ? res.StandardError : res.StandardOutput.Trim();
            }

            LoggingService.Instance.Info("Backup", $"Restore '{backup.BackupName}' exited with {record.ExitCode}.");
            return record;
        }

        private static ProcessExecutionResult ExportDriverStoreWin7(string targetDir, CancellationToken cancellationToken)
        {
            string fileRepo = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "DriverStore", "FileRepository");
            int copied = 0;
            if (Directory.Exists(fileRepo))
            {
                foreach (var folder in Directory.EnumerateDirectories(fileRepo))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string dest = Path.Combine(targetDir, Path.GetFileName(folder));
                    Directory.CreateDirectory(dest);
                    foreach (var file in Directory.EnumerateFiles(folder))
                    {
                        File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), true);
                    }
                    copied++;
                }
            }
            return new ProcessExecutionResult { ExitCode = 0, StandardOutput = $"Copied {copied} driver store folders." };
        }
    }
}
