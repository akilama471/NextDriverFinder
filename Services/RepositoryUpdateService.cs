using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using NextDriverFinder.Infrastructure;
using NextDriverFinder.Models;

namespace NextDriverFinder.Services
{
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
    }
}
