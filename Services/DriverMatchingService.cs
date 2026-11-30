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
    public class DriverMatchingService
    {
        private readonly DriverIndexService _indexService;

        public DriverMatchingService(DriverIndexService indexService)
        {
            _indexService = indexService;
        }

        public Task MatchDevicesAsync(
            IList<DeviceInfo> devices,
            OsEnvironmentInfo osInfo,
            string repositoryRoot,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return Task.Run(() =>
            {
                string dbPath = Path.Combine(repositoryRoot ?? string.Empty, "index", "db.sqlite");
                string driversFolder = Path.Combine(repositoryRoot ?? string.Empty, "drivers");
                if (!File.Exists(dbPath))
                {
                    LoggingService.Instance.Warn("Matching", $"Database not found at '{dbPath}'.");
                    return;
                }

                string systemKey = osInfo.DriverPackSystemKey;
                int buildFilter = osInfo.DriverPackBuildFilter;
                var machineMarkers = BuildMachineMarkers(osInfo);
                var customEntries = LoadCustomIndex(repositoryRoot);

                // Identify composite webcam MI_xx child mainIds to skip duplicate parent entries (DriverSelector.setSkipFlag)
                var webcamMiMainIds = new HashSet<string>(
                    devices.SelectMany(d => d.HardwareIds)
                           .Select(HardwareIdParser.Parse)
                           .Where(p => HardwareIdParser.WebcamSkipRegex.IsMatch(p.NormalizedId))
                           .Select(p => p.MainId),
                    StringComparer.OrdinalIgnoreCase);

                foreach (var device in devices)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (device.IsDisabled || device.IsVirtualOrSoftware)
                    {
                        device.MatchExplanation = device.IsDisabled
                            ? "Device is intentionally disabled in Windows."
                            : "Virtual or software-enumerated device.";
                        continue;
                    }

                    var parsedHwids = HardwareIdParser.ParseAll(device.HardwareIds);
                    if (parsedHwids.Count == 0 && !string.IsNullOrWhiteSpace(device.DeviceInstanceId))
                        parsedHwids = HardwareIdParser.ParseAll(new[] { device.DeviceInstanceId });

                    bool isParentCompositeWebcam = parsedHwids.Any(p => webcamMiMainIds.Contains(p.MainId)) &&
                                                   !parsedHwids.Any(p => HardwareIdParser.WebcamSkipRegex.IsMatch(p.NormalizedId));
                    if (isParentCompositeWebcam)
                    {
                        device.MatchExplanation = "Skipped parent composite webcam device (handled by MI_xx child interface).";
                        continue;
                    }

                    var normalizedIds = parsedHwids.Select(p => p.NormalizedId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var mainIds = parsedHwids.Select(p => p.MainId).Where(m => !string.IsNullOrEmpty(m)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

                    // Pass 1: Strict Hardware ID match
                    var candidates = _indexService.QueryCandidates(dbPath, driversFolder, normalizedIds, systemKey, buildFilter, strictDeviceId: true, cancellationToken);
                    foreach (var c in candidates)
                    {
                        c.MatchQuality = MatchQuality.ExactHardwareId;
                        c.ConfidenceScore = ComputeConfidence(c, osInfo, exactMatch: true);
                        c.MatchExplanation = $"Exact Hardware ID match ({c.MatchedDeviceId}) for {systemKey}, Rank={c.Rank:F1}";
                    }

                    // Pass 2: Failover Main ID match
                    if (candidates.Count == 0 && mainIds.Count > 0)
                    {
                        candidates = _indexService.QueryCandidates(dbPath, driversFolder, mainIds, systemKey, buildFilter, strictDeviceId: false, cancellationToken);
                        foreach (var c in candidates)
                        {
                            c.MatchQuality = MatchQuality.FailoverMainId;
                            c.ConfidenceScore = ComputeConfidence(c, osInfo, exactMatch: false);
                            c.MatchExplanation = $"Vendor/Device Main ID failover match ({c.MatchedDeviceId}) for {systemKey}, Rank={c.Rank:F1}";
                        }
                    }

                    // Pass 3: Compatible ID fallback
                    if (candidates.Count == 0 && device.CompatibleIds.Count > 0)
                    {
                        var compatIds = HardwareIdParser.ParseAll(device.CompatibleIds)
                            .Select(p => p.NormalizedId)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();

                        candidates = _indexService.QueryCandidates(dbPath, driversFolder, compatIds, systemKey, buildFilter, strictDeviceId: true, cancellationToken);
                        foreach (var c in candidates)
                        {
                            c.MatchQuality = MatchQuality.CompatibleId;
                            c.ConfidenceScore = Math.Max(40, ComputeConfidence(c, osInfo, exactMatch: false) - 15);
                            c.MatchExplanation = $"Compatible ID match ({c.MatchedDeviceId}) for {systemKey}";
                        }
                    }

                    // Also check local CustomUpdates index for imported/downloaded drivers
                    foreach (var ce in customEntries)
                    {
                        if (!File.Exists(ce.ArchivePath)) continue;
                        if (osInfo.Is64BitOperatingSystem && !ce.SupportsX64 && ce.SupportsX86) continue;
                        if (!osInfo.Is64BitOperatingSystem && !ce.SupportsX86 && ce.SupportsX64) continue;

                        var ceParsed = HardwareIdParser.ParseAll(ce.HardwareIds);
                        var exactMatch = ceParsed.FirstOrDefault(cp => normalizedIds.Contains(cp.NormalizedId, StringComparer.OrdinalIgnoreCase));
                        var mainMatch = exactMatch == null
                            ? ceParsed.FirstOrDefault(cp => mainIds.Contains(cp.MainId, StringComparer.OrdinalIgnoreCase))
                            : null;

                        if (exactMatch != null || mainMatch != null)
                        {
                            string packName = Path.GetFileNameWithoutExtension(ce.ArchivePath);
                            candidates.Add(new DriverCandidate
                            {
                                MatchedDeviceId = (exactMatch ?? mainMatch).NormalizedId,
                                Pack = packName,
                                Directory = ce.InfRelativePath,
                                InfFileName = ce.InfFileName,
                                Version = ce.Version,
                                Date = ce.Date,
                                Provider = ce.Provider,
                                SystemKey = systemKey,
                                ArchivePath = ce.ArchivePath,
                                MatchQuality = exactMatch != null ? MatchQuality.ExactHardwareId : MatchQuality.FailoverMainId,
                                ConfidenceScore = exactMatch != null ? 98 : 80,
                                MatchExplanation = $"Custom Repository {(exactMatch != null ? "Exact HWID" : "Main ID")} match ({(exactMatch ?? mainMatch).NormalizedId})"
                            });
                        }
                    }

                    // Filter out candidates whose .7z/.zip/.cab pack file is missing, disallowed by markers, or missing dependencies
                    device.CandidateDrivers = candidates
                        .Where(c => File.Exists(c.ArchivePath))
                        .Where(c => PassesMarkerFilter(c, machineMarkers))
                        .Where(c => DependenciesSatisfied(c, dbPath, driversFolder, normalizedIds, mainIds, systemKey, buildFilter, cancellationToken))
                        .OrderByDescending(c => c.ConfidenceScore)
                        .ThenByDescending(c => ParseVersionSafe(c.Version))
                        .ToList();

                    if (device.CandidateDrivers.Count > 0)
                    {
                        var best = device.CandidateDrivers[0];
                        device.RecommendedDriver = best;
                        device.MatchExplanation = best.MatchExplanation;

                        if (device.Status == DeviceDriverStatus.MissingDriver || device.Status == DeviceDriverStatus.DriverError)
                        {
                            // Keep MissingDriver or DriverError, now with RecommendedDriver populated
                        }
                        else if (IsNewerVersion(best.Version, device.InstalledDriverVersion, best.Date, device.InstalledDriverDate))
                        {
                            device.Status = DeviceDriverStatus.OutdatedDriver;
                        }
                        else
                        {
                            device.Status = DeviceDriverStatus.UpToDate;
                        }
                    }
                    else
                    {
                        if (device.Status == DeviceDriverStatus.MissingDriver || device.Status == DeviceDriverStatus.DriverError)
                            device.Status = DeviceDriverStatus.NoCompatibleDriver;
                        device.MatchExplanation = "No compatible offline driver found in repository.";
                    }
                }

                LoggingService.Instance.Info("Matching", $"Driver matching completed for {devices.Count} devices.");
            }, cancellationToken);
        }

        private static int ComputeConfidence(DriverCandidate c, OsEnvironmentInfo osInfo, bool exactMatch)
        {
            int score = exactMatch ? 85 : 65;
            if (c.Rank >= 3) score += 10;
            else if (c.Rank >= 1) score += 5;
            if (c.SignLevel >= 2) score += 5;
            return Math.Min(100, score);
        }

        public static bool IsNewerVersion(string candidateVerStr, string installedVerStr, DateTime? candidateDate, DateTime? installedDate)
        {
            var candVer = ParseVersionSafe(candidateVerStr);
            var instVer = ParseVersionSafe(installedVerStr);

            if (candVer != null && instVer != null)
            {
                int cmp = candVer.CompareTo(instVer);
                if (cmp != 0) return cmp > 0;
            }

            if (candidateDate.HasValue && installedDate.HasValue)
                return candidateDate.Value.Date > installedDate.Value.Date;

            return false;
        }

        public static Version ParseVersionSafe(string versionStr)
        {
            if (string.IsNullOrWhiteSpace(versionStr)) return null;
            var cleaned = versionStr.Trim().Split(' ')[0];
            return Version.TryParse(cleaned, out Version v) ? v : null;
        }

        private static HashSet<string> BuildMachineMarkers(OsEnvironmentInfo osInfo)
        {
            var markers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (osInfo == null) return markers;
            if (!string.IsNullOrWhiteSpace(osInfo.ComputerManufacturer))
            {
                foreach (var word in osInfo.ComputerManufacturer.ToLowerInvariant().Split(new[] { ' ', ',', '.' }, StringSplitOptions.RemoveEmptyEntries))
                    markers.Add(word);
            }
            if (!string.IsNullOrWhiteSpace(osInfo.DriverPackSystemKey))
                markers.Add(osInfo.DriverPackSystemKey.ToLowerInvariant());
            return markers;
        }

        private static bool PassesMarkerFilter(DriverCandidate candidate, HashSet<string> machineMarkers)
        {
            if (candidate.DisallowMarkers != null && candidate.DisallowMarkers.Count > 0)
            {
                if (candidate.DisallowMarkers.Any(m => machineMarkers.Contains(m)))
                    return false;
            }
            if (candidate.AllowMarkers != null && candidate.AllowMarkers.Count > 0)
            {
                if (!candidate.AllowMarkers.All(m => machineMarkers.Contains(m)))
                    return false;
            }
            return true;
        }

        private bool DependenciesSatisfied(
            DriverCandidate candidate,
            string dbPath,
            string driversFolder,
            List<string> normalizedIds,
            List<string> mainIds,
            string systemKey,
            int buildFilter,
            CancellationToken cancellationToken)
        {
            if (candidate.Dependencies == null || candidate.Dependencies.Count == 0)
                return true;

            var lookupIds = normalizedIds.Concat(mainIds).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var dep in candidate.Dependencies)
            {
                var resolved = _indexService.QueryDependencyCandidate(dbPath, driversFolder, lookupIds, systemKey, buildFilter, dep.Pack, dep.Directory, cancellationToken);
                if (resolved == null || !File.Exists(resolved.ArchivePath))
                    return false;
            }
            return true;
        }

        private static List<CustomDriverIndexEntry> LoadCustomIndex(string repositoryRoot)
        {
            try
            {
                string indexPath = Path.Combine(repositoryRoot ?? string.Empty, "drivers", "CustomUpdates", "custom_index.json");
                if (!File.Exists(indexPath)) return new List<CustomDriverIndexEntry>();
                return JsonConvert.DeserializeObject<List<CustomDriverIndexEntry>>(File.ReadAllText(indexPath))
                       ?? new List<CustomDriverIndexEntry>();
            }
            catch
            {
                return new List<CustomDriverIndexEntry>();
            }
        }
    }
}
