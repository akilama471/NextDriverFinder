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
    public class CustomDriverIndexEntry
    {
        public string ArchivePath { get; set; }
        public string InfRelativePath { get; set; }
        public string InfFileName { get; set; }
        public string Provider { get; set; }
        public string Version { get; set; }
        public DateTime? Date { get; set; }
        public bool SupportsX86 { get; set; }
        public bool SupportsX64 { get; set; }
        public List<string> HardwareIds { get; set; } = new List<string>();
        public string Sha256 { get; set; }
    }

    public class RepositoryUpdateResult
    {
        public bool Accepted { get; set; }
        public string PackagePath { get; set; }
        public string QuarantinePath { get; set; }
        public string Sha256 { get; set; }
        public string Summary { get; set; }
    }

    public class RepositoryUpdateService
    {
        private readonly ArchiveService _archiveService;
        private readonly InfParserService _infParser;
        private readonly SecurityValidationService _security;

        public RepositoryUpdateService(
            ArchiveService archiveService,
            InfParserService infParser,
            SecurityValidationService security)
        {
            _archiveService = archiveService;
            _infParser = infParser;
            _security = security;
        }

        public async Task<RepositoryUpdateResult> IngestDownloadedPackageAsync(
            string archivePath,
            AppSettings settings,
            OsEnvironmentInfo osInfo,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var result = new RepositoryUpdateResult();
            if (!File.Exists(archivePath))
            {
                result.Summary = "Downloaded archive not found.";
                return result;
            }

            result.Sha256 = SecurityValidationService.ComputeSha256(archivePath);
            string stagingDir = Path.Combine(Path.GetTempPath(), "NextDriverFinder", "RepoIngest", Guid.NewGuid().ToString("N"));

            try
            {
                await _archiveService.ExtractSafeAsync(archivePath, stagingDir, null, cancellationToken).ConfigureAwait(false);
                var infFiles = Directory.EnumerateFiles(stagingDir, "*.inf", SearchOption.AllDirectories).ToList();
                if (infFiles.Count == 0)
                {
                    return Quarantine(archivePath, settings.QuarantineDirectory, result.Sha256, "No INF files found in package.");
                }

                string primaryInf = infFiles[0];
                var infMeta = _infParser.Parse(primaryInf);
                var sec = _security.ValidateDriverPackage(Path.GetDirectoryName(primaryInf), Path.GetFileName(primaryInf), infMeta, osInfo);
                if (!sec.IsEligibleForInstall)
                {
                    return Quarantine(archivePath, settings.QuarantineDirectory, result.Sha256, $"Security validation failed: {sec.Summary}");
                }

                string customRepoDir = Path.Combine(settings.RepositoryRoot, "drivers", "CustomUpdates");
                Directory.CreateDirectory(customRepoDir);
                string destArchive = Path.Combine(customRepoDir, Path.GetFileName(archivePath));

                if (File.Exists(destArchive))
                {
                    string backupPath = destArchive + $".bak_{DateTime.Now:yyyyMMddHHmmss}";
                    File.Copy(destArchive, backupPath, true);
                }

                File.Copy(archivePath, destArchive, true);

                // Index all validated INFs in custom_drivers.json so offline matching can find them immediately
                var newEntries = new List<CustomDriverIndexEntry>();
                foreach (var inf in infFiles)
                {
                    var meta = _infParser.Parse(inf);
                    string relInf = inf.Substring(stagingDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string relDir = Path.GetDirectoryName(relInf) ?? string.Empty;
                    newEntries.Add(new CustomDriverIndexEntry
                    {
                        ArchivePath = destArchive,
                        InfRelativePath = relDir.Replace(Path.DirectorySeparatorChar, '/'),
                        InfFileName = Path.GetFileName(inf),
                        Provider = meta.Provider,
                        Version = meta.DriverVersion,
                        Date = meta.DriverDate,
                        SupportsX86 = meta.SupportsX86,
                        SupportsX64 = meta.SupportsX64,
                        HardwareIds = meta.HardwareIds.Select(h => HardwareIdParser.Parse(h).NormalizedId).Where(h => !string.IsNullOrEmpty(h)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                        Sha256 = result.Sha256
                    });
                }
                SaveCustomIndexEntries(newEntries, destArchive);

                result.Accepted = true;
                result.PackagePath = destArchive;
                result.Summary = $"Validated and added to local repository: {destArchive} ({sec.Summary})";
                LoggingService.Instance.Info("RepoUpdate", result.Summary);
                return result;
            }
            catch (Exception ex)
            {
                LoggingService.Instance.Error("RepoUpdate", "Repository ingestion failed", ex);
                return Quarantine(archivePath, settings.QuarantineDirectory, result.Sha256, $"Ingestion error: {ex.Message}");
            }
            finally
            {
                try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true); } catch { }
            }
        }

        private static RepositoryUpdateResult Quarantine(string archivePath, string quarantineDir, string sha256, string reason)
        {
            Directory.CreateDirectory(quarantineDir);
            string dest = Path.Combine(quarantineDir, Path.GetFileName(archivePath));
            File.Copy(archivePath, dest, true);
            LoggingService.Instance.Security("Quarantine", $"Quarantined '{archivePath}': {reason}");
            return new RepositoryUpdateResult
            {
                Accepted = false,
                QuarantinePath = dest,
                Sha256 = sha256,
                Summary = $"Quarantined: {reason}"
            };
        }

        public static string GetCustomIndexPath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NextDriverFinder", "custom_drivers.json");

        public static List<CustomDriverIndexEntry> LoadCustomIndexEntries()
        {
            string path = GetCustomIndexPath();
            if (!File.Exists(path)) return new List<CustomDriverIndexEntry>();
            try
            {
                return JsonConvert.DeserializeObject<List<CustomDriverIndexEntry>>(File.ReadAllText(path))
                       ?? new List<CustomDriverIndexEntry>();
            }
            catch
            {
                return new List<CustomDriverIndexEntry>();
            }
        }

        private static void SaveCustomIndexEntries(List<CustomDriverIndexEntry> newEntries, string destArchive)
        {
            string path = GetCustomIndexPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var existing = LoadCustomIndexEntries()
                .Where(e => !string.Equals(e.ArchivePath, destArchive, StringComparison.OrdinalIgnoreCase))
                .ToList();
            existing.AddRange(newEntries);
            File.WriteAllText(path, JsonConvert.SerializeObject(existing, Formatting.Indented));
        }
    }
}
