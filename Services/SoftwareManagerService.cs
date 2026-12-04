using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using NextDriverFinder.Infrastructure;
using NextDriverFinder.Models;

namespace NextDriverFinder.Services
{
    public class SoftwareManagerService
    {
        private readonly SoftwareIndexService _softwareIndex;
        private readonly SecurityValidationService _security;

        public SoftwareManagerService(DriverIndexService indexService, SecurityValidationService security)
        {
            _security = security;
            _softwareIndex = new SoftwareIndexService(indexService, security);
        }

        public SoftwareIndexService IndexService => _softwareIndex;

        public Task<List<SoftwarePackage>> DiscoverPackagesAsync(
            string repositoryRoot,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return _softwareIndex.LoadOrCreateAsync(repositoryRoot, cancellationToken);
        }

        public Task<List<SoftwarePackage>> RebuildDatabaseAsync(
            string repositoryRoot,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return _softwareIndex.RebuildDatabaseAsync(repositoryRoot, cancellationToken);
        }

        public bool AreArgumentsAllowed(string args, IEnumerable<string> allowlist)
        {
            if (string.IsNullOrWhiteSpace(args)) return true;
            var allowedSet = new HashSet<string>(allowlist ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var tokens = args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return tokens.All(t => allowedSet.Contains(t));
        }

        public async Task<InstallationRecord> InstallSoftwareAsync(
            SoftwarePackage package,
            IEnumerable<string> allowlist,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var record = new InstallationRecord
            {
                ItemType = "Software",
                ItemName = $"{package.Name} ({package.Version})",
                SecurityStatus = package.SignatureDisplay
            };

            if (!AreArgumentsAllowed(package.ProposedArgs, allowlist))
            {
                record.Success = false;
                record.ExitCode = -2;
                record.OutputSummary = $"Blocked: Installer arguments '{package.ProposedArgs}' are not in the configured allowlist.";
                LoggingService.Instance.Security("Software", record.OutputSummary);
                return record;
            }

            // Re-run full online-revocation Authenticode + SHA-256 verification right before execution
            package.SecurityResult = _security.ValidateExecutable(package.PackagePath);
            if (package.SecurityResult == null || !package.SecurityResult.IsEligibleForInstall)
            {
                record.Success = false;
                record.ExitCode = -2;
                record.OutputSummary = $"Blocked: Package failed security validation ({package.SignatureDisplay}).";
                LoggingService.Instance.Security("Software", record.OutputSummary);
                return record;
            }

            bool isMsi = package.PackagePath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
            string exeToRun = isMsi
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "msiexec.exe")
                : package.PackagePath;
            string runArgs = isMsi
                ? $"/i \"{package.PackagePath}\" {package.ProposedArgs}".Trim()
                : package.ProposedArgs;

            record.Command = $"\"{exeToRun}\" {runArgs}".Trim();
            LoggingService.Instance.Info("Software", $"User-confirmed software install: {record.Command}");

            var procResult = await ProcessRunner.RunAsync(exeToRun, runArgs, 600000, cancellationToken).ConfigureAwait(false);
            record.ExitCode = procResult.ExitCode;
            record.Success = procResult.ExitCode == 0 || procResult.ExitCode == 3010;
            record.RebootRequired = procResult.ExitCode == 3010;
            record.OutputSummary = $"Exited with code {procResult.ExitCode}.";
            return record;
        }

        private static string InferSafeDefaultArgs(string fileName)
        {
            string lower = fileName.ToLowerInvariant();
            if (lower.Contains("k-lite") || lower.Contains("backupper")) return "/VERYSILENT /NORESTART /SUPPRESSMSGBOXES";
            if (lower.Contains("7-zip") || lower.Contains("firefox") || lower.Contains("potplayer") || lower.Contains("teamviewer") || lower.Contains("winrar")) return "/S";
            if (lower.Contains("runtimepack")) return "-s";
            return string.Empty;
        }

        private static string InferCategory(string fileName)
        {
            string lower = fileName.ToLowerInvariant();
            if (lower.Contains("dotnet") || lower.Contains("visualc") || lower.Contains("directx") || lower.Contains("runtime") || lower.Contains("physx"))
                return "System Runtimes";
            if (lower.Contains("7-zip") || lower.Contains("winrar"))
                return "Archivers";
            if (lower.Contains("firefox") || lower.Contains("opera") || lower.Contains("chrone") || lower.Contains("slimjet"))
                return "Browsers";
            if (lower.Contains("potplayer") || lower.Contains("aimp") || lower.Contains("k-lite") || lower.Contains("samcodecs"))
                return "Multimedia";
            return "Utilities";
        }

        private static bool IsSoftwareInstalled(string displayName, string fileStem)
        {
            var roots = new[]
            {
                Tuple.Create(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                Tuple.Create(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                Tuple.Create(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")
            };

            foreach (var root in roots)
            {
                try
                {
                    using (var key = root.Item1.OpenSubKey(root.Item2))
                    {
                        if (key == null) continue;
                        foreach (var subName in key.GetSubKeyNames())
                        {
                            using (var sub = key.OpenSubKey(subName))
                            {
                                string regName = sub?.GetValue("DisplayName") as string;
                                if (string.IsNullOrWhiteSpace(regName)) continue;
                                if ((!string.IsNullOrWhiteSpace(displayName) && regName.IndexOf(displayName, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                    (!string.IsNullOrWhiteSpace(fileStem) && fileStem.Length >= 4 && regName.IndexOf(fileStem, StringComparison.OrdinalIgnoreCase) >= 0))
                                {
                                    return true;
                                }
                            }
                        }
                    }
                }
                catch { }
            }
            return false;
        }
    }
}
