using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NextDriverFinder.Infrastructure;
using NextDriverFinder.Models;

namespace NextDriverFinder.Services
{
    public class DriverInstallationService
    {
        private readonly ArchiveService _archiveService;
        private readonly InfParserService _infParser;
        private readonly SecurityValidationService _security;

        public DriverInstallationService(
            ArchiveService archiveService,
            InfParserService infParser,
            SecurityValidationService security)
        {
            _archiveService = archiveService;
            _infParser = infParser;
            _security = security;
        }

        public async Task<InstallationRecord> PrepareAndInstallDriverAsync(
            DeviceInfo device,
            DriverCandidate candidate,
            OsEnvironmentInfo osInfo,
            bool blockUnsigned,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var record = new InstallationRecord
            {
                ItemType = "Driver",
                ItemName = $"{device.Name} ({candidate.Pack})",
                TargetHardwareId = device.PrimaryHardwareId
            };

            string stagingRoot = Path.Combine(Path.GetTempPath(), "NextDriverFinder", "Staging", Guid.NewGuid().ToString("N"));
            try
            {
                if (!osInfo.IsAdministrator)
                {
                    record.Success = false;
                    record.ExitCode = 5;
                    record.OutputSummary = "Administrator privileges are required to install drivers.";
                    return record;
                }

                // 1. Extract only the matched driver directory safely
                int count = await _archiveService.ExtractSafeAsync(
                    candidate.ArchivePath,
                    stagingRoot,
                    candidate.Directory,
                    cancellationToken).ConfigureAwait(false);

                if (count == 0)
                {
                    record.Success = false;
                    record.OutputSummary = $"No files extracted from {candidate.Pack}.7z for '{candidate.Directory}'.";
                    return record;
                }

                string relativeDir = (candidate.Directory ?? string.Empty).Replace('/', Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar);
                string extractedDir = Path.Combine(stagingRoot, relativeDir);
                string infPath = Path.Combine(extractedDir, candidate.InfFileName);

                // 2. Parse INF & run Security Validation
                InfMetadata infMeta = _infParser.Parse(infPath);
                SecurityValidationResult secResult = _security.ValidateDriverPackage(extractedDir, candidate.InfFileName, infMeta, osInfo);
                candidate.SecurityResult = secResult;
                record.SecurityStatus = secResult.StatusDisplay;

                bool isTamperedOrRevoked = secResult.Status == TrustStatus.InvalidSignature ||
                                           secResult.Status == TrustStatus.RevokedCertificate ||
                                           secResult.Status == TrustStatus.CatalogMismatch;

                if (isTamperedOrRevoked || (blockUnsigned && !secResult.IsEligibleForInstall))
                {
                    record.Success = false;
                    record.ExitCode = -2;
                    record.OutputSummary = $"Blocked by security policy: {secResult.Summary}";
                    LoggingService.Instance.Security("Install", $"Blocked driver install for {device.Name}: {secResult.Summary}");
                    return record;
                }

                // 3. Install via Windows PnPUtil
                string pnpUtilPath = ResolvePnPUtilPath();
                string args = $"/add-driver \"{infPath}\" /install";
                record.Command = $"pnputil.exe {args}";

                LoggingService.Instance.Info("Install", $"Executing: {record.Command}");
                var procResult = await ProcessRunner.RunAsync(pnpUtilPath, args, 300000, cancellationToken).ConfigureAwait(false);

                record.ExitCode = procResult.ExitCode;
                record.RebootRequired = procResult.ExitCode == 3010 ||
                                        (procResult.StandardOutput?.IndexOf("reboot", StringComparison.OrdinalIgnoreCase) >= 0);
                record.Success = procResult.ExitCode == 0 || procResult.ExitCode == 3010;
                record.OutputSummary = string.IsNullOrWhiteSpace(procResult.StandardOutput)
                    ? procResult.StandardError
                    : procResult.StandardOutput.Trim();

                LoggingService.Instance.Info("Install", $"PnPUtil exited with {record.ExitCode} (Success={record.Success}, Reboot={record.RebootRequired}) for {device.Name}");
                return record;
            }
            catch (OperationCanceledException)
            {
                record.Success = false;
                record.ExitCode = -1;
                record.OutputSummary = "Installation cancelled by user.";
                LoggingService.Instance.Warn("Install", $"Driver install cancelled for {device.Name}");
                return record;
            }
            catch (Exception ex)
            {
                record.Success = false;
                record.ExitCode = -1;
                record.OutputSummary = $"Installation error: {ex.Message}";
                LoggingService.Instance.Error("Install", $"Driver install failed for {device.Name}", ex);
                return record;
            }
            finally
            {
                try
                {
                    if (Directory.Exists(stagingRoot))
                        Directory.Delete(stagingRoot, true);
                }
                catch { }
            }
        }

        public static string ResolvePnPUtilPath()
        {
            string sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
            if (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess)
            {
                string sysNative = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Sysnative", "pnputil.exe");
                if (File.Exists(sysNative)) return sysNative;
            }
            return Path.Combine(sysDir, "pnputil.exe");
        }
    }
}
